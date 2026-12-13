using Froglet.Bytecode;

namespace Froglet.Compilation.C;

/// <summary>
/// The empty literal stored over a list local: <c>List&lt;Item&gt; items = [];</c> at the top of a loop. The store
/// would free the list the local held and the literal allocate a new one, which then grows again through the same
/// doublings. When the old list is one nothing else holds, of the same layout, the runtime empties it where it is
/// instead (<c>froglet_list_new_over</c>) and the items it grew are kept: in-place reuse of a uniquely owned value.
/// The check is made at run time, on the count, so it is right whatever the local held; this side only proves that
/// nothing reads the local between the literal and the store, and that no loan of it is outstanding.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    /// <summary>
    /// The C name of the local the empty list literal at <paramref name="literal"/> is stored into at
    /// <paramref name="store"/>, when its old value may be reused in place; otherwise null.
    /// </summary>
    private string? ListLocalReusedAt(int literal, int store)
    {
        if (store >= typed.EndPoint || _labels.Contains(store) ||
            module.Instructions[store] is not { OpCode: OpCode.StoreLocal } instruction)
            return null;
        for (int between = literal + 1; between < store; between++)
        {
            if (_labels.Contains(between) || module.Instructions[between].OpCode != OpCode.CheckType)
                return null;
        }

        int local = instruction.Operand;
        if (local < typed.ParameterTypes.Length || IsCapturedSlot(local) || IsUncountedLocal(local) ||
            objects?.IsFrameLocal(functionId, local) == true || _virtualLocals.ContainsKey(local) ||
            typed.LocalTypes[local] is not { } localType ||
            CValueModel.TryGetCType(module, localType) != "FrogletValue")
            return null;

        // A slot still lent the local's value would see the list emptied under it.
        if (_loanRoots.ContainsValue(local) || _virtualReferences.Values.Any(reference => reference.LoanRoot == local) ||
            _fieldReferences.Values.Any(field => field.LoanRoot == local))
            return null;
        // A reference to the local can read it from anywhere the reference went.
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            if (module.Instructions[index] is { OpCode: OpCode.CreateLocalReference } reference &&
                reference.Operand == local)
                return null;
        }

        return TryDeclareLocal(local, localType, out _) ? CTypeNames.LocalName(local) : null;
    }
}
