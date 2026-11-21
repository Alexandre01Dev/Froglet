using Froglet.Bytecode;

namespace Froglet.Runtime;

internal interface IFletObjectRuntime
{
    FletValue CreateDefaultList();

    FletValue CreateDefaultMap();

    /// <summary>
    /// A List over an array the caller gives up: freshly allocated and reachable from nowhere else, since the
    /// List writes through it. Its identity comes from this runtime, like every List the program builds.
    /// </summary>
    FletValue AdoptList(FletValue[] ownedItems);

    /// <summary>A List of Ints in the Int form, over an array the caller gives up (see <see cref="AdoptList"/>).</summary>
    FletValue AdoptIntegerList(long[] ownedItems);

    /// <summary>
    /// The compiled module this runtime executes: its record and enum definitions are the nominal identities a
    /// native must use to build a record or an enum value the program will accept as its own.
    /// </summary>
    BytecodeModule Module { get; }

    /// <summary>An empty Set, Deque or PriorityQueue, for a field typed with one and declared without a value.</summary>
    FletValue CreateEmptyCollection(FletValueKind kind);

    FletValue CopyValue(FletValue value);

    bool AreObjectsEqual(FletObject left, FletObject right);

    int GetObjectHashCode(FletObject value);

    string GetObjectDisplayString(FletObject value, FletValueDisplayContext context, int depth);
}
