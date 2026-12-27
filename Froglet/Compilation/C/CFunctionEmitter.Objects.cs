using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// native-objects: classes, interfaces and structs. Entered from <see cref="TryEmitInstruction"/> before the
/// shared switch; an opcode this part does not claim returns <see langword="null"/> and the switch emits it.
/// </summary>
/// <remarks>
/// <para>
/// <b>A class instance</b> is a counted cell behind a FrogletValue, so everything the emitter already does
/// for counted values — owning and borrowing slots, the epilogue — applies unchanged. A field is reached at
/// its offset with its own C type. Every access checks the receiver as the virtual machine does (FLET2401 for
/// a field, FLET2404 for a method); the check is one compare of the class pointer, and it tells clang what the
/// cell is, which is the same trade the record receiver check makes.
/// </para>
/// <para>
/// <b>A struct</b> is a C value struct, copied by C's assignment. The virtual machine holds a struct as an
/// object and copies it at each CopyValue, so a struct read from a local without a copy is an alias of that
/// local: a method called on it, or a field written through it, changes the local. Such a read is kept as a
/// <em>loan</em> of the local's storage — no copy is made — and every use of it reads or writes the local
/// itself, at the moment the virtual machine would. If the local is reassigned while the loan is on the stack,
/// the loan is first copied out, because the virtual machine's alias then still names the old object.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>A struct loan: the depth's value is the struct stored at this lvalue, read when used.</summary>
    private readonly Dictionary<int, string> _structLoans = [];

    /// <summary>The C value type (flet_struct_N_value) of each struct loan, in case a slot becomes dynamic.</summary>
    private readonly Dictionary<int, string> _structLoanTypes = [];

    /// <summary>For a struct loan of a local, which local — so a store to it can copy the loan out first.</summary>
    private readonly Dictionary<int, int> _structLoanRoots = [];

    /// <summary>Struct values held in a variable of their own, which a method can mutate through a pointer.</summary>
    private readonly HashSet<int> _freshStructs = [];

    /// <summary>
    /// A reference to one field that has not been stored through yet — what `this.x = v` and `p.x += 1`
    /// compile to. The virtual machine builds a reference value; here it is the receiver and the field, and
    /// the store a few instructions later writes the field directly.
    /// </summary>
    private sealed record FieldReference(
        bool IsStruct, string Target, int ClassId, int FieldIndex, string CType, IlValueType FieldType,
        string? Contract, int? LoanRoot);

    private readonly Dictionary<int, FieldReference> _fieldReferences = [];

    /// <summary>Declarations of the frame cells this function uses, emitted at the top of its body.</summary>
    private readonly List<string> _frameStorage = [];

    /// <summary>The struct whose `this` this function receives by pointer, or -1.</summary>
    private int StructReceiver => objects?.StructReceiverOf(functionId) ?? -1;

    private static FletCFallbackReason ObjectsUnsupported(string what) => new(
        "FLETC1511",
        $"The C backend does not emit {what} yet.");

    /// <summary>
    /// The opcodes this part emits, or <see langword="null"/> to let the shared switch emit the instruction.
    /// </summary>
    private bool? TryEmitNativeObjects(int index, Instruction instruction, FlowState state,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int depth = state.Stack.Count;
        if (objects is null)
            return null;

        switch (instruction.OpCode)
        {
            case OpCode.LoadLocal when IsCapturedSlot(instruction.Operand):
                return TryEmitLoadCell(index, depth, CTypeNames.LocalName(instruction.Operand),
                    CellExpression(instruction.Operand), objects.CellType(functionId, instruction.Operand), out reason);

            case OpCode.LoadLocal when StructReceiver >= 0 && instruction.Operand == 0:
                if (TryGetPushedType(index, out IlValueType selfPushed, out _) && !IsStructType(selfPushed))
                    return TryBorrow(index, depth, "(*v0)", IlValueType.FromDynamic(module.Classes[StructReceiver].Name), out reason);
                PushStructLoan(depth, "(*v0)", root: null, CObjectModel.StructValueName(StructReceiver));
                return true;

            case OpCode.LoadLocal when IsStructType(typed.LocalTypes[instruction.Operand]):
                if (TryGetPushedType(index, out IlValueType localPushed, out _) && !IsStructType(localPushed))
                    return null;
                if (!TryDeclareLocal(instruction.Operand, typed.LocalTypes[instruction.Operand]!.Value, out reason))
                    return false;
                PushStructLoan(depth, CTypeNames.LocalName(instruction.Operand), instruction.Operand,
                    CValueModel.TryGetCType(module, typed.LocalTypes[instruction.Operand]!.Value));
                return true;

            case OpCode.LoadLocal when KnownParameterClosures?.TryGetValue(instruction.Operand, out int knownParameter) == true:
                return TryEmitLoadKnownClosure(index, instruction.Operand, depth, knownParameter, out reason);

            case OpCode.LoadLocal when KnownClosureLocal(instruction.Operand) is { } known:
                return TryEmitLoadKnownClosure(index, instruction.Operand, depth, known, out reason);

            case OpCode.StoreLocal when IsCapturedSlot(instruction.Operand):
                return TryEmitStoreCell(state, depth, CellExpression(instruction.Operand),
                    (functionId, instruction.Operand), out reason);

            case OpCode.GetIterationItem when module.Instructions[index + 1] is { OpCode: OpCode.StoreLocal } itemStore &&
                                              IsItemLocal(itemStore.Operand):
                // The shared iteration emits it; the item is lent by the list rather than counted.
                _borrowItemAt = index;
                return null;

            case OpCode.StoreLocal when objects.IsFrameLocal(functionId, instruction.Operand) || IsItemLocal(instruction.Operand) ||
                                        IsFieldLocal(instruction.Operand):
                return TryEmitStoreFrameLocal(instruction.Operand, state, depth, out reason);

            case OpCode.StoreLocal when StructReceiver >= 0 && instruction.Operand == 0:
                reason = ObjectsUnsupported("an assignment to a struct method's `this`");
                return false;

            case OpCode.StoreLocal:
                // The shared case stores it; a struct loan of this local is copied out first.
                SnapshotStructLoansOf(instruction.Operand, state);
                return null;

            case OpCode.FreshLocalCell:
                return TryEmitFreshCell(instruction.Operand, out reason);

            case OpCode.FreshGlobalCell:
                return TryEmitFreshGlobalCell(instruction.Operand, out reason);

            case OpCode.MakeClosure:
                return TryEmitMakeClosure(index, instruction, depth, out reason);

            case OpCode.LoadUpvalue:
                return TryEmitLoadUpvalue(index, instruction.Operand, depth, out reason);

            case OpCode.StoreUpvalue:
                return TryEmitStoreUpvalue(instruction.Operand, state, depth, out reason);

            case OpCode.CreateUpvalueReference:
                reason = ObjectsUnsupported("a ref to a captured variable");
                return false;

            case OpCode.CallValue:
                return TryEmitCallValue(index, instruction, state, depth, out reason);

            case OpCode.CreateLocalReference:
                return TryEmitCreateLocalReference(index, instruction.Operand, state, depth, out reason);

            case OpCode.CreateObjectFieldReference:
                return TryEmitCreateFieldReference(index, instruction, state, depth, out reason);

            case OpCode.CreateGlobalReference:
                return TryEmitCreateGlobalReference(instruction.Operand, depth, out reason);

            case OpCode.LoadReference when _globalReferences.TryGetValue(depth - 1, out int loadedGlobal):
                return TryEmitLoadGlobalThroughReference(index, depth, loadedGlobal, out reason);

            case OpCode.StoreReference or OpCode.StoreReferenceDiscard when _globalReferences.TryGetValue(depth - 2, out int storedGlobal):
                return TryEmitStoreGlobalThroughReference(index, instruction, state, depth, storedGlobal, out reason);

            case OpCode.Duplicate when _globalReferences.TryGetValue(depth - 1, out int duplicatedGlobal):
                ForgetSlot(depth);
                ForgetObjectSlot(depth);
                _globalReferences[depth] = duplicatedGlobal;
                return true;

            case OpCode.LoadReference when !_virtualReferences.ContainsKey(depth - 1):
                return TryEmitLoadThroughReference(index, state, depth, out reason);

            case OpCode.StoreReference or OpCode.StoreReferenceDiscard when !_virtualReferences.ContainsKey(depth - 2):
                return TryEmitStoreThroughReference(index, instruction, state, depth, out reason);

            case OpCode.Duplicate when _fieldReferences.TryGetValue(depth - 1, out FieldReference? duplicated):
                ForgetObjectSlot(depth);
                _fieldReferences[depth] = duplicated;
                return true;

            case OpCode.Duplicate when _freshStructs.Contains(depth - 1):
            {
                // The copy the shared Duplicate would make is not what the virtual machine has: both slots
                // name one object, so the second is a loan of the first one's variable.
                if (!TryPeek(state, depth - 1, out string? temporary, out reason))
                    return false;
                PushStructLoan(depth, temporary!, root: null);
                return true;
            }

            case OpCode.Duplicate when _structLoans.TryGetValue(depth - 1, out string? loaned):
                PushStructLoan(depth, loaned, _structLoanRoots.TryGetValue(depth - 1, out int loanRoot) ? loanRoot : null,
                    _structLoanTypes.TryGetValue(depth - 1, out string? loanType) ? loanType : null);
                return true;

            case OpCode.CopyValue when IsStructType(Effective(state, depth - 1)):
                return TryEmitStructCopy(index, state, depth, out reason);

            case OpCode.CheckType when module.Constants[instruction.Operand] is { Kind: FletValueKind.String } voidName &&
                                       voidName.AsString() == FletTypeFacts.Void:
                return TryEmitVoidCheck(state, depth, out reason);

            case OpCode.CheckType:
                return TryEmitObjectTypeCheck(index, instruction, state, depth, out reason);

            case OpCode.TypeIs:
                return TryEmitObjectTypeIs(index, instruction, state, depth, out reason);

            case OpCode.CreateObject:
                return TryEmitCreateObject(index, instruction, depth, out reason);

            case OpCode.GetObjectField:
                return TryEmitGetObjectField(index, instruction, state, depth, out reason);

            case OpCode.SetObjectField or OpCode.InitializeObjectField:
                return TryEmitSetObjectField(index, instruction, state, depth, out reason);

            case OpCode.CallObjectMethod:
                return TryEmitObjectMethodCall(index, instruction, state, depth, out reason);

            case OpCode.CallFlet when NeedsObjectCall(instruction.Operand):
                return TryEmitObjectAwareCall(index, instruction.Operand, state, depth, out reason);

            case OpCode.Equal or OpCode.NotEqual when IsStructType(Effective(state, depth - 2)) ||
                                                    IsStructType(Effective(state, depth - 1)):
                return TryEmitStructEquality(index, instruction, state, depth, out reason);

            case OpCode.Equal or OpCode.NotEqual when IsDynamicValue(Effective(state, depth - 2)) &&
                                                    IsDynamicValue(Effective(state, depth - 1)) &&
                                                    HasEqualityHooks:
                return TryEmitHookedEquality(index, instruction, state, depth, out reason);

            case OpCode.CallNative when nativeFunctionName?.Invoke(instruction.Operand) is "std.str" or "std.print" &&
                                        DisplaysAnObject(state, depth, instruction.Operand2):
                // The virtual machine displays a class instance through its `toString` hook, which the native
                // display runs too, or else as its name and identity number: the number counts every list and
                // map the program made, which C does not keep. A value that is always such an instance is
                // refused here; one that may be stops the program with FLET9032 when it is.
                reason = ObjectsUnsupported("the display of a class instance without a `toString` hook");
                return false;

            case OpCode.CreateList when instruction.Operand == 0 && index + 1 < typed.EndPoint &&
                                        !_labels.Contains(index + 1) &&
                                        module.Instructions[index + 1].OpCode == OpCode.StoreReferenceDiscard &&
                                        _fieldReferences.TryGetValue(depth - 1, out FieldReference? listField) &&
                                        FieldListElement(listField) is { } fieldElement:
                return TryEmitEmptyListIntoField(index, depth, listField, fieldElement, out reason);

            default:
                return null;
        }
    }

    /// <summary>
    /// An argument whose conversion to its parameter can fail, evaluated into a variable of its own and
    /// checked before the call: the virtual machine fails at the call site, so the callee must not run with
    /// the failure pending — it would run on a value the conversion could not make, and print, or crash.
    /// </summary>
    private string HoistFallibleArgument(string converted, IlValueType parameter, string site)
    {
        string name = $"a{_hoistedArguments++}_{site}";
        Declare(name, CValueModel.TryGetCType(module, parameter)!, owned: false);
        _body.Append("    ").Append(name).Append(" = ").Append(converted).AppendLine(";");
        EmitStatusCheck();
        return name;
    }

    private int _hoistedArguments;

    /// <summary>
    /// An instance of a class extending Error where an Error value is expected: the native Error is a code, a
    /// message and a site, with nowhere to keep the object an `is` or a field read would need again, so the
    /// conversion is refused rather than failing at run time where the virtual machine succeeds.
    /// </summary>
    private bool? TryConvertErrorObject(string expression, IlValueType source, IlValueType target, out string? converted,
        out FletCFallbackReason? reason)
    {
        reason = null;
        converted = null;
        if (CValueModel.TryGetCType(module, target) != CValueModel.ErrorCType ||
            CObjectModel.TryResolveClass(module, source.DynamicTypeName) is not { IsStruct: false } definition)
            return null;
        if (!CObjectModel.IsErrorClass(definition) || source.DynamicTypeName!.EndsWith('?'))
        {
            reason = ObjectsUnsupported($"an instance of '{definition.Name}' where an Error value is expected");
            return false;
        }
        // The instance is kept with the Error made from it (froglet_error_of_object), which every catch and
        // throw of this unit must then carry whole.
        _sumConversions.Add(CValueModel.ErrorDetailsUse);
        converted = $"froglet_error_of_object({expression}, -1, 0, 0, status)";
        return true;
    }

    /// <summary>
    /// `throw` of an instance of a class extending Error: the interpreter throws the instance, with the code and
    /// message its fields give, or its class name; a catch receives the instance again.
    /// </summary>
    private bool? TryEmitThrowErrorObject(FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType thrown = Effective(state, depth - 1);
        if (objects is null || thrown.DynamicTypeName is not { } name || name.EndsWith('?') ||
            CObjectModel.TryResolveClass(module, name) is not { } definition || !CObjectModel.IsErrorClass(definition))
            return null;
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        _sumConversions.Add(CValueModel.ErrorDetailsUse);
        _body.Append("    FLET_THROW(status, froglet_error_of_object(").Append(value).AppendLine(", -1, 0, 0, status));");
        _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
        return true;
    }

    /// <summary>
    /// A receiver as a dynamic value. A variable held as anything else — an Error value narrowed by `is` to an
    /// error class, a C scalar — is never an instance at run time, so the receiver check that follows fails, as
    /// the virtual machine's does, on null instead of on a value of another C type.
    /// </summary>
    private string ObjectReceiver(string receiver) =>
        !_declarations.TryGetValue(receiver, out string? cType) || cType == "FrogletValue" ? receiver
        : cType == CValueModel.ErrorCType ? $"froglet_error_object_value({receiver})"
        : "froglet_null()";

    private bool DisplaysAnObject(FlowState state, int depth, int arguments)
    {
        for (int argument = depth - arguments; argument < depth; argument++)
        {
            if (objects!.DisplayAlwaysNeedsIdentity(Effective(state, argument).DynamicTypeName))
                return true;
        }
        return false;
    }

    /// <summary>Whether the module declares a class extending Error, so an Error value may be an instance.</summary>
    private bool HasErrorClasses => objects is not null && module.Classes.Any(CObjectModel.IsErrorClass);

    /// <summary>
    /// A counted parameter this function never writes — no store, no ref taken — is used on the caller's
    /// count: the caller holds it for the length of the call (a local of its own it cannot overwrite meanwhile,
    /// since a ref to it would have given every loan a count of its own first). Retaining it on entry and
    /// releasing it on exit was an increment and a decrement per call for nothing, two per method call.
    /// </summary>
    private bool IsLentParameter(int slot)
    {
        if (slot >= typed.ParameterTypes.Length || ByValueParameter(slot) >= 0 || IsCapturedSlot(slot))
            return false;
        _lentParameters ??= ComputeLentParameters();
        return _lentParameters.Contains(slot);
    }

    private HashSet<int>? _lentParameters;

    /// <summary>
    /// A local whose value is never counted here: a lent parameter, a local holding only frame cells, a loop
    /// variable lent its items by a list that cannot change during the loop, or a local lent its value by a field
    /// (<see cref="IsFieldLocal"/>).
    /// </summary>
    private bool IsUncountedLocal(int slot) =>
        IsLentParameter(slot) || objects?.IsFrameLocal(functionId, slot) == true || IsItemLocal(slot) ||
        IsFieldLocal(slot);

    /// <summary>The GetIterationItem whose item is pushed lent, set for the length of its emission.</summary>
    private int _borrowItemAt = -1;

    /// <summary>
    /// A store into a local that only ever holds frame cells: neither what it held nor what it gets is
    /// counted, so it is a plain assignment — which is what lets clang see the frame cell never escape.
    /// </summary>
    private bool TryEmitStoreFrameLocal(int local, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        OwnLoansOf(local, state);
        _virtualLocals.Remove(local);
        IlValueType localType = typed.LocalTypes[local] ?? IlValueType.Dynamic;
        if (!TryPeek(state, depth - 1, out string? source, out reason) ||
            !TryDeclareLocal(local, localType, out reason))
            return false;
        _body.Append("    ").Append(CTypeNames.LocalName(local)).Append(" = ").Append(source).AppendLine(";");
        return true;
    }

    private HashSet<int> ComputeLentParameters()
    {
        HashSet<int> lent = [.. Enumerable.Range(0, typed.ParameterTypes.Length)];
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.StoreLocal or OpCode.CreateLocalReference)
                lent.Remove(instruction.Operand);
        }
        return lent;
    }

    /// <summary>
    /// Equality in a unit where a class defines `equals`: through froglet_equals_hooked, which runs the hook as
    /// the virtual machine does — for two instances of one class, the left one's — and can fail.
    /// </summary>
    private bool TryEmitHookedEquality(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason) ||
            !TryUseEqualsHooks(out reason))
            return false;
        string flag = $"e{index}";
        Declare(flag, "bool", owned: false);
        _body.Append("    ").Append(flag).Append(" = froglet_equals_hooked(").Append(left).Append(", ").Append(right)
            .AppendLine(", status);");
        EmitStatusCheck();
        ForgetObjectSlot(depth - 2);
        return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? flag : $"!{flag}", IlValueType.Boolean,
            owned: false, out reason);
    }

    private bool HasEqualityHooks => module.Classes.Any(definition => definition.FindMethod("equals") is not null);

    /// <summary>Every class with an `equals` hook gets its table, wherever it is first named.</summary>
    private bool TryUseEqualsHooks(out FletCFallbackReason? reason)
    {
        reason = null;
        foreach (FletClass definition in module.Classes)
        {
            if (definition.FindMethod("equals") is not null && !definition.IsInterface && !definition.IsAbstract &&
                !definition.IsStruct && !TryGetClass(definition.Id, out _, out reason))
                return false;
        }
        return true;
    }

    /// <summary>
    /// `contains` and `indexOf` on a list of references in a unit where a class defines `equals`: FletList
    /// compares each element to the value with the element's own Equals, which runs the hook and can fail.
    /// </summary>
    private bool TryEmitHookedIndexOf(int index, string list, string value, out string? search,
        out FletCFallbackReason? reason)
    {
        search = null;
        if (!TryUseEqualsHooks(out reason))
            return false;
        search = $"x{index}_found";
        Declare(search, "int64_t", owned: false);
        _body.Append("    ").Append(search).Append(" = froglet_list_index_of_hooked(").Append(list).Append(", ")
            .Append(value).AppendLine(", status);");
        EmitStatusCheck();
        return true;
    }

    // ---------------------------------------------------------------------------------------------------
    // Lists of references
    // ---------------------------------------------------------------------------------------------------

    /// <summary>A value written into a fresh element: a list of references takes a count of it.</summary>
    private static string ElementWrite(CValueModel.ListElement element, string value) =>
        element.HoldsReferences ? $"froglet_retain({value})" : value;

    /// <summary>An element overwritten in place: a list of references lets go of the old value too.</summary>
    private static string ElementStore(string items, string list, string slot, CValueModel.ListElement element,
        string value) =>
        element.HoldsReferences
            ? $"    froglet_list_store_reference({ListOf(list)}, {slot}, {value});\n"
            : $"    {items}[{slot}] = {value};\n";

    // ---------------------------------------------------------------------------------------------------
    // Slots
    // ---------------------------------------------------------------------------------------------------

    private bool IsStructType(IlValueType? type) =>
        type is { } value && CValueModel.TryGetCType(module, value) is { } cType &&
        cType.StartsWith("flet_struct_", StringComparison.Ordinal);

    private void PushStructLoan(int depth, string storage, int? root, string? structCType = null)
    {
        ForgetObjectSlot(depth);
        _scalarSlots.Remove(depth);
        _virtualSlots.Remove(depth);
        _structLoans[depth] = storage;
        if (structCType is not null)
            _structLoanTypes[depth] = structCType;
        if (root is { } local)
            _structLoanRoots[depth] = local;
        SetBorrowed(depth, true);
    }

    /// <summary>Everything this part knows about a depth, forgotten: the depth is about to hold something else.</summary>
    private void ForgetObjectSlot(int depth)
    {
        _globalReferences.Remove(depth);
        _structLoans.Remove(depth);
        _structLoanTypes.Remove(depth);
        _structLoanRoots.Remove(depth);
        _freshStructs.Remove(depth);
        _fieldReferences.Remove(depth);
        _knownClosures.Remove(depth);
    }

    private void ForgetObjectSlotsFrom(int stackCount)
    {
        foreach (int depth in _structLoans.Keys.Where(depth => depth >= stackCount).ToList())
            ForgetObjectSlot(depth);
        foreach (int depth in _freshStructs.Where(depth => depth >= stackCount).ToList())
            ForgetObjectSlot(depth);
        foreach (int depth in _fieldReferences.Keys.Where(depth => depth >= stackCount).ToList())
            ForgetObjectSlot(depth);
        foreach (int depth in _knownClosures.Keys.Where(depth => depth >= stackCount).ToList())
            ForgetObjectSlot(depth);
        foreach (int depth in _globalReferences.Keys.Where(depth => depth >= stackCount).ToList())
            ForgetObjectSlot(depth);
    }

    /// <summary>
    /// A label: the field references every edge into it carried, when they all carried the same ones — each
    /// still names its receiver as it did, nothing between the jumps having written the local it is lent from
    /// (OwnObjectLoansOf would have given it a keeper of its own, which the other edges would not share).
    /// </summary>
    private bool TryEnterFieldReferences(int label, FlowState? state, out FletCFallbackReason? reason)
    {
        reason = null;
        _enteredLabels.Add(label);
        if (!_edgeFieldReferences.Remove(label, out List<Dictionary<int, FieldReference>>? edges) ||
            edges.All(edge => edge.Count == 0))
            return true;
        Dictionary<int, FieldReference> first = edges[0];
        bool agree = state is not null && edges.All(edge => edge.Count == first.Count &&
            edge.All(entry => first.TryGetValue(entry.Key, out FieldReference? other) && other == entry.Value));
        if (!agree || first.Keys.Any(depth => depth >= state!.Stack.Count))
        {
            reason = ObjectsUnsupported("a field reference held across a jump") with
            {
                Where = $"'{_function.Name}', label {label}",
                FunctionName = _function.Name
            };
            return false;
        }
        foreach ((int depth, FieldReference reference) in first)
            _fieldReferences[depth] = reference;
        return true;
    }

    private void ClearObjectSlots()
    {
        _globalReferences.Clear();
        _structLoans.Clear();
        _structLoanRoots.Clear();
        _freshStructs.Clear();
        _fieldReferences.Clear();
        _knownClosures.Clear();
    }

    /// <summary>
    /// Called by <see cref="TryPeek"/> before it names a slot: a struct loan is read into the slot's variable
    /// now — the moment a generic consumer reads the virtual machine's alias — and a field reference becomes a
    /// real pointer, which is what passing it as a `ref` argument needs.
    /// </summary>
    private bool TryMaterialiseObjectSlot(FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (_globalReferences.ContainsKey(depth))
        {
            reason = ObjectsUnsupported("a ref to a global passed as a value or to a function");
            return false;
        }
        if (_structLoans.TryGetValue(depth, out string? storage) &&
            CValueModel.TryGetCType(module, Effective(state, depth)) is { } structType)
        {
            string borrowed = CTypeNames.StackName(depth, structType, owned: false);
            Declare(borrowed, structType, owned: false);
            _body.Append("    ").Append(borrowed).Append(" = ").Append(storage).AppendLine(";");
            return true;
        }

        if (_fieldReferences.TryGetValue(depth, out FieldReference? field))
        {
            string pointerType = field.CType + " *";
            string pointer = CTypeNames.StackName(depth, pointerType, owned: true);
            Declare(pointer, pointerType, owned: false);
            if (!field.IsStruct)
            {
                // The pointer is only as good as the object it points into: a count is held on the object
                // for as long as the slot may be used, as the virtual machine's reference holds it.
                string keeper = $"{pointer}_object";
                Declare(keeper, "FrogletValue", owned: true);
                _body.Append("    froglet_assign(&").Append(keeper).Append(", ").Append(field.Target).AppendLine(");");
            }
            _body.Append("    ").Append(pointer).Append(" = &").Append(FieldLvalue(field)).AppendLine(";");
            _fieldReferences.Remove(depth);
            SetBorrowed(depth, false);
        }
        return true;
    }

    /// <summary>The lvalue of a field reference's field.</summary>
    /// <summary>The element of the list a field holds, by its contract: `var items: List&lt;Int&gt;`.</summary>
    private CValueModel.ListElement? FieldListElement(FieldReference field)
    {
        if (field.IsStruct || field.CType != "FrogletValue" || field.Contract is not { } contract)
            return null;
        return CValueModel.TryGetListElement(module, contract.EndsWith('?') ? contract[..^1] : contract);
    }

    /// <summary>
    /// `this.items = List&lt;Int&gt;()`: an empty list, born `List&lt;Any&gt;`, stored straight into a field
    /// whose contract is a list type. No check comes between them to type it, as one does after a local's
    /// `List&lt;Int&gt; values = []`, so the field's contract does: the list is made with the field's element
    /// type and stored there in one step, the store fused.
    /// </summary>
    private bool TryEmitEmptyListIntoField(int index, int depth, FieldReference field, CValueModel.ListElement element,
        out FletCFallbackReason? reason)
    {
        reason = null;
        UseList(element);
        string scratch = Scratch(depth);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_list_new(&").Append(element.DefinitionName)
            .AppendLine(", 0, status));");
        EmitStatusCheck();
        _body.Append("    froglet_move(&").Append(FieldLvalue(field)).Append(", froglet_take(&").Append(scratch)
            .AppendLine("));");
        _fieldReferences.Remove(depth - 1);
        ForgetSlot(depth - 1);
        ForgetObjectSlot(depth - 1);
        _fused.Add(index + 1);
        return true;
    }

    private static string FieldLvalue(FieldReference field) => field.IsStruct
        ? $"{field.Target}.{CObjectModel.FieldName(field.FieldIndex)}"
        : $"FROGLET_FIELD({field.Target}, {field.CType}, {CObjectModel.ClassCellName(field.ClassId)}, " +
          $"{CObjectModel.FieldName(field.FieldIndex)})";

    /// <summary>
    /// A local about to be overwritten: a struct loan of it is copied out first, since the virtual machine's
    /// alias keeps naming the old object.
    /// </summary>
    private void SnapshotStructLoansOf(int local, FlowState state)
    {
        foreach ((int depth, int root) in _structLoanRoots.ToList())
        {
            if (root != local || depth >= state.Stack.Count)
                continue;
            if (CValueModel.TryGetCType(module, Effective(state, depth)) is not { } structType)
                continue;
            string copy = CTypeNames.StackName(depth, structType, owned: true);
            Declare(copy, structType, owned: false);
            _body.Append("    ").Append(copy).Append(" = ").Append(_structLoans[depth]).AppendLine(";");
            ForgetObjectSlot(depth);
            SetBorrowed(depth, false);
            _freshStructs.Add(depth);
        }
    }

    /// <summary>Called by <see cref="OwnLoansOf"/>: a field reference lent from the local gets a count of its own.</summary>
    private void OwnObjectLoansOf(int local, FlowState state)
    {
        SnapshotStructLoansOf(local, state);
        foreach ((int depth, FieldReference field) in _fieldReferences.ToList())
        {
            if (field.LoanRoot != local || field.IsStruct)
                continue;
            string keeper = $"x{depth}_object_{_ownedFieldReferences++}";
            Declare(keeper, "FrogletValue", owned: true);
            _body.Append("    froglet_assign(&").Append(keeper).Append(", ").Append(field.Target).AppendLine(");");
            _fieldReferences[depth] = field with { Target = keeper, LoanRoot = null };
        }
    }

    private int _ownedFieldReferences;

    /// <summary>
    /// The field references each edge into a label not yet reached carried below the stack top: the target of
    /// `a.f = b ?? c` stays a field reference across the jumps of `??`, and the label takes it up when every
    /// edge into it carried the same one.
    /// </summary>
    private readonly Dictionary<int, List<Dictionary<int, FieldReference>>> _edgeFieldReferences = [];

    private readonly HashSet<int> _enteredLabels = [];

    /// <summary>
    /// A jump: struct loans that survive it are copied into their slot. A field reference that survives it is
    /// handed to a label further on (TryEnterFieldReferences); one held across a back edge, or a global's, is
    /// refused.
    /// </summary>
    private bool TryNormaliseObjectSlots(FlowState state, int target, int surviving, out FletCFallbackReason? reason)
    {
        reason = null;
        Dictionary<int, FieldReference> carried = _fieldReferences.Where(entry => entry.Key < surviving)
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        if ((carried.Count > 0 && _enteredLabels.Contains(target)) || _globalReferences.Keys.Any(depth => depth < surviving))
        {
            reason = ObjectsUnsupported("a field reference held across a jump");
            return false;
        }
        if (!_edgeFieldReferences.TryGetValue(target, out List<Dictionary<int, FieldReference>>? edges))
            _edgeFieldReferences[target] = edges = [];
        edges.Add(carried);
        foreach (int depth in _structLoans.Keys.Where(depth => depth < surviving).Order().ToList())
        {
            if (CValueModel.TryGetCType(module, Effective(state, depth)) is not { } structType)
                continue;
            string owned = CTypeNames.StackName(depth, structType, owned: true);
            if (structType == "FrogletValue" && _structLoanTypes.TryGetValue(depth, out string? actualStruct) &&
                CObjectModel.StructIdOfValueName(actualStruct) is >= 0 and var structId)
            {
                objects?.UseBoxedStruct(structId);
                Declare(owned, "FrogletValue", owned: true);
                _body.Append("    froglet_move(&").Append(owned).Append(", ").Append(actualStruct)
                    .Append("_box(").Append(_structLoans[depth]).AppendLine(", status));");
                EmitStatusCheck();
            }
            else
            {
                Declare(owned, structType, owned: false);
                _body.Append("    ").Append(owned).Append(" = ").Append(_structLoans[depth]).AppendLine(";");
            }
            ForgetObjectSlot(depth);
            SetBorrowed(depth, false);
        }
        return true;
    }

    // ---------------------------------------------------------------------------------------------------
    // Objects and structs
    // ---------------------------------------------------------------------------------------------------

    private bool TryGetClass(int classId, out FletClass? definition, out FletCFallbackReason? reason)
    {
        reason = null;
        definition = (uint)classId < (uint)module.Classes.Count ? module.Classes[classId] : null;
        if (definition is null)
        {
            reason = FletCFallbackReason.UnexpectedStack($"class id {classId} is outside the module");
            return false;
        }
        if (definition.IsStruct)
        {
            if (CObjectModel.TryGetStructFieldTypes(module, definition) is null)
            {
                reason = ObjectsUnsupported($"the struct '{definition.Name}', whose fields are not all Int, Float or Bool");
                return false;
            }
        }
        else
        {
            foreach (FletField field in definition.Fields)
            {
                if (CObjectModel.TryGetClassFieldCType(module, field) is null)
                {
                    reason = FletCFallbackReason.UnsupportedType(
                        field.TypeName ?? "?", $"the field '{definition.Name}.{field.Name}'");
                    return false;
                }
            }
        }
        objects!.UseClass(classId);
        return true;
    }

    private bool TryEmitCreateObject(int index, Instruction instruction, int depth, out FletCFallbackReason? reason)
    {
        if (!TryGetClass(instruction.Operand, out FletClass? definition, out reason))
            return false;
        if (definition!.IsInterface || definition.IsAbstract)
        {
            reason = ObjectsUnsupported($"an instance of the abstract '{definition.Name}'");
            return false;
        }

        if (definition.IsStruct)
        {
            string[] types = CObjectModel.TryGetStructFieldTypes(module, definition)!;
            string[] values = new string[types.Length];
            for (int field = 0; field < types.Length; field++)
            {
                if (!TryRenderFieldDefault(definition, field, types[field], out values[field]!, out reason))
                    return false;
            }
            string literal = types.Length == 0
                ? $"({CObjectModel.StructValueName(definition.Id)}){{ 0 }}"
                : $"({CObjectModel.StructValueName(definition.Id)}){{ {string.Join(", ", values)} }}";
            if (!TryStore(index, depth, literal, null, owned: false, out reason))
                return false;
            _freshStructs.Add(depth);
            return true;
        }

        string scratch = Scratch(depth);
        if (objects!.IsFrameSite(functionId, index))
        {
            // Never outlives this frame: its storage is a local, which clang keeps in registers.
            string storage = $"o{index}";
            _frameStorage.Add($"{CObjectModel.ClassCellName(definition.Id)} {storage};");
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_object_frame(&").Append(storage)
                .Append(".header, &").Append(CObjectModel.ClassDefinitionName(definition.Id)).AppendLine("));");
        }
        else
        {
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_object_new(&")
                .Append(CObjectModel.ClassDefinitionName(definition.Id)).AppendLine(", status));");
            EmitStatusCheck();
        }
        for (int field = 0; field < definition.Fields.Count; field++)
        {
            string cType = CObjectModel.TryGetClassFieldCType(module, definition.Fields[field])!;
            // A field typed with a collection starts as an empty one of its own, as FletObject builds it.
            // Persistent collections have immutable empty constants in bytecode. Native code
            // still needs to construct the matching typed collection and check allocation.
            FletField declared = definition.Fields[field];
            if (declared.DefaultKind != FletFieldDefaultKind.Value ||
                declared.DefaultValue.Kind is FletValueKind.PersistentList or FletValueKind.PersistentMap)
            {
                if (!TryEmitEmptyCollectionField(scratch, definition, field, cType, out reason))
                    return false;
                continue;
            }
            if (!TryRenderFieldDefault(definition, field, cType, out string? value, out reason))
                return false;
            // A counted field starts null, which the allocation already wrote.
            if (value is "froglet_null()")
                continue;
            _body.Append("    ").Append(ObjectFieldLvalue(scratch, definition.Id, field, cType)).Append(" = ")
                .Append(value).AppendLine(";");
            // An empty collection is allocated, which can fail; the object in the scratch slot is released
            // at the epilogue with what it already holds.
            if (definition.Fields[field].DefaultKind != FletFieldDefaultKind.Value)
                EmitStatusCheck();
        }
        return TryStoreOwnedFromScratch(index, depth, scratch, out reason);
    }

    private static string ObjectFieldLvalue(string receiver, int classId, int field, string cType) =>
        $"FROGLET_FIELD({receiver}, {cType}, {CObjectModel.ClassCellName(classId)}, {CObjectModel.FieldName(field)})";

    /// <summary>A field's declared default, as a C expression of the field's C type.</summary>
    private bool TryRenderFieldDefault(FletClass definition, int fieldIndex, string cType, out string? value,
        out FletCFallbackReason? reason)
    {
        reason = null;
        value = null;
        FletField field = definition.Fields[fieldIndex];
        if (field.DefaultKind != FletFieldDefaultKind.Value)
        {
            // A field declared without a value gets an empty collection of its own type, as the virtual
            // machine's CreateEmptyCollection makes one per instance.
            string contract = field.RuntimeTypeName ?? field.TypeName ?? string.Empty;
            contract = contract.EndsWith('?') ? contract[..^1] : contract;
            if (field.DefaultKind == FletFieldDefaultKind.EmptyList && cType == "FrogletValue" &&
                CValueModel.TryGetListElement(module, contract) is { } element)
            {
                UseList(element);
                value = $"froglet_list_new(&{element.DefinitionName}, 0, status)";
                return true;
            }
            if (field.DefaultKind == FletFieldDefaultKind.EmptyMap && cType == "FrogletValue" &&
                CValueModel.TryGetMapLayout(module, contract) is { } layout)
            {
                UseMap(layout);
                value = $"froglet_map_new(&{layout.DefinitionName}, status)";
                return true;
            }
            reason = ObjectsUnsupported($"the empty-collection default of '{definition.Name}.{field.Name}'");
            return false;
        }

        FletValue constant = field.DefaultValue;
        value = (constant.Kind, cType) switch
        {
            (FletValueKind.Integer, "int64_t") => CObjectModel.Literal(constant.AsInteger()),
            (FletValueKind.Integer, "double") => $"((double){CObjectModel.Literal(constant.AsInteger())})",
            (FletValueKind.Float, "double") => RenderDouble(constant.AsFloat()),
            (FletValueKind.Bool, "bool") => constant.AsBoolean() ? "true" : "false",
            (FletValueKind.Null, "FrogletValue") => "froglet_null()",
            (FletValueKind.Integer, "FrogletValue") => $"froglet_from_i64({CObjectModel.Literal(constant.AsInteger())})",
            (FletValueKind.Float, "FrogletValue") => $"froglet_from_f64({RenderDouble(constant.AsFloat())})",
            (FletValueKind.Bool, "FrogletValue") => $"froglet_from_bool({(constant.AsBoolean() ? "true" : "false")})",
            (FletValueKind.String, "FrogletValue") => FieldDefaultText(definition, fieldIndex, constant.AsString()),
            // A struct field has no literal default: every init assigns it on every path (FLET1433), so the
            // zeroed value only stands until then. The VM holds null there; a read before the assignment is
            // the one place the two differ.
            (FletValueKind.Null, _) when cType.StartsWith("flet_struct_", StringComparison.Ordinal) => $"({cType}){{ 0 }}",
            _ => null
        };
        if (value is null)
        {
            reason = ObjectsUnsupported($"the default value of '{definition.Name}.{field.Name}'");
            return false;
        }
        return true;
    }

    /// <summary>
    /// The empty collection a field typed with one starts as — a List, a Map, a Set, a Deque or a PriorityQueue —
    /// written into the new object's field, with the cycle mark when its type can reach itself.
    /// </summary>
    private bool TryEmitEmptyCollectionField(string scratch, FletClass definition, int fieldIndex, string cType,
        out FletCFallbackReason? reason)
    {
        reason = null;
        FletField field = definition.Fields[fieldIndex];
        string typeName = field.RuntimeTypeName ?? field.TypeName ?? string.Empty;
        string? make = null;
        bool persistent = false;
        if (cType == "FrogletValue" && !typeName.EndsWith('?'))
        {
            if (field.DefaultKind == FletFieldDefaultKind.EmptyList &&
                CValueModel.TryGetListElement(module, typeName) is { } element)
            {
                UseList(element);
                make = $"froglet_list_new(&{element.DefinitionName}, 0, status)";
            }
            else if (field.DefaultKind == FletFieldDefaultKind.EmptyMap &&
                     CValueModel.TryGetMapLayout(module, typeName) is { } map)
            {
                UseMap(map);
                make = $"froglet_map_new(&{map.DefinitionName}, status)";
            }
            else if (field.DefaultKind == FletFieldDefaultKind.Value &&
                     CValueModel.TryGetCollectionLayout(module, typeName) is { IsPersistent: true } immutable &&
                     (immutable.IsPersistentList
                         ? field.DefaultValue.Kind == FletValueKind.PersistentList && field.DefaultValue.AsPersistentList().Count == 0
                         : field.DefaultValue.Kind == FletValueKind.PersistentMap && field.DefaultValue.AsPersistentMap().Count == 0))
            {
                persistent = true;
                UseCollection(immutable);
                make = CollectionConstructor(immutable);
            }
            else if (field.DefaultKind != FletFieldDefaultKind.Value &&
                     CValueModel.TryGetCollectionLayout(module, typeName) is { } layout &&
                     field.DefaultKind == layout.Collection switch
                     {
                         FletTypeFacts.Set => FletFieldDefaultKind.EmptySet,
                         FletTypeFacts.Deque => FletFieldDefaultKind.EmptyDeque,
                         FletTypeFacts.PriorityQueue => FletFieldDefaultKind.EmptyPriorityQueue,
                         FletTypeFacts.SortedSet => FletFieldDefaultKind.EmptySortedSet,
                         FletTypeFacts.SortedMap => FletFieldDefaultKind.EmptySortedMap,
                         FletTypeFacts.SlotMap => FletFieldDefaultKind.EmptySlotMap,
                         _ => FletFieldDefaultKind.Value
                     })
            {
                UseCollection(layout);
                make = CollectionConstructor(layout);
            }
        }
        if (make is null)
        {
            reason = ObjectsUnsupported($"the empty-collection default of '{definition.Name}.{field.Name}'");
            return false;
        }
        string lvalue = ObjectFieldLvalue(scratch, definition.Id, fieldIndex, cType);
        _body.Append("    ").Append(lvalue).Append(" = ").Append(make).AppendLine(";");
        EmitStatusCheck();
        if (!persistent && field.DefaultKind != FletFieldDefaultKind.EmptyList && objects?.IsCyclicType(typeName) == true)
            _body.Append("    ").Append(lvalue).AppendLine(".auxiliary = FROGLET_AUX_CYCLIC;");
        return true;
    }

    /// <summary>A String default as a static literal, which an immortal count keeps from ever being freed.</summary>
    private string FieldDefaultText(FletClass definition, int fieldIndex, string text)
    {
        string name = $"flet_text_default_{definition.Id}_{fieldIndex}";
        _unitDefinitions.TryAdd(name, CValueModel.RenderTextLiteral(name, text));
        return $"froglet_from_text(&{name}.header)";
    }

    private static string RenderDouble(double value)
    {
        if (double.IsNaN(value))
            return "((double)NAN)";
        if (double.IsInfinity(value))
            return value > 0 ? "INFINITY" : "-INFINITY";
        string text = Froglet.Runtime.FletFloatText.Shortest(value);
        return text.IndexOfAny(['.', 'e', 'E']) < 0 ? text + ".0" : text;
    }

    /// <summary>
    /// The receiver check the virtual machine makes before a field access: the value must be an instance of a
    /// class compatible with the one the instruction names (FLET2401).
    /// </summary>
    private void EmitObjectReceiverCheck(string receiver, int classId, int receiverDepth = -1)
    {
        if (IsThisOf(receiverDepth, classId))
            return;
        IReadOnlyList<FletClass> members = objects!.ConcreteClassesOf(module.Classes[classId]);
        string test = members.Count == 1
            ? $"froglet_is_object_of({receiver}, &{CObjectModel.ClassDefinitionName(members[0].Id)})"
            : $"froglet_is_instance({receiver}, &{objects.UseClassSet(module.Classes[classId])})";
        foreach (FletClass member in members)
        {
            if (member.IsStruct)
                objects.UseBoxedStruct(member.Id);
            else
                objects.UseClass(member.Id);
        }
        _body.Append("    if (!").Append(test).AppendLine(") {");
        _body.Append("        froglet_fail(status, \"FLET2401\", \"Invalid field access for class '")
            .Append(module.Classes[classId].Name).AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
    }

    private static IlValueType FieldIlType(FletField field) =>
        IlValueType.FromDynamic(field.RuntimeTypeName ?? field.TypeName ?? FletTypeFacts.Any);

    private bool TryEmitGetObjectField(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        if (!TryGetClass(instruction.Operand2, out FletClass? definition, out reason))
            return false;
        int fieldIndex = instruction.Operand;
        if ((uint)fieldIndex >= (uint)definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack($"field {fieldIndex} is outside '{definition.Name}'");
            return false;
        }
        FletField field = definition.Fields[fieldIndex];
        IlValueType fieldType = FieldIlType(field);

        if (definition.IsStruct)
        {
            string storage;
            if (_structLoans.TryGetValue(depth - 1, out string? loaned))
            {
                storage = loaned;
            }
            else
            {
                if (!TryPeek(state, depth - 1, out string? value, out reason))
                    return false;
                storage = value!;
                // A struct held boxed — a `Span?` after its null test — is read in its cell, once the value is
                // known to be one: null fails as the virtual machine's read of a field of null does (FLET2401).
                if (IsDynamicValue(Effective(state, depth - 1)))
                {
                    if (!CObjectModel.IsBoxedValue(module, definition.Name))
                    {
                        reason = ObjectsUnsupported($"a field read of a dynamic value of the struct '{definition.Name}'");
                        return false;
                    }
                    EmitObjectReceiverCheck(storage, definition.Id);
                    storage = $"((const {CObjectModel.BoxedStructCellName(definition.Id)} *){storage}.payload.reference)->value";
                }
            }
            ForgetObjectSlot(depth - 1);
            return TryStore(index, depth - 1, $"{storage}.{CObjectModel.FieldName(fieldIndex)}", fieldType,
                owned: false, out reason);
        }

        if (!TryPeek(state, depth - 1, out string? receiver, out reason))
            return false;
        receiver = ObjectReceiver(receiver!);
        EmitObjectReceiverCheck(receiver!, definition.Id, depth - 1);
        string cType = CObjectModel.TryGetClassFieldCType(module, field)!;
        string access = ObjectFieldLvalue(receiver!, definition.Id, fieldIndex, cType);
        // The virtual machine's read names the struct the object holds, so that `note.span.start = 10` writes
        // into it: the field of an object this slot only borrows is lent on, the local it came from being the
        // loan's root (overwriting it copies the loan out first). An object the slot owns is about to go, so
        // its struct is copied out, and a write into that copy is refused as before.
        if (cType.StartsWith("flet_struct_", StringComparison.Ordinal) && IsBorrowed(depth - 1) &&
            TryGetPushedType(index, out IlValueType fieldPushed, out _) && IsStructType(fieldPushed))
        {
            int? root = _loanRoots.TryGetValue(depth - 1, out int owner) ? owner : null;
            _loanRoots.Remove(depth - 1);
            PushStructLoan(depth - 1, access, root, cType);
            return true;
        }
        // A reference read out of an object that stays alive is lent rather than counted when the very next
        // operations only look at it: `this.tokens[i]`, `this.tokens.length`, `this.parts.add(text)`. Counting
        // it cost an increment and a decrement per read, and the decrement made a cell that may be in a cycle
        // a candidate for the cycle collector each time.
        if (cType == "FrogletValue" && IsBorrowed(depth - 1) &&
            (FieldValueIsUsedAtOnce(index, depth - 1) || IsFieldLocalRead(index)))
        {
            // The receiver's loan root becomes the field's: overwriting that local gives the field a count first.
            int? root = _loanRoots.TryGetValue(depth - 1, out int owner) ? owner : null;
            return TryBorrow(index, depth - 1, access, IlValueType.Dynamic, out reason, loanRoot: root);
        }
        return TryStore(index, depth - 1, access, cType == "FrogletValue" ? IlValueType.Dynamic : fieldType,
            owned: false, out reason);
    }

    /// <summary>
    /// Whether the value a field read leaves in <paramref name="slot"/> is consumed by straight-line code that
    /// cannot release it first: no label and no store between the read and the one operation that pops it; no
    /// call but of a List method that drops nothing or of a function that leaves the heap as it is
    /// (<see cref="CHeapEffects"/>); and that operation only reads it (a field, a property, an index, such a
    /// call, or the return, which counts what it hands over). Anything else and the read keeps its count.
    /// </summary>
    private bool FieldValueIsUsedAtOnce(int index, int slot)
    {
        for (int at = index + 1; at < typed.EndPoint && at < module.Instructions.Count; at++)
        {
            if (_labels.Contains(at))
                return false;
            int stateIndex = at - _function.EntryPoint;
            if (stateIndex < 0 || stateIndex >= typed.States.Length || typed.States[stateIndex] is not { } before)
                return false;
            Instruction next = module.Instructions[at];
            int count = before.Stack.Count;
            int popped;
            switch (next.OpCode)
            {
                case OpCode.LoadLocal or OpCode.LoadConstant:
                    popped = 0;
                    break;
                case OpCode.GetObjectField or OpCode.GetNativeProperty or OpCode.Return:
                    popped = 1;
                    break;
                case OpCode.GetIndex:
                    popped = 2;
                    break;
                case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder or
                    OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual
                    when count >= 2 && count - 2 > slot &&
                         !IsDynamicValue(before.Stack[count - 1]) && !IsDynamicValue(before.Stack[count - 2]):
                    popped = 2;
                    break;
                case OpCode.CallNativeMethod
                    when CHeapEffects.IsNonDroppingListMethod(module, next.Operand) &&
                         count - next.Operand2 - 1 >= 0 &&
                         FletTypeFacts.IsListType(before.Stack[count - next.Operand2 - 1].DisplayName):
                    popped = next.Operand2 + 1;
                    break;
                case OpCode.CallFlet when CHeapEffects.PreservesHeap(module, next.Operand):
                    popped = module.Functions[next.Operand].ParameterCount;
                    break;
                default:
                    return false;
            }
            if (count - popped <= slot)
                return next.OpCode != OpCode.Return || count - 1 == slot;
        }
        return false;
    }

    /// <summary>
    /// Writes a value into a field as the virtual machine's field store does: a value that cannot satisfy the
    /// field's contract is FLET2403. A value whose C type already is the field's cannot fail, so it is a plain
    /// store; a dynamic value is checked first.
    /// </summary>
    private bool TryEmitFieldWrite(string lvalue, string cType, IlValueType fieldType, string? contract,
        FlowState state, int valueDepth, out FletCFallbackReason? reason)
    {
        IlValueType valueType = Effective(state, valueDepth);
        if (!TryPeek(state, valueDepth, out string? value, out reason))
            return false;

        bool needsCheck = contract is not null && IsDynamicValue(valueType) &&
            !StaticallySatisfies(valueType, contract) &&
            contract != FletTypeFacts.Any + "?";
        if (needsCheck)
        {
            if (checkTable(contract!) is not { } table)
            {
                reason = FletCFallbackReason.UnsupportedType(contract!, "a field's contract");
                return false;
            }
            _body.Append("    if (!").Append(objects!.AcceptsExpression(contract!, table, value!)).AppendLine(") {");
            _body.AppendLine("        froglet_fail(status, \"FLET2403\", \"A field rejected a value of another type.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        IlValueType target = cType == "FrogletValue" ? IlValueType.Dynamic : fieldType;
        if (!TryConvert(value!, valueType, target, out string? converted, out reason))
            return false;
        if (ConversionCanFail(valueType, target))
            EmitStatusCheck();
        if (cType == "FrogletValue")
            _body.Append("    froglet_assign(&").Append(lvalue).Append(", ").Append(converted).AppendLine(");");
        else
            _body.Append("    ").Append(lvalue).Append(" = ").Append(converted).AppendLine(";");
        return true;
    }

    private bool TryEmitSetObjectField(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        if (!TryGetClass(instruction.Operand2, out FletClass? definition, out reason))
            return false;
        int fieldIndex = instruction.Operand;
        if ((uint)fieldIndex >= (uint)definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack($"field {fieldIndex} is outside '{definition.Name}'");
            return false;
        }
        FletField field = definition.Fields[fieldIndex];
        if (field.IsConst)
        {
            reason = ObjectsUnsupported($"an assignment to the constant field '{definition.Name}.{field.Name}'");
            return false;
        }

        FieldReference? reference = TryMakeFieldReference(state, depth - 2, definition, fieldIndex, out reason);
        if (reference is null)
            return false;
        if (!TryEmitFieldWrite(FieldLvalue(reference), reference.CType, reference.FieldType, reference.Contract,
                state, depth - 1, out reason))
            return false;
        // The field store leaves the stored value on the stack.
        return TryPushStoredValue(index, state, depth - 1, depth - 2, out reason);
    }

    /// <summary>Moves the value at <paramref name="from"/> down to <paramref name="to"/>, as a store leaves it.</summary>
    private bool TryPushStoredValue(int index, FlowState state, int from, int to, out FletCFallbackReason? reason)
    {
        // Popped right away, as a field initialisation's value is: nothing to keep, and a variable written
        // and never read would not compile.
        if (index + 1 < typed.EndPoint && !_labels.Contains(index + 1) &&
            module.Instructions[index + 1].OpCode == OpCode.Pop)
        {
            reason = null;
            ForgetSlot(to);
            ForgetObjectSlot(to);
            return true;
        }
        IlValueType valueType = Effective(state, from);
        if (!TryPeek(state, from, out string? value, out reason))
            return false;
        ForgetObjectSlot(to);
        return TryStore(index, to, value!, valueType, owned: false, out reason);
    }

    private FieldReference? TryMakeFieldReference(FlowState state, int receiverDepth, FletClass definition,
        int fieldIndex, out FletCFallbackReason? reason)
    {
        reason = null;
        FletField field = definition.Fields[fieldIndex];
        IlValueType fieldType = FieldIlType(field);
        string? contract = field.RuntimeTypeName ?? field.TypeName;
        if (definition.IsStruct)
        {
            string storage;
            int? root = null;
            if (_structLoans.TryGetValue(receiverDepth, out string? loaned))
            {
                storage = loaned;
                root = _structLoanRoots.TryGetValue(receiverDepth, out int local) ? local : null;
            }
            else if (_freshStructs.Contains(receiverDepth) && !IsDynamicValue(Effective(state, receiverDepth)))
            {
                if (!TryPeek(state, receiverDepth, out string? value, out reason))
                    return null;
                storage = value!;
            }
            else
            {
                reason = ObjectsUnsupported("a field write into a struct that is not a variable");
                return null;
            }
            string structFieldType = CObjectModel.TryGetStructFieldTypes(module, definition)![fieldIndex];
            return new FieldReference(true, storage, definition.Id, fieldIndex, structFieldType, fieldType, contract, root);
        }

        if (!TryPeek(state, receiverDepth, out string? receiver, out reason))
            return null;
        receiver = ObjectReceiver(receiver!);
        EmitObjectReceiverCheck(receiver!, definition.Id, receiverDepth);
        string cType = CObjectModel.TryGetClassFieldCType(module, field)!;
        int? loanRoot = IsBorrowed(receiverDepth) && _loanRoots.TryGetValue(receiverDepth, out int owner) ? owner : null;
        return new FieldReference(false, receiver!, definition.Id, fieldIndex, cType, fieldType, contract, loanRoot);
    }

    private bool TryEmitCreateFieldReference(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        _ = index;
        if (!TryGetClass(instruction.Operand2, out FletClass? definition, out reason))
            return false;
        int fieldIndex = instruction.Operand;
        if ((uint)fieldIndex >= (uint)definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack($"field {fieldIndex} is outside '{definition.Name}'");
            return false;
        }
        if (definition.Fields[fieldIndex].IsConst)
        {
            reason = ObjectsUnsupported($"a ref to the constant field '{definition.Name}.{definition.Fields[fieldIndex].Name}'");
            return false;
        }

        FieldReference? reference = TryMakeFieldReference(state, depth - 1, definition, fieldIndex, out reason);
        if (reference is null)
            return false;
        // The receiver's variable stays where it is; the slot now stands for the field.
        _structLoans.Remove(depth - 1);
        _structLoanRoots.Remove(depth - 1);
        _freshStructs.Remove(depth - 1);
        _knownClosures.Remove(depth - 1);
        _fieldReferences[depth - 1] = reference;
        return true;
    }

    private bool TryEmitStructCopy(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        // A value already in a variable of its own is unaliased: copying it is having it.
        if (_freshStructs.Contains(depth - 1))
            return true;
        IlValueType structType = Effective(state, depth - 1);
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        ForgetObjectSlot(depth - 1);
        if (!TryStore(index, depth - 1, value!, structType, owned: false, out reason))
            return false;
        _freshStructs.Add(depth - 1);
        return true;
    }

    private bool TryEmitStructEquality(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType leftType = Effective(state, depth - 2);
        IlValueType rightType = Effective(state, depth - 1);
        string? leftC = CValueModel.TryGetCType(module, leftType);
        // A struct against a dynamic value: the struct is boxed (CObjectModel.IsBoxedValue), and the runtime's
        // equality decides as FletValue.Equals does — another class, a null or a number is simply not equal.
        if (IsStructType(leftType) != IsStructType(rightType) &&
            IsDynamicValue(IsStructType(leftType) ? rightType : leftType))
        {
            bool hooked = HasEqualityHooks;
            if (!TryPeek(state, depth - 2, out string? leftValue, out reason) ||
                !TryPeek(state, depth - 1, out string? rightValue, out reason) ||
                !TryConvert(leftValue!, leftType, IlValueType.Dynamic, out string? leftBoxed, out reason) ||
                !TryConvert(rightValue!, rightType, IlValueType.Dynamic, out string? rightBoxed, out reason) ||
                (hooked && !TryUseEqualsHooks(out reason)))
                return false;
            string boxedFlag = $"e{index}";
            Declare(boxedFlag, "bool", owned: false);
            _body.Append("    ").Append(boxedFlag).Append(hooked ? " = froglet_equals_hooked(" : " = froglet_equals(")
                .Append(leftBoxed).Append(", ").Append(rightBoxed).AppendLine(hooked ? ", status);" : ");");
            if (hooked)
                EmitStatusCheck();
            ForgetObjectSlot(depth - 2);
            return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? boxedFlag : $"!{boxedFlag}",
                IlValueType.Boolean, owned: false, out reason);
        }
        if (leftC != CValueModel.TryGetCType(module, rightType) ||
            CObjectModel.TryResolveClass(module, leftType.DynamicTypeName) is not { } definition)
        {
            reason = ObjectsUnsupported("an equality between a struct and another type");
            return false;
        }
        if (definition.FindMethod("equals") is { FunctionId: >= 0 } structHook)
        {
            // A struct's hook is its method: `this` the left struct, by pointer, the other by value.
            if (calleeName(structHook.FunctionId) is not { } hookName ||
                calleeReturn?.Invoke(structHook.FunctionId) is not { IsBoolean: true } ||
                calleeParameters(structHook.FunctionId) is not { Length: 2 })
            {
                reason = ObjectsUnsupported($"the `equals` hook of the struct '{definition.Name}'");
                return false;
            }
            if (!TryRenderArguments(structHook.FunctionId, state, depth - 2, 0, out string? hookArguments, out reason))
                return false;
            string hookResult = $"e{index}";
            Declare(hookResult, "bool", owned: false);
            _body.Append("    ").Append(hookResult).Append(" = ").Append(hookName).Append('(').Append(hookArguments)
                .AppendLine("status);");
            EmitStatusCheck();
            ForgetObjectSlot(depth - 2);
            return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? hookResult : $"!{hookResult}",
                IlValueType.Boolean, owned: false, out reason);
        }
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;

        // The virtual machine compares two structs of one class field by field with FletValue.Equals, under
        // which NaN equals NaN: froglet_eq_f64 for a Float, the bits for the rest.
        string[] types = CObjectModel.TryGetStructFieldTypes(module, definition)!;
        List<string> terms = [];
        for (int field = 0; field < types.Length; field++)
        {
            string name = CObjectModel.FieldName(field);
            terms.Add(types[field] == "double"
                ? $"froglet_eq_f64({left}.{name}, {right}.{name})"
                : $"({left}.{name} == {right}.{name})");
        }
        string equal = terms.Count == 0 ? "true" : $"({string.Join(" && ", terms)})";
        ForgetObjectSlot(depth - 2);
        return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? equal : $"!{equal}",
            IlValueType.Boolean, owned: false, out reason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Type checks against classes, functions and structs
    // ---------------------------------------------------------------------------------------------------

    /// <summary>Whether a value of static type <paramref name="source"/> always satisfies the contract.</summary>
    private bool StaticallySatisfies(IlValueType source, string contract)
    {
        if (string.Equals(source.DynamicTypeName, contract, StringComparison.Ordinal))
            return true;
        string target = contract.EndsWith('?') ? contract[..^1] : contract;
        // A value statically of a type satisfies that type made nullable: a map stored in a `Map<K, V>?` field.
        if (contract.EndsWith('?') && string.Equals(source.DynamicTypeName, target, StringComparison.Ordinal))
            return true;
        if (CObjectModel.TryResolveClass(module, source.DynamicTypeName) is not { IsStruct: false } sourceClass ||
            source.DynamicTypeName!.EndsWith('?') && !contract.EndsWith('?'))
            return false;
        return sourceClass.IsAssignableTo(target);
    }

    /// <summary>
    /// The null a Void call leaves, written into its slot when the next instruction reads it rather than
    /// discarding it — a `Void` check after `missing?.action()`. Otherwise the slot would still hold whatever
    /// it held before the call, an argument's value.
    /// </summary>
    private bool TryStoreVoidResult(int index, int resultDepth, out FletCFallbackReason? reason)
    {
        reason = null;
        ForgetSlot(resultDepth);
        ForgetObjectSlot(resultDepth);
        if (index + 1 >= typed.EndPoint || module.Instructions[index + 1].OpCode == OpCode.Pop ||
            !TryGetPushedType(index, out IlValueType pushed, out _) || !IsDynamicValue(pushed))
            return true;
        return TryStore(index, resultDepth, "froglet_null()", IlValueType.Null, owned: false, out reason);
    }

    /// <summary>
    /// A check against `Void`, which a Void call's result gets — `missing?.action()` — and which accepts only
    /// null: FLET2005 for anything else, as IsTypeAssignableTo has it. The slot keeps its value.
    /// </summary>
    private bool TryEmitVoidCheck(FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType source = Effective(state, depth - 1);
        if (source.IsNull || source.IsVoid)
            return true;
        if (!IsDynamicValue(source))
        {
            reason = ObjectsUnsupported($"a Void check of a '{source.DisplayName}'");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        _body.Append("    if (").Append(value).AppendLine(".kind != FROGLET_NULL) {");
        _body.AppendLine("        froglet_fail(status, \"FLET2005\", \"A value of another type reached a Void check.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return true;
    }

    private bool? TryEmitObjectTypeCheck(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expected = module.Constants[instruction.Operand].AsString();
        bool isFunction = FletTypeFacts.IsFunctionType(expected);
        FletClass? definition = isFunction ? null : CObjectModel.TryResolveClass(module, expected);
        if (!isFunction && definition is null)
            return null;
        _ = index;
        IlValueType source = Effective(state, depth - 1);

        if (definition is { IsStruct: true })
        {
            string bare = expected.EndsWith('?') ? expected[..^1] : expected;
            if (IsStructType(source) && CValueModel.TryGetCType(module, source) ==
                CValueModel.TryGetCType(module, IlValueType.FromDynamic(bare)))
            {
                if (TryGetPushedType(index, out IlValueType pushedStruct, out _) &&
                    CValueModel.TryGetCType(module, pushedStruct) != CValueModel.TryGetCType(module, source))
                {
                    if (!TryPeek(state, depth - 1, out string? structValue, out reason))
                        return false;
                    return TryStore(index, depth - 1, structValue!, source, owned: false, out reason);
                }
                return true;
            }
            // A dynamic value holds a struct as its boxed cell (CObjectModel.IsBoxedValue): checked as an object
            // of the struct's class, as below.
            if (!IsDynamicValue(source) || !CObjectModel.IsBoxedValue(module, bare))
            {
                reason = ObjectsUnsupported($"a runtime check against the struct '{expected}'");
                return false;
            }
        }

        if (StaticallySatisfies(source, expected))
            return true;
        if (!IsDynamicValue(source))
        {
            reason = ObjectsUnsupported($"a check of a '{source.DisplayName}' against '{expected}'");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (checkTable(expected) is not { } table)
        {
            reason = FletCFallbackReason.UnsupportedType(expected, "runtime type check");
            return false;
        }
        _body.Append("    if (!").Append(objects!.AcceptsExpression(expected, table, value!)).AppendLine(") {");
        _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
            .Append(expected.Replace("\"", "\\\"", StringComparison.Ordinal)).AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        if (TryGetPushedType(index, out IlValueType pushedChecked, out _) &&
            CValueModel.TryGetCType(module, pushedChecked) != CValueModel.TryGetCType(module, source))
        {
            return TryStore(index, depth - 1, value!, source, owned: false, out reason);
        }
        return true;
    }

    private bool? TryEmitObjectTypeIs(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expected = module.Constants[instruction.Operand].AsString();
        bool isFunction = FletTypeFacts.IsFunctionType(expected);
        FletClass? definition = isFunction ? null : CObjectModel.TryResolveClass(module, expected);
        if (!isFunction && definition is null)
            return null;
        IlValueType source = Effective(state, depth - 1);
        if (IsStructType(source))
        {
            bool same = definition is { IsStruct: true } &&
                CValueModel.TryGetCType(module, source) == CValueModel.TryGetCType(module, IlValueType.FromDynamic(expected));
            ForgetObjectSlot(depth - 1);
            return TryStore(index, depth - 1, same ? "true" : "false", IlValueType.Boolean, owned: false, out reason);
        }
        if (CValueModel.TryGetCType(module, source) == CValueModel.ErrorCType && definition is { IsStruct: false } &&
            CObjectModel.IsErrorClass(definition))
        {
            // An Error is an instance of this class only when one was thrown or passed as it.
            if (!TryPeek(state, depth - 1, out string? error, out reason) || checkTable(expected) is not { } errorTable)
            {
                reason ??= FletCFallbackReason.UnsupportedType(expected, "runtime type test");
                return false;
            }
            ForgetObjectSlot(depth - 1);
            return TryStore(index, depth - 1,
                objects!.AcceptsExpression(expected, errorTable, $"froglet_error_object_value({error})"),
                IlValueType.Boolean, owned: false, out reason);
        }
        if (!IsDynamicValue(source))
        {
            // A value held as a C scalar, an enum or a record by value, or an Error value is never a class
            // instance nor a function, whatever the static type says it could be.
            if (CValueModel.TryGetCType(module, source) is not null && definition is not { IsStruct: true })
            {
                ForgetObjectSlot(depth - 1);
                return TryStore(index, depth - 1, "false", IlValueType.Boolean, owned: false, out reason);
            }
            reason = ObjectsUnsupported($"a type test of a '{source.DisplayName}' against '{expected}'");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (checkTable(expected) is not { } table)
        {
            reason = FletCFallbackReason.UnsupportedType(expected, "runtime type test");
            return false;
        }
        return TryStore(index, depth - 1, objects!.AcceptsExpression(expected, table, value!), IlValueType.Boolean,
            owned: false, out reason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Calls
    // ---------------------------------------------------------------------------------------------------

    /// <summary>A callee's C signature as this unit emits it: the return type and each parameter's type.</summary>
    private bool TryGetCalleeSignature(int callee, out string? returnType, out string[]? parameterTypes)
    {
        returnType = null;
        parameterTypes = null;
        if (calleeParameters(callee) is not { } parameters || calleeReturn?.Invoke(callee) is not { } result)
            return false;
        bool byValue = callee != entryFunctionId;
        int receiver = objects?.StructReceiverOf(callee) ?? -1;
        parameterTypes = new string[parameters.Length];
        for (int index = 0; index < parameters.Length; index++)
        {
            if (index == 0 && receiver >= 0)
            {
                parameterTypes[index] = CObjectModel.StructValueName(receiver) + " *";
                continue;
            }
            int record = byValue ? CValueModel.TryGetByValueRecord(module, parameters[index]) : -1;
            string? cType = record >= 0 ? CValueModel.RecordValueName(record) : CValueModel.TryGetCType(module, parameters[index]);
            if (cType is null)
                return false;
            parameterTypes[index] = cType;
        }
        int returnRecord = byValue ? CValueModel.TryGetByValueRecord(module, result) : -1;
        returnType = result.IsVoid ? "void" : returnRecord >= 0 ? CValueModel.RecordValueName(returnRecord) : CValueModel.TryGetCType(module, result);
        if (module.Functions[callee].Captures.Count > 0)
            return false;
        return returnType is not null;
    }

    /// <summary>
    /// Whether a CallFlet needs this part: a struct method or init, whose `this` goes by pointer; a parameter
    /// with a class or function contract the argument may not satisfy, which the virtual machine checks on
    /// entry; or a function value's body, which takes its cells.
    /// </summary>
    private bool NeedsObjectCall(int callee)
    {
        if ((uint)callee >= (uint)module.Functions.Count)
            return false;
        if (objects!.StructReceiverOf(callee) >= 0 || module.Functions[callee].Captures.Count > 0)
            return true;
        return module.Functions[callee].Parameters.Any(parameter =>
            (parameter.RuntimeTypeName ?? parameter.TypeName) is { } contract &&
            (FletTypeFacts.IsFunctionType(contract) || CObjectModel.TryResolveClass(module, contract) is not null));
    }

    private bool TryEmitObjectAwareCall(int index, int callee, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (module.Functions[callee].Captures.Count > 0)
        {
            reason = ObjectsUnsupported("a direct call to a function that captures variables");
            return false;
        }
        if (calleeName(callee) is not { } name || calleeParameters(callee) is not { } parameters)
        {
            reason = new FletCFallbackReason(
                "FLETC1505",
                $"'{_function.Name}' calls a function the C backend could not emit, so it cannot be emitted " +
                "either; a call into the interpreter would need both to agree on every live value.");
            return false;
        }
        int first = depth - parameters.Length;
        name = SpecialisedCallee(callee, first, name);
        if (!TryRenderArguments(callee, state, first, 0, out string? arguments, out reason))
            return false;
        // The helper is shared by all measures in this module. Report the user's call, not the
        // generated helper or the first line of the closure. Argument evaluation is complete here.
        if (Zone is not null && module.Functions[callee].Name == FletTraceSynthesis.MeasureName)
        {
            Instruction call = module.Instructions[index];
            if ((uint)call.SourceIndex < (uint)module.Sources.Count)
            {
                Text.SourceText source = module.Sources[call.SourceIndex];
                int line = source.GetPosition(Math.Clamp(call.Span.Start, 0, source.Length)).Line;
                _body.Append("    froglet_trace_measure_site(").Append(CStringLiteral(source.FilePath))
                    .Append(", ").Append(line).AppendLine(");");
            }
        }
        return TryEmitCallResult(index, state, first, callee, $"{name}({arguments}status)", out reason);
    }

    /// <summary>
    /// The arguments of a call to <paramref name="callee"/>, from depth <paramref name="first"/>, each in the
    /// callee's C type and each followed by a comma. A struct `this` is passed by pointer; an argument whose
    /// contract it may not satisfy is checked first, with the virtual machine's FLET2005.
    /// </summary>
    /// <param name="callee">Index of the called function.</param>
    /// <param name="state">Value types at this call.</param>
    /// <param name="first">Stack offset of argument zero.</param>
    /// <param name="skip">Leading arguments already handled.</param>
    /// <param name="arguments">Rendered argument expressions on success.</param>
    /// <param name="reason">Fallback reason on failure.</param>
    /// <param name="dispatch">For a call through a method table: every function the slot may hold, and the variable
    /// holding the one the receiver runs; an argument is checked against that function's own contract.</param>
    private bool TryRenderArguments(int callee, FlowState state, int first, int skip, out string? arguments,
        out FletCFallbackReason? reason, (IReadOnlyCollection<int> Targets, string Method)? dispatch = null)
    {
        arguments = null;
        reason = null;
        IlValueType[] parameters = calleeParameters(callee)!;
        bool byValue = callee != entryFunctionId;
        int receiver = objects!.StructReceiverOf(callee);
        StringBuilder rendered = new();
        for (int argument = skip; argument < parameters.Length; argument++)
        {
            int slot = first + argument;
            if (argument == 0 && receiver >= 0)
            {
                if (!TryRenderStructReceiver(state, slot, out string? pointer, out reason))
                    return false;
                rendered.Append(pointer).Append(", ");
                continue;
            }
            int record = byValue ? CValueModel.TryGetByValueRecord(module, parameters[argument]) : -1;
            if (record >= 0)
            {
                if (!TryEmitByValue(state, slot, record, out string? recordValue, out reason))
                    return false;
                rendered.Append(recordValue).Append(", ");
                continue;
            }

            IlValueType argumentType = Effective(state, slot);
            if (!TryPeek(state, slot, out string? value, out reason))
                return false;
            if (dispatch is { } table && table.Targets.Count > 1)
            {
                // The contract of the function the receiver runs: one guarded check per function of the slot.
                foreach (int target in table.Targets.Order())
                {
                    string? guard = calleeName(target) is { } targetName
                        ? $"{table.Method} == (FrogletMethod){targetName}"
                        : null;
                    if (guard is null || !TryEmitParameterCheck(module.Functions[target].Parameters[argument],
                            argumentType, value!, guard, out reason))
                    {
                        reason ??= ObjectsUnsupported("a method whose function the C backend could not name");
                        return false;
                    }
                }
            }
            else if (!TryEmitParameterCheck(module.Functions[callee].Parameters[argument], argumentType, value!, null,
                         out reason))
                return false;
            if (!TryConvert(value!, argumentType, parameters[argument], out string? converted, out reason))
                return false;
            if (ConversionCanFail(argumentType, parameters[argument]))
                converted = HoistFallibleArgument(converted!, parameters[argument], $"{first}_{argument}");
            rendered.Append(converted).Append(", ");
        }
        arguments = rendered.ToString();
        return true;
    }

    /// <summary>
    /// The check of an argument against a parameter's contract, with the virtual machine's FLET2005, when the
    /// argument's type does not already satisfy it; under <paramref name="guard"/> when it is given.
    /// </summary>
    private bool TryEmitParameterCheck(FletParameterInfo info, IlValueType argumentType, string value, string? guard,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (info.IsReference || (info.RuntimeTypeName ?? info.TypeName) is not { } contract ||
            !IsDynamicValue(argumentType) || StaticallySatisfies(argumentType, contract) ||
            contract == FletTypeFacts.Any + "?")
            return true;
        if (checkTable(contract) is not { } table)
        {
            reason = FletCFallbackReason.UnsupportedType(contract, $"parameter '{info.Name}'");
            return false;
        }
        _body.Append("    if (");
        if (guard is not null)
            _body.Append(guard).Append(" && ");
        _body.Append('!').Append(objects!.AcceptsExpression(contract, table, value)).AppendLine(") {");
        _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Parameter '").Append(info.Name)
            .Append("' expects '").Append(contract.Replace("\"", "\\\"", StringComparison.Ordinal)).AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return true;
    }

    private int _structTempReceivers;

    /// <summary>The pointer a struct method's `this` receives: the struct's own storage.</summary>
    private bool TryRenderStructReceiver(FlowState state, int slot, out string? pointer, out FletCFallbackReason? reason)
    {
        reason = null;
        pointer = null;
        if (_structLoans.TryGetValue(slot, out string? storage))
        {
            pointer = storage == "(*v0)" ? "v0" : $"&{storage}";
            return true;
        }
        if (!_freshStructs.Contains(slot))
        {
            if (!TryPeek(state, slot, out string? expr, out reason))
                return false;
            if (CValueModel.TryGetCType(module, Effective(state, slot)) is not { } structType)
            {
                reason = ObjectsUnsupported("a struct method called on a struct that is not a variable");
                return false;
            }
            string copy = $"s_recv_{_structTempReceivers++}";
            Declare(copy, structType, owned: false);
            _body.Append("    ").Append(copy).Append(" = ").Append(expr).AppendLine(";");
            pointer = $"&{copy}";
            return true;
        }
        if (!TryPeek(state, slot, out string? value, out reason))
            return false;
        pointer = $"&{value}";
        return true;
    }

    /// <summary>
    /// The result of a call, landing at <paramref name="resultDepth"/>, as the shared call emission lands it: a
    /// record by value becomes a virtual, a counted result is owned, Void leaves nothing.
    /// </summary>
    private bool TryEmitCallResult(int index, FlowState state, int resultDepth, int callee, string call,
        out FletCFallbackReason? reason)
    {
        reason = null;
        _ = state;
        IlValueType? returned = calleeReturn?.Invoke(callee);
        int returnRecord = callee != entryFunctionId && returned is { } record
            ? CValueModel.TryGetByValueRecord(module, record)
            : -1;
        ForgetObjectSlotsFrom(resultDepth);
        if (returnRecord >= 0)
        {
            string received = $"c{index}";
            Declare(received, CValueModel.RecordValueName(returnRecord), owned: false);
            _body.Append("    ").Append(received).Append(" = ").Append(call).AppendLine(";");
            EmitStatusCheck();
            SetVirtualSlot(resultDepth, new VirtualRecord(
                returnRecord, ByValueFields(returnRecord, received), DeclaredFieldTypes(returnRecord)));
            _usedRecords.Add(returnRecord);
            return true;
        }

        bool returnsValue = typed.States[index + 1 - _function.EntryPoint] is { } next && next.Stack.Count > resultDepth;
        bool voidResult = returnsValue && returned is { IsVoid: true };
        if (voidResult)
            returnsValue = false;
        if (!returnsValue)
        {
            _body.Append("    (void)").Append(call).AppendLine(";");
            EmitStatusCheck();
            return !voidResult || TryStoreVoidResult(index, resultDepth, out reason);
        }

        // A Bool or a number nobody reads — `this.attach(e, c);` as a statement — is not stored at all: the
        // Pop that follows emits nothing, so a store would leave its slot set and never read, which -Werror
        // rejects (and which is a dead store anyway). A counted result still goes through its slot, whose
        // epilogue release is the read that drops it.
        if (IsDroppedResult(index) && returned is { IsBoolean: true } or { IsNumeric: true } &&
            !IsStructType(returned))
        {
            _body.Append("    (void)").Append(call).AppendLine(";");
            EmitStatusCheck();
            return true;
        }

        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (returned is { } resultType && CValueModel.TryGetCType(module, resultType) == "FrogletValue")
        {
            string scratch = Scratch(resultDepth);
            _body.Append("    froglet_move(&").Append(scratch).Append(", ").Append(call).AppendLine(");");
            EmitStatusCheck();
            return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
        }

        if (!TryStore(index, resultDepth, call, returned ?? pushed, owned: false, out reason))
            return false;
        EmitStatusCheck();
        if (IsStructType(returned))
            _freshStructs.Add(resultDepth);
        return true;
    }

    /// <summary>
    /// A method call. A struct's method is called directly with a pointer to the struct. A class method is
    /// called directly when every class the receiver can be implements it with the same function, and through
    /// the class's method table otherwise — one load and an indirect call, as a C++ virtual call is.
    /// </summary>
    private bool TryEmitObjectMethodCall(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string methodName = module.Constants[instruction.Operand].AsString();
        int argumentCount = instruction.Operand2;
        int receiverDepth = depth - argumentCount - 1;
        IlValueType receiverType = Effective(state, receiverDepth);
        FletClass? staticClass = CObjectModel.TryResolveClass(module, receiverType.DynamicTypeName);

        if (staticClass is { IsStruct: true })
        {
            if (!TryGetClass(staticClass.Id, out _, out reason))
                return false;
            if (staticClass.FindMethod(methodName) is not { FunctionId: >= 0, IsAbstract: false } structMethodInfo ||
                structMethodInfo.ParameterCount != argumentCount)
            {
                reason = ObjectsUnsupported($"the method '{staticClass.Name}.{methodName}'");
                return false;
            }
            if (calleeName(structMethodInfo.FunctionId) is not { } structMethod)
            {
                reason = new FletCFallbackReason("FLETC1505",
                    $"'{_function.Name}' calls '{staticClass.Name}.{methodName}', which the C backend could not emit.");
                return false;
            }
            if (!TryRenderArguments(structMethodInfo.FunctionId, state, receiverDepth, 0, out string? structArguments, out reason))
                return false;
            return TryEmitCallResult(index, state, receiverDepth, structMethodInfo.FunctionId,
                $"{structMethod}({structArguments}status)", out reason);
        }

        if (!IsDynamicValue(receiverType))
        {
            reason = ObjectsUnsupported($"a method call on a '{receiverType.DisplayName}'");
            return false;
        }

        IReadOnlyList<FletClass> candidates = staticClass is not null
            ? objects!.ConcreteClassesOf(staticClass)
            : module.Classes.Where(definition => !definition.IsInterface && !definition.IsAbstract && !definition.IsStruct).ToList();
        HashSet<int> targets = [];
        bool anyMissing = false;
        foreach (FletClass candidate in candidates)
        {
            if (candidate.FindMethod(methodName) is { FunctionId: >= 0, IsAbstract: false } candidateMethod &&
                candidateMethod.ParameterCount == argumentCount)
                targets.Add(candidateMethod.FunctionId);
            else
                anyMissing = true;
        }
        if (targets.Count == 0)
        {
            if (!TryPeek(state, receiverDepth, out string? missingReceiver, out reason))
                return false;
            string rec = ObjectReceiver(missingReceiver!);
            _body.Append("    if (").Append(rec).AppendLine(".kind == FROGLET_NULL) {");
            _body.Append("        froglet_fail(status, \"FLET3004\", \"Type 'Null' has no method '")
                .Append(methodName).AppendLine("'.\");");
            _body.AppendLine("    } else {");
            _body.Append("        froglet_fail(status, FROGLET_NO_METHOD, \"Class has no method '")
                .Append(methodName).AppendLine("'.\");");
            _body.AppendLine("    }");
            _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
            if (TryGetPushedType(index, out IlValueType pushed, out _) && !pushed.IsVoid &&
                TryGetCType(pushed, "empty interface call result", out string? pushedCType, out _))
            {
                string zero = pushedCType switch
                {
                    "FrogletValue" => "froglet_null()",
                    "bool" => "false",
                    "double" or "float" => "0.0",
                    "int64_t" or "int32_t" or "int16_t" or "int8_t" or
                        "uint64_t" or "uint32_t" or "uint16_t" or "uint8_t" => "0",
                    _ when pushedCType!.EndsWith('*') => "NULL",
                    _ => $"({pushedCType}){{0}}"
                };
                return TryStore(index, receiverDepth, zero, pushed, owned: false, out reason);
            }
            return true;
        }
        foreach (FletClass candidate in candidates)
        {
            if (!TryGetClass(candidate.Id, out _, out reason))
                return false;
        }

        // The virtual machine finds the method by name on the receiver's own class, whatever the static type
        // said: a receiver of any class with a method of this name runs that method. The classes the receiver
        // can be must agree on the C signature the call is made with. Every other class whose method of this
        // name has that signature and this arity shares the table slot (CObjectModel.Selector); a class whose
        // method takes another C signature has no entry there, so a receiver of it fails as a class without the
        // method (only a receiver outside its static type could reach it). A class whose method of this name
        // takes another number of arguments is no target either: the virtual machine enters it and fails with
        // FLET9009, which a test for that class says before the dispatch (EmitOtherArityChecks).
        List<FletClass> otherArity = module.Classes.Where(definition =>
            !definition.IsInterface && !definition.IsAbstract && !definition.IsStruct &&
            definition.FindMethod(methodName) is { FunctionId: >= 0, IsAbstract: false } other &&
            other.ParameterCount != argumentCount).ToList();
        foreach (FletClass definition in otherArity)
        {
            if (!TryGetClass(definition.Id, out _, out reason))
                return false;
        }
        int representative = targets.Min();
        if (!TryGetCalleeSignature(representative, out string? returnType, out string[]? parameterTypes))
        {
            reason = ObjectsUnsupported($"the method '{methodName}'");
            return false;
        }
        bool SameSignature(int function) =>
            TryGetCalleeSignature(function, out string? otherReturn, out string[]? otherParameters) &&
            otherReturn == returnType && otherParameters!.SequenceEqual(parameterTypes!);
        bool allSameSignature = true;
        foreach (int target in targets)
        {
            if (!SameSignature(target))
            {
                allSameSignature = false;
                break;
            }
        }
        if (!allSameSignature)
        {
            return TryEmitMultiSignatureObjectCall(index, state, receiverDepth, methodName, argumentCount,
                candidates, targets, otherArity, out reason);
        }
        List<FletClass> allWithName = [];
        foreach (FletClass definition in module.Classes)
        {
            if (definition.IsInterface || definition.IsAbstract || definition.IsStruct ||
                definition.FindMethod(methodName) is not { FunctionId: >= 0, IsAbstract: false } named ||
                named.ParameterCount != argumentCount || !SameSignature(named.FunctionId))
                continue;
            allWithName.Add(definition);
            targets.Add(named.FunctionId);
            if (!TryGetClass(definition.Id, out _, out reason))
                return false;
        }
        bool everyClassHasIt = module.Classes.Where(definition =>
            !definition.IsInterface && !definition.IsAbstract && !definition.IsStruct).All(allWithName.Contains);
        foreach (int target in targets)
        {
            if (calleeName(target) is null)
            {
                reason = new FletCFallbackReason("FLETC1505",
                    $"'{_function.Name}' calls a method '{methodName}' the C backend could not emit.");
                return false;
            }
        }

        if (!TryPeek(state, receiverDepth, out string? receiver, out reason))
            return false;
        receiver = ObjectReceiver(receiver!);
        // Before the arguments' checks: the virtual machine counts the arguments on entering the method, before
        // any parameter contract.
        EmitOtherArityChecks(receiver, methodName, argumentCount, otherArity);

        if (targets.Count == 1 && !anyMissing && staticClass is not null &&
            allWithName.All(definition => candidates.Contains(definition)))
        {
            if (!TryRenderArguments(representative, state, receiverDepth, 1, out string? directArguments, out reason))
                return false;
            // Every class the receiver can be runs the same function: a direct call, after the check the
            // virtual machine's dispatch amounts to — which `this` has already passed (IsThisOf).
            if (!IsThisOf(receiverDepth, staticClass.Id))
            {
                string test = candidates.Count == 1
                    ? $"froglet_is_object_of({receiver}, &{CObjectModel.ClassDefinitionName(candidates[0].Id)})"
                    : $"froglet_is_instance({receiver}, &{objects!.UseClassSet(staticClass)})";
                _body.Append("    if (!").Append(test).AppendLine(") {");
                _body.Append("        froglet_fail(status, FROGLET_NO_METHOD, \"Class has no method '")
                    .Append(methodName).AppendLine("'.\");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
            }
            return TryEmitCallResult(index, state, receiverDepth, representative,
                $"{calleeName(representative)}({receiver}, {directArguments}status)", out reason);
        }

        int selector = objects!.Selector(methodName, argumentCount,
            $"{returnType}({string.Join(", ", parameterTypes!)})", targets);
        string method = $"m{index}";
        Declare(method, "FrogletMethod", owned: false);
        // Every class has the method: only the receiver's kind can fail, so the table entry needs no test. The
        // method is found before its arguments are checked, as the virtual machine enters the receiver's own method
        // and checks that method's parameters: BigInt.plus and Decimal.plus share the slot, and an argument is
        // checked against the contract of the one the receiver runs, never of the first of them.
        _body.Append("    ").Append(method).Append(everyClassHasIt ? " = froglet_method_at(" : " = froglet_method_of(")
            .Append(receiver).Append(", ").Append(selector).AppendLine(", status);");
        EmitStatusCheck();
        if (!TryRenderArguments(representative, state, receiverDepth, 1, out string? rest, out reason,
                targets.Count > 1 ? (targets, method) : null))
            return false;
        string pointerType = $"{returnType} (*)({string.Join(", ", parameterTypes!)}, FrogletStatus *)";
        string call = $"(({pointerType}){method})({receiver}, {rest}status)";
        // Indirect call promotion: with a few functions in the slot, the table's entry is compared with each and
        // called directly, the indirect call left for a function no class of the module names. A direct call is
        // a conditional branch the predictor learns from history (Square, Rect, Square...) where the indirect one
        // mispredicts with the code's layout, and the compiler may inline it: the dispatch kernel went from
        // 0.9-1.8 ms to 0.25 ms on whatever link order. The arguments are rendered values, read in one branch only.
        if (targets.Count <= MaxPromotedTargets)
        {
            foreach (int target in targets.Order().Reverse())
            {
                string direct = calleeName(target)!;
                call = $"{method} == (FrogletMethod){direct} ? {direct}({receiver}, {rest}status) : {call}";
            }
            call = $"({call})";
        }
        return TryEmitCallResult(index, state, receiverDepth, representative, call, out reason);
    }

    /// <summary>The most functions a method slot may hold for its call to be promoted to direct calls.</summary>
    private const int MaxPromotedTargets = 4;

    /// <summary>
    /// Dynamic method dispatch when concrete candidate classes implement <paramref name="methodName"/> with different C
    /// signatures (e.g., <c>Void</c> vs <c>Result</c> return, or different parameter types on a receiver typed <c>Any</c>):
    /// dispatches on the receiver's runtime <c>klass</c> pointer, converting arguments and boxing each branch's result.
    /// </summary>
    private bool TryEmitMultiSignatureObjectCall(int index, FlowState state, int receiverDepth, string methodName,
        int argumentCount, IReadOnlyList<FletClass> candidates, HashSet<int> targets, IReadOnlyList<FletClass> otherArity,
        out FletCFallbackReason? reason)
    {
        reason = null;
        foreach (int target in targets)
        {
            if (calleeName(target) is null)
            {
                reason = new FletCFallbackReason("FLETC1505",
                    $"'{_function.Name}' calls a method '{methodName}' the C backend could not emit.");
                return false;
            }
        }
        bool returnsValue = typed.States[index + 1 - _function.EntryPoint] is { } next && next.Stack.Count > receiverDepth;
        IlValueType pushed = default;
        if (returnsValue)
        {
            if (!TryGetPushedType(index, out pushed, out reason))
                return false;
            if (!pushed.IsVoid && CValueModel.TryGetCType(module, pushed) != "FrogletValue")
            {
                reason = ObjectsUnsupported($"a dynamic call to '{methodName}' over methods of different C signatures");
                return false;
            }
            if (pushed.IsVoid)
                returnsValue = false;
        }
        if (!TryPeek(state, receiverDepth, out string? receiver, out reason))
            return false;
        receiver = ObjectReceiver(receiver!);
        EmitOtherArityChecks(receiver, methodName, argumentCount, otherArity);

        List<(int FunctionId, List<int> ClassIds)> groups = [];
        Dictionary<int, List<int>> byFunction = [];
        foreach (FletClass candidate in candidates)
        {
            if (candidate.FindMethod(methodName) is not { FunctionId: >= 0, IsAbstract: false } candidateMethod ||
                candidateMethod.ParameterCount != argumentCount)
                continue;
            if (!byFunction.TryGetValue(candidateMethod.FunctionId, out List<int>? list))
            {
                list = [];
                byFunction[candidateMethod.FunctionId] = list;
                groups.Add((candidateMethod.FunctionId, list));
            }
            list.Add(candidate.Id);
        }

        string? scratch = returnsValue ? Scratch(receiverDepth) : null;
        _body.Append("    if (").Append(receiver).AppendLine(".kind != FROGLET_OBJECT) {");
        _body.Append("        if (").Append(receiver).AppendLine(".kind == FROGLET_NULL)");
        _body.Append("            froglet_fail(status, \"FLET3004\", \"Type 'Null' has no method '")
            .Append(methodName).AppendLine("'.\");");
        _body.AppendLine("        else");
        _body.Append("            froglet_fail(status, FROGLET_NO_METHOD, \"Class has no method '")
            .Append(methodName).AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");

        for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            (int fnId, List<int> classIds) = groups[groupIndex];
            string cond = string.Join(" || ", classIds.Select(id =>
                $"froglet_as_object({receiver})->klass == &{CObjectModel.ClassDefinitionName(id)}"));
            _body.Append(groupIndex == 0 ? "    if (" : "    else if (").Append(cond).AppendLine(") {");
            int bodyMark = _body.Length;
            if (!TryGetCalleeSignature(fnId, out string? retCType, out _) ||
                !TryRenderArguments(fnId, state, receiverDepth, 1, out string? branchArgs, out _))
            {
                _body.Length = bodyMark;
                _body.AppendLine("        froglet_fail(status, \"FLET2005\", \"Argument does not match parameter type.\");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
                continue;
            }
            string call = $"{calleeName(fnId)}({receiver}, {branchArgs}status)";
            IlValueType? returned = calleeReturn?.Invoke(fnId);
            if (retCType == "void" || returned is null or { IsVoid: true })
            {
                _body.Append("        ").Append(call).AppendLine(";");
                EmitStatusCheck();
                if (scratch is not null)
                    _body.Append("        froglet_move(&").Append(scratch).AppendLine(", froglet_null());");
            }
            else if (retCType == "FrogletValue")
            {
                if (scratch is not null)
                {
                    _body.Append("        froglet_move(&").Append(scratch).Append(", ").Append(call).AppendLine(");");
                    EmitStatusCheck();
                }
                else
                {
                    _body.Append("        FrogletValue flet_mr = ").Append(call).AppendLine(";");
                    _body.AppendLine("        froglet_release(&flet_mr);");
                    EmitStatusCheck();
                }
            }
            else
            {
                int returnRecord = fnId != entryFunctionId ? CValueModel.TryGetByValueRecord(module, returned.Value) : -1;
                _body.Append("        ").Append(retCType).Append(" flet_mr = ").Append(call).AppendLine(";");
                EmitStatusCheck();
                if (scratch is not null)
                {
                    if (returnRecord >= 0)
                    {
                        _usedRecords.Add(returnRecord);
                        _body.Append("        froglet_move(&").Append(scratch)
                            .Append(", froglet_record_new_bare(&").Append(CValueModel.RecordDefinitionName(returnRecord))
                            .AppendLine(", status));");
                        EmitStatusCheck();
                        _body.Append("        memcpy((char *)froglet_as_record(").Append(scratch)
                            .AppendLine(") + sizeof(FrogletRecordHeader), &flet_mr, sizeof flet_mr);");
                    }
                    else if (TryConvert("flet_mr", returned.Value, IlValueType.Dynamic, out string? boxed, out _))
                    {
                        _body.Append("        froglet_move(&").Append(scratch).Append(", ").Append(boxed).AppendLine(");");
                    }
                    else
                    {
                        _body.Length = bodyMark;
                        reason = ObjectsUnsupported($"a dynamic call to '{methodName}' returning '{returned.Value.DisplayName}'");
                        return false;
                    }
                }
                else if (CValueModel.TryGetSumLayoutByCName(module, retCType!) is { } sumLayout)
                {
                    foreach (CValueModel.SumField field in sumLayout.Fields)
                    {
                        if (field.CType == "FrogletValue")
                            _body.Append("        froglet_release(&flet_mr.").Append(field.Name).AppendLine(");");
                    }
                }
            }
            _body.AppendLine("    }");
        }
        _body.AppendLine("    else {");
        _body.Append("        froglet_fail(status, FROGLET_NO_METHOD, \"Class has no method '")
            .Append(methodName).AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");

        ForgetObjectSlotsFrom(receiverDepth);
        return scratch is null || TryStoreOwnedFromScratch(index, receiverDepth, scratch, out reason);
    }

    /// <summary>
    /// A receiver of a class whose method <paramref name="methodName"/> takes another number of arguments fails as
    /// the virtual machine fails it: it finds the method by name, enters it, and reports FLET9009 for the arity, with
    /// the function's own parameter count (its <c>this</c> included) and what the call supplied.
    /// </summary>
    private void EmitOtherArityChecks(string receiver, string methodName, int argumentCount, IReadOnlyList<FletClass> otherArity)
    {
        foreach (FletClass definition in otherArity)
        {
            FletMethod method = definition.FindMethod(methodName)!;
            FletFunction function = module.Functions[method.FunctionId];
            string message = CValueModel.TryRenderCString(
                $"Function '{function.Name}' expected {function.ParameterCount} argument(s), but bytecode supplied {argumentCount + 1}.")
                ?? "\"A method was called with the wrong number of arguments.\"";
            _body.Append("    if (froglet_is_object_of(").Append(receiver).Append(", &")
                .Append(CObjectModel.ClassDefinitionName(definition.Id)).AppendLine(")) {");
            _body.Append("        froglet_fail(status, \"FLET9009\", ").Append(message).AppendLine(");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }
    }

    /// <summary>
    /// Whether the receiver at <paramref name="depth"/> is this method's <c>this</c> and is known to be an instance of
    /// class <paramref name="classId"/>, so the check a field access or a direct call would make is already made.
    /// </summary>
    /// <remarks>
    /// A method's body only ever runs on a receiver that passed its caller's dispatch: the virtual machine finds the
    /// function on the receiver's own class, so the receiver is an instance of the class that declares the method or
    /// of a subclass inheriting it, and every C call site checks exactly that first (TryEmitObjectMethodCall), as do
    /// the hooks the runtime calls on an instance of their class. So in a method that never writes its <c>this</c>,
    /// a value lent from that local is an instance of every class from the declaring one up its base chain. The
    /// profile of the ecs kernel had these checks at a tenth of its time.
    /// </remarks>
    private bool IsThisOf(int depth, int classId)
    {
        if (depth < 0 || !IsBorrowed(depth) || !_loanRoots.TryGetValue(depth, out int root) || root != 0 ||
            MethodOwner is not { } owner)
            return false;
        for (FletClass? current = owner; current is not null;
             current = current.BaseClassId is { } baseId ? module.Classes[baseId] : null)
        {
            if (current.Id == classId)
                return true;
        }
        return false;
    }

    /// <summary>The class whose method or constructor this function is, when its local 0 is a <c>this</c> it never writes.</summary>
    private FletClass? MethodOwner => _methodOwnerKnown ? _methodOwner : ComputeMethodOwner();

    private FletClass? _methodOwner;
    private bool _methodOwnerKnown;

    private FletClass? ComputeMethodOwner()
    {
        _methodOwnerKnown = true;
        if (_function.Parameters.Count == 0 || _function.Parameters[0].Name != "this" ||
            _function.CapturedLocals.Contains(0))
            return null;
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            if (module.Instructions[index] is { OpCode: OpCode.StoreLocal or OpCode.CreateLocalReference, Operand: 0 })
                return null;
        }
        foreach (FletClass definition in module.Classes)
        {
            if (definition.IsStruct || definition.IsInterface)
                continue;
            bool declares = definition.Constructor?.FunctionId == functionId;
            foreach (FletMethod method in definition.Methods)
                declares |= method.FunctionId == functionId;
            if (declares)
            {
                // A method a subclass inherits is listed on it too: the declaring class is the most basic one.
                if (_methodOwner is null || IsAncestor(definition, _methodOwner))
                    _methodOwner = definition;
            }
        }
        return _methodOwner;
    }

    private bool IsAncestor(FletClass candidate, FletClass of)
    {
        for (FletClass? current = of; current is not null;
             current = current.BaseClassId is { } baseId ? module.Classes[baseId] : null)
        {
            if (current.Id == candidate.Id)
                return true;
        }
        return false;
    }
}
