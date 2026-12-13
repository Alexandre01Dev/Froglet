using Froglet.Bytecode;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// Strings that never reach the heap. An operation that builds a string gets a buffer in the function's own
/// frame when the compiler can prove the string does not outlive it: everything that reads the string until
/// it is dead only reads it, and the operation cannot run again while it is alive.
/// </summary>
/// <remarks>
/// <para>
/// "Only reads it" is a short list, and each item on it was checked against the runtime: a String member
/// receiver or argument, an equality, either side of a concatenation, a key looked up in a map,
/// <c>print</c>, and the key of <c>map[key] = value</c>. None of them keeps the string — a member builds a new
/// one, a lookup compares and forgets, a map copies a key off the stack when it adds it (froglet_map_keep_key),
/// so a key built per lookup costs an allocation per new key only — and the ones that could hand the same string
/// back (a substring of all of it, a trim with nothing to trim) copy a string that is on the stack rather than
/// share it. Storing it anywhere else, passing it to a function, returning it, putting it in a map as a value or
/// copying it on the stack all count as escaping, and the string is then built on the heap as before.
/// </para>
/// <para>
/// "Cannot run again while it is alive" holds because the string's one holder is the local the operation's
/// result goes into, which is given the next string right after the operation runs again: every read of the old
/// one comes before. A buffer holds the units of one string of up to
/// FROGLET_TEXT_BUFFER_BYTES bytes; a longer one goes to the heap at runtime, which changes nothing else, since
/// a string on the stack is released like any other and its release does nothing.
/// </para>
/// <para>
/// On the text kernel every string it makes — the trimmed sentence, the word, its uppercase, the replaced
/// sentence — is read and dropped inside the loop body, so none of the four touches the heap: the shape of the
/// hand-written C, which writes the two rewritten strings into stack arrays.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>
    /// The buffer argument for the string the instruction at <paramref name="producer"/> leaves at
    /// <paramref name="depth"/>: a buffer in this frame when the string cannot escape, NULL otherwise.
    /// </summary>
    private string TextTarget(int producer, int depth)
    {
        if (!StaysInFrame(producer, depth))
            return "NULL";
        string name = $"x{producer}_buffer";
        // Declared under a name ending in _value so it is zero-initialised as a struct.
        Declare(name, "froglet_text_buffer_value", owned: false);
        return "&" + name;
    }

    /// <summary>Whether the value the instruction at <paramref name="producer"/> leaves at <paramref name="depth"/> stays in the frame.</summary>
    private bool StaysInFrame(int producer, int depth)
    {
        int cursor = producer;
        for (int hop = 0; hop < 16; hop++)
        {
            if (ConsumerOf(cursor, depth) is not { } consumer)
                return false;
            Instruction instruction = module.Instructions[consumer];
            if (PassesTextOn(instruction))
            {
                cursor = consumer;
                continue;
            }
            if (instruction.OpCode == OpCode.StoreLocal)
                return LocalStaysInFrame(producer, consumer, instruction.Operand);
            return ReadsTextOnly(consumer, depth);
        }
        return false;
    }

    /// <summary>
    /// Whether a local given a string at <paramref name="store"/> — just after the operation at
    /// <paramref name="producer"/> built it — only has it read, on every path, until the local is given
    /// another value.
    /// </summary>
    /// <remarks>
    /// Every path, not only straight-line code: a branch or a loop's back edge is fine, because the buffer is
    /// rewritten only when the operation runs again, and the local is given the new string right after it, so
    /// any read of the old one is either before that or a read the walk below would have found. The one read it
    /// must refuse is one whose value is still on the stack when the operation runs again within the same
    /// expression.
    /// </remarks>
    private bool LocalStaysInFrame(int producer, int store, int local)
    {
        HashSet<int> visited = [];
        Stack<int> pending = new();
        pending.Push(store + 1);
        while (pending.Count > 0)
        {
            int scan = pending.Pop();
            if (scan < _function.EntryPoint || scan >= typed.EndPoint || !visited.Add(scan))
                continue;
            if (StateAt(scan) is not { } state)
                continue;
            Instruction instruction = module.Instructions[scan];
            if (instruction.OpCode == OpCode.StoreLocal && instruction.Operand == local)
                continue;
            if (instruction.OpCode == OpCode.LoadLocal && instruction.Operand == local &&
                !LoadReadsTextOnly(producer, scan, state.Stack.Count))
                return false;
            switch (instruction.OpCode)
            {
                case OpCode.Jump:
                    pending.Push(instruction.Operand);
                    break;
                case OpCode.JumpIfFalse:
                    pending.Push(instruction.Operand);
                    pending.Push(scan + 1);
                    break;
                case OpCode.Return or OpCode.Halt:
                    break;
                // Anything that can leave by another way — an exception — is not followed: refused instead.
                case OpCode.EnterTry or OpCode.Throw or OpCode.LeaveTry or OpCode.LeaveCatch:
                    return false;
                default:
                    pending.Push(scan + 1);
                    break;
            }
        }
        return true;
    }

    /// <summary>A check of a String against String, and str of a String: the same value handed on at the same depth.</summary>
    private bool PassesTextOn(Instruction instruction) =>
        (instruction.OpCode == OpCode.CheckType && MemberName(instruction) == "String") ||
        (instruction.OpCode == OpCode.CallNative && instruction.Operand2 == 1 &&
         nativeFunctionName?.Invoke(instruction.Operand) == "std.str");

    /// <summary>
    /// Whether the string a load at <paramref name="load"/> pushes at <paramref name="depth"/> is only read, through
    /// any checks and <c>str</c> that hand it on — the interpolation <c>"${name}:"</c> is a str of name, then a
    /// concatenation — and the operation at <paramref name="producer"/> does not run again while it is on the stack.
    /// </summary>
    private bool LoadReadsTextOnly(int producer, int load, int depth)
    {
        int cursor = load;
        for (int hop = 0; hop < 16; hop++)
        {
            if (ConsumerOf(cursor, depth) is not { } consumer)
                return false;
            if (producer > load && producer <= consumer)
                return false;
            if (PassesTextOn(module.Instructions[consumer]))
            {
                cursor = consumer;
                continue;
            }
            if (IsTextMapKeyReference(consumer, depth))
            {
                // `map[key] = value` written through a reference: the key is held until the store that
                // consumes the reference, which must come before the operation runs again.
                return StateAt(consumer) is { } state && ConsumerOf(consumer, state.Stack.Count - 2) is { } store &&
                    module.Instructions[store].OpCode is OpCode.StoreReference or OpCode.StoreReferenceDiscard &&
                    !(producer > load && producer <= store);
            }
            return ReadsTextOnly(consumer, depth);
        }
        return false;
    }

    /// <summary>The key of a reference into a map of String keys, which the map copies when it adds it.</summary>
    private bool IsTextMapKeyReference(int consumer, int depth) =>
        module.Instructions[consumer].OpCode == OpCode.CreateIndexReference && StateAt(consumer) is { } state &&
        depth == state.Stack.Count - 1 &&
        CValueModel.TryGetMapLayout(module, state.Stack[state.Stack.Count - 2].DynamicTypeName) is
            { TextKeys: true, NoValues: false };

    /// <summary>
    /// The instruction that consumes the value at <paramref name="depth"/> after <paramref name="after"/>,
    /// in straight-line code, or null — for a label first, an instruction whose stack effect is not known, or
    /// a copy of the value.
    /// </summary>
    private int? ConsumerOf(int after, int depth)
    {
        for (int scan = after + 1; scan < typed.EndPoint; scan++)
        {
            if (_labels.Contains(scan) || StateAt(scan) is not { } state)
                return null;
            Instruction instruction = module.Instructions[scan];
            int count = state.Stack.Count;
            if (instruction.OpCode == OpCode.Duplicate && count - 1 == depth)
                return null;
            if (PopCount(instruction) is not { } pops)
                return null;
            if (count - pops > depth)
                continue;
            return scan;
        }
        return null;
    }

    /// <summary>Whether the consumer reads the string at <paramref name="depth"/> without keeping it.</summary>
    private bool ReadsTextOnly(int consumer, int depth)
    {
        if (StateAt(consumer) is not { } state)
            return false;
        Instruction instruction = module.Instructions[consumer];
        int count = state.Stack.Count;
        switch (instruction.OpCode)
        {
            case OpCode.Pop or OpCode.Equal or OpCode.NotEqual:
                return true;
            case OpCode.Add:
                return state.Stack[count - 2].IsString && state.Stack[count - 1].IsString;
            case OpCode.GetNativeProperty:
                return state.Stack[count - 1].IsString && MemberName(instruction) is "length" or "isEmpty";
            case OpCode.GetIndex:
                return depth == count - 1 &&
                    CValueModel.TryGetMapLayout(module, state.Stack[count - 2].DynamicTypeName) is not null;
            // The key of `map[key] = value`: a key the map adds is copied off the stack (froglet_map_keep_key).
            case OpCode.SetIndex:
                return depth == count - 2 &&
                    CValueModel.TryGetMapLayout(module, state.Stack[count - 3].DynamicTypeName) is { TextKeys: true, NoValues: false };
            case OpCode.CallNative:
                return nativeFunctionName?.Invoke(instruction.Operand) == "std.print";
            case OpCode.CallNativeMethod:
            {
                int receiver = count - instruction.Operand2 - 1;
                if (receiver < 0)
                    return false;
                IlValueType type = state.Stack[receiver];
                string name = MemberName(instruction);
                if (type.IsString)
                {
                    return depth == receiver
                        ? name is "contains" or "startsWith" or "endsWith" or "indexOf" or "substring" or "replace" or
                            "trim" or "toUpper" or "toLower"
                        : name is "contains" or "startsWith" or "endsWith" or "indexOf" or "replace";
                }
                return depth == receiver + 1 && name is "containsKey" or "get" &&
                    CValueModel.TryGetMapLayout(module, type.DynamicTypeName) is not null;
            }
            default:
                return false;
        }
    }
}
