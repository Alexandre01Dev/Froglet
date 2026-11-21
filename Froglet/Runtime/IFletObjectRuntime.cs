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

    /// <summary>An empty Set, Deque or PriorityQueue, for a field typed with one and declared without a value.</summary>
    FletValue CreateEmptyCollection(FletValueKind kind);

    FletValue CopyValue(FletValue value);

    bool AreObjectsEqual(FletObject left, FletObject right);

    int GetObjectHashCode(FletObject value);

    string GetObjectDisplayString(FletObject value, FletValueDisplayContext context, int depth);
}
