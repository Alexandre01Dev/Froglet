using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// native-objects: `ref` parameters and locals, and the field references `this.x = v` compiles to.
/// </summary>
/// <remarks>
/// A ref is a C pointer to the storage it names — a local's variable, an object's field, a struct's member —
/// which is the aliasing the virtual machine's reference values have. The spec forbids a ref from escaping into
/// a value, a return, a collection, a field or a global, so the storage outlives every pointer to it: a local's
/// frame is still running, and an object a field reference points into is held by a count for as long as the
/// pointer is (see <see cref="TryMaterialiseObjectSlot"/>).
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>
    /// A reference to a global not stored through yet — what `Sequence.value += 1` on a static field compiles
    /// to. Consumed a few instructions later by a load or a store of the global itself, as a field reference
    /// is; one passed into a call would be a pointer into the program's uniform global, which a typed ref
    /// parameter cannot be, and is refused.
    /// </summary>
    private readonly Dictionary<int, int> _globalReferences = [];

    private bool TryEmitCreateGlobalReference(int global, int depth, out FletCFallbackReason? reason)
    {
        if (!TryAcceptGlobal(global, out reason))
            return false;
        if (IsCapturedGlobal(global))
        {
            reason = ObjectsUnsupported("a ref to a global a closure captures");
            return false;
        }
        ForgetSlot(depth);
        ForgetObjectSlot(depth);
        _globalReferences[depth] = global;
        return true;
    }

    private bool TryEmitLoadGlobalThroughReference(int index, int depth, int global, out FletCFallbackReason? reason)
    {
        ForgetObjectSlot(depth - 1);
        return TryStore(index, depth - 1, CTypeNames.GlobalName(global), AnyType, owned: false, out reason);
    }

    private bool TryEmitStoreGlobalThroughReference(int index, Instruction instruction, FlowState state, int depth,
        int global, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 1, out string? value, out reason) ||
            !TryConvert(value!, Effective(state, depth - 1), AnyType, out string? boxed, out reason))
            return false;
        _body.Append("    froglet_assign(&").Append(CTypeNames.GlobalName(global)).Append(", ").Append(boxed)
            .AppendLine(");");
        _globalReferences.Remove(depth - 2);
        if (instruction.OpCode == OpCode.StoreReferenceDiscard)
            return true;
        return TryPushStoredValue(index, state, depth - 1, depth - 2, out reason);
    }

    private bool TryEmitCreateLocalReference(int index, int local, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (IsCapturedSlot(local))
        {
            reason = ObjectsUnsupported("a ref to a captured variable");
            return false;
        }
        if (StructReceiver >= 0 && local == 0)
        {
            reason = ObjectsUnsupported("a ref to a struct method's `this`");
            return false;
        }
        if (_structLoanRoots.ContainsValue(local))
        {
            // The callee may assign the local or mutate it in place, and only one of the two keeps the alias
            // already on the stack naming the same struct; the virtual machine distinguishes them, C cannot.
            reason = ObjectsUnsupported("a ref to a struct local while that local is lent");
            return false;
        }

        // The callee can write the local: every loan of it on the stack gets a count of its own, and a record
        // kept as its fields becomes a real one first, since the pointer has to point at the value.
        OwnLoansOf(local, state);
        if (_virtualLocals.ContainsKey(local))
            MaterialiseLocal(local);
        IlValueType localType = typed.LocalTypes[local] ?? IlValueType.Dynamic;
        if (!TryDeclareLocal(local, localType, out reason))
            return false;
        string name = CTypeNames.LocalName(local);
        return TryStore(index, depth, localType.IsReference ? name : $"&{name}", null, owned: false, out reason);
    }

    private bool TryEmitLoadThroughReference(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (_fieldReferences.TryGetValue(depth - 1, out FieldReference? field))
        {
            ForgetObjectSlot(depth - 1);
            IlValueType type = field.CType == "FrogletValue" ? IlValueType.Dynamic : field.FieldType;
            return TryStore(index, depth - 1, FieldLvalue(field), type, owned: false, out reason);
        }

        IlValueType referenceType = Effective(state, depth - 1);
        if (!referenceType.IsReference)
        {
            reason = FletCFallbackReason.UnsupportedOpCode(OpCode.LoadReference);
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? pointer, out reason))
            return false;
        ForgetObjectSlot(depth - 1);
        return TryStore(index, depth - 1, $"(*{pointer})", referenceType.ElementType, owned: false, out reason);
    }

    private bool TryEmitStoreThroughReference(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (_fieldReferences.TryGetValue(depth - 2, out FieldReference? field))
        {
            if (!TryEmitFieldWrite(FieldLvalue(field), field.CType, field.FieldType, field.Contract, state, depth - 1,
                    out reason))
                return false;
            _fieldReferences.Remove(depth - 2);
            if (instruction.OpCode == OpCode.StoreReferenceDiscard)
                return true;
            return TryPushStoredValue(index, state, depth - 1, depth - 2, out reason);
        }

        IlValueType referenceType = Effective(state, depth - 2);
        if (!referenceType.IsReference)
        {
            reason = FletCFallbackReason.UnsupportedOpCode(instruction.OpCode);
            return false;
        }
        IlValueType element = referenceType.ElementType;
        IlValueType valueType = Effective(state, depth - 1);
        if (ConversionCanFail(valueType, element))
        {
            // Through a ref to a local the virtual machine stores any value unchecked, through a ref to a
            // field it checks the field's contract: a pointer cannot tell which it is.
            reason = ObjectsUnsupported("a store of a dynamic value through a typed ref");
            return false;
        }
        if (!TryPeek(state, depth - 2, out string? pointer, out reason) ||
            !TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (!TryConvert(value!, valueType, element, out string? converted, out reason))
            return false;
        if (CValueModel.TryGetCType(module, element) == "FrogletValue")
            _body.Append("    froglet_assign(").Append(pointer).Append(", ").Append(converted).AppendLine(");");
        else
            _body.Append("    *").Append(pointer).Append(" = ").Append(converted).AppendLine(";");
        if (instruction.OpCode == OpCode.StoreReferenceDiscard)
            return true;
        return TryPushStoredValue(index, state, depth - 1, depth - 2, out reason);
    }
}
