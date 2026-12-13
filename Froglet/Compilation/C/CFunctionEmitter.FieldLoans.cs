using Froglet.Bytecode;

namespace Froglet.Compilation.C;

/// <summary>
/// Locals lent their value by a field: <c>List&lt;Int&gt; positions = this.positions;</c> in a method that cannot
/// overwrite any counted field. The object is a parameter the caller keeps alive for the whole call, and nothing the
/// function runs can store into one of its counted fields, so the field keeps the value alive as long as the local
/// can be read: the local needs no count of its own. Counting it was an increment at the read and a decrement at the
/// epilogue on every call, which on the ecs kernel was about one pair per entity per frame.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    private HashSet<int>? _fieldLocals;

    /// <summary>Whether a local only ever holds a value lent by a field of a lent parameter.</summary>
    private bool IsFieldLocal(int local)
    {
        _fieldLocals ??= ComputeFieldLocals();
        return _fieldLocals.Contains(local);
    }

    /// <summary>
    /// Whether the field read at <paramref name="index"/> goes straight into a field local, and so is lent rather
    /// than counted.
    /// </summary>
    private bool IsFieldLocalRead(int index) =>
        FieldReadStore(index) is { } store && IsFieldLocal(module.Instructions[store].Operand);

    /// <summary>
    /// The StoreLocal a field read at <paramref name="index"/> goes straight into, through at most the check of the
    /// local's type, or null.
    /// </summary>
    private int? FieldReadStore(int index)
    {
        int at = index + 1;
        if (at < typed.EndPoint && !_labels.Contains(at) && module.Instructions[at].OpCode == OpCode.CheckType)
            at++;
        return at < typed.EndPoint && !_labels.Contains(at) && module.Instructions[at].OpCode == OpCode.StoreLocal
            ? at
            : null;
    }

    private HashSet<int> ComputeFieldLocals()
    {
        HashSet<int> locals = [];
        if (objects is null || StructReceiver >= 0 || !CHeapEffects.KeepsCountedFields(module, functionId))
            return locals;

        HashSet<int> refused = [];
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode == OpCode.CreateLocalReference)
            {
                refused.Add(instruction.Operand);
                continue;
            }
            if (instruction.OpCode != OpCode.StoreLocal)
                continue;
            int local = instruction.Operand;
            if (IsLentFieldStore(index))
                locals.Add(local);
            else
                refused.Add(local);
        }
        locals.ExceptWith(refused);
        return locals;
    }

    /// <summary>
    /// A store of <c>parameter.field</c> into a local, through at most a check of the local's type, in straight-line
    /// code: the parameter lent (never written in this function), the field counted and held as a value (not a
    /// struct copied out), the local neither a parameter nor captured.
    /// </summary>
    private bool IsLentFieldStore(int store)
    {
        int local = module.Instructions[store].Operand;
        int at = store - 1;
        if (at > _function.EntryPoint && module.Instructions[at].OpCode == OpCode.CheckType)
            at--;
        if (at - 1 < _function.EntryPoint || _labels.Contains(at) || FieldReadStore(at) != store ||
            local < typed.ParameterTypes.Length || IsCapturedSlot(local) ||
            module.Instructions[at] is not { OpCode: OpCode.GetObjectField } read ||
            module.Instructions[at - 1] is not { OpCode: OpCode.LoadLocal } receiver ||
            !IsLentParameter(receiver.Operand) ||
            (uint)read.Operand2 >= (uint)module.Classes.Count)
            return false;
        FletClass definition = module.Classes[read.Operand2];
        return !definition.IsStruct && (uint)read.Operand < (uint)definition.Fields.Count &&
            CObjectModel.TryGetClassFieldCType(module, definition.Fields[read.Operand]) == "FrogletValue";
    }
}
