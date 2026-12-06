using Froglet.Bytecode;

namespace Froglet.Runtime;

internal interface IFletObjectRuntime
{
    /// <summary>An empty List in <paramref name="form"/>, for a field declared with a list type and no value.</summary>
    FletValue CreateDefaultList(FletListForm form);

    FletValue CreateDefaultMap();

    /// <summary>
    /// A List over an array the caller gives up: freshly allocated and reachable from nowhere else, since the
    /// List writes through it. Its identity comes from this runtime, like every List the program builds.
    /// </summary>
    FletValue AdoptList(FletValue[] ownedItems);

    /// <summary>A List of Ints in the Int form, over an array the caller gives up (see <see cref="AdoptList"/>).</summary>
    FletValue AdoptIntegerList(long[] ownedItems);

    /// <summary>A List of bytes in the UInt8 form, over an array the caller gives up (see <see cref="AdoptList"/>).</summary>
    FletValue AdoptByteList(byte[] ownedBytes);

    /// <summary>
    /// The compiled module this runtime executes: its record and enum definitions are the nominal identities a
    /// native must use to build a record or an enum value the program will accept as its own.
    /// </summary>
    BytecodeModule Module { get; }

    /// <summary>An empty Set, Deque or PriorityQueue, for a field typed with one and declared without a value.</summary>
    FletValue CreateEmptyCollection(FletValueKind kind);

    FletValue CopyValue(FletValue value);

    /// <summary>
    /// Calls a function value of this runtime from inside a native member — <c>List.sort</c>'s comparator — and
    /// returns its result. A value of another runtime is FLET2028 and a wrong arity FLET2029, as a call in the program
    /// is. When the function fails, this throws an exception that the runtime's own native-call boundary turns back
    /// into that failure — the thrown value itself, catchable by the program — so a native lets it pass untouched.
    /// </summary>
    FletValue CallFunction(FletValue function, ReadOnlySpan<FletValue> arguments);

    bool AreObjectsEqual(FletObject left, FletObject right);

    int GetObjectHashCode(FletObject value);

    string GetObjectDisplayString(FletObject value, FletValueDisplayContext context, int depth);
}
