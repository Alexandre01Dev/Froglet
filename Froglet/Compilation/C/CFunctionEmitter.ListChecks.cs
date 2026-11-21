namespace Froglet.Compilation.C;

/// <summary>
/// List bounds checks that have already passed, reused instead of made again.
/// </summary>
/// <remarks>
/// <para>
/// A swap — <c>values[i] = values[j]; values[j] = swap;</c> — checks <c>j</c> three times and <c>i</c> twice,
/// with nothing in between that could change either index or the list's length. A check that passed passes
/// again on the same index of the same list as long as neither has changed, so the position it computed is
/// used again. On the sort kernel that is three checks of five in the swap: 1.68 ms became 1.50 ms, against
/// 1.14 ms for the hand-written C, which makes none.
/// </para>
/// <para>
/// Only for a steady list in a calm loop (<see cref="CLoopFacts"/>), whose length the loop cannot change,
/// indexed by a local, and only within straight-line code: a label, a call, or a store to either local forgets
/// what was checked. An index captured by an index reference is the local as it was when it was captured, so a
/// store to the local forgets that capture too.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    private readonly Dictionary<(int List, int Index), string> _checkedSlots = [];

    /// <summary>The local an index reference's captured index was read from, by the capture's variable.</summary>
    private readonly Dictionary<string, int> _indexVariableRoots = new(StringComparer.Ordinal);

    /// <summary>The local a borrowed slot was lent by, or null.</summary>
    private int? LoanRootAt(int depth) =>
        IsBorrowed(depth) && _loanRoots.TryGetValue(depth, out int root) ? root : null;

    private void RememberIndexRoot(string indexVariable, int? root)
    {
        if (root is { } local)
            _indexVariableRoots[indexVariable] = local;
        else
            _indexVariableRoots.Remove(indexVariable);
    }

    private int? IndexRootOf(string indexVariable) =>
        _indexVariableRoots.TryGetValue(indexVariable, out int root) ? root : null;

    private string? TryReuseCheckedSlot(int index, int? listRoot, int? indexRoot) =>
        listRoot is { } list && indexRoot is { } position && _loops.CountHolder(index, list) is not null &&
        _checkedSlots.TryGetValue((list, position), out string? slot)
            ? slot
            : null;

    private void RememberCheckedSlot(int index, int? listRoot, int? indexRoot, string slot)
    {
        if (listRoot is { } list && indexRoot is { } position && _loops.CountHolder(index, list) is not null)
            _checkedSlots[(list, position)] = slot;
    }

    /// <summary>Forgets what an instruction about to be emitted could invalidate.</summary>
    private void ForgetCheckedSlots(int index, Bytecode.Instruction instruction, Il.FlowState state)
    {
        if (_checkedSlots.Count == 0 && _indexVariableRoots.Count == 0)
            return;
        if (_labels.Contains(index))
        {
            _checkedSlots.Clear();
            _indexVariableRoots.Clear();
            return;
        }
        switch (instruction.OpCode)
        {
            // A call may do anything to a list it can reach.
            case Bytecode.OpCode.CallFlet or Bytecode.OpCode.CallNative or Bytecode.OpCode.CallNativeMethod or
                Bytecode.OpCode.CallExtern or Bytecode.OpCode.CallValue or Bytecode.OpCode.CallObjectMethod:
                _checkedSlots.Clear();
                return;
            // A store through an index reference writes an element, which changes no index and no length; a
            // store through any other reference may write a local, so everything is forgotten.
            case Bytecode.OpCode.StoreReference or Bytecode.OpCode.StoreReferenceDiscard:
                if (!_virtualReferences.ContainsKey(state.Stack.Count - 2))
                {
                    _checkedSlots.Clear();
                    _indexVariableRoots.Clear();
                }
                return;
            case Bytecode.OpCode.StoreLocal:
            {
                int local = instruction.Operand;
                foreach ((int List, int Index) key in _checkedSlots.Keys.Where(key => key.List == local || key.Index == local).ToList())
                    _checkedSlots.Remove(key);
                foreach (string variable in _indexVariableRoots.Where(entry => entry.Value == local)
                             .Select(entry => entry.Key).ToList())
                    _indexVariableRoots.Remove(variable);
                return;
            }
        }
    }
}
