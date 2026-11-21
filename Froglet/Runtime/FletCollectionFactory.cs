namespace Froglet.Runtime;

/// <summary>
/// The one implementation of <c>CreateCollection</c>, shared by the virtual machine and the typed IL tier so the two
/// cannot build a collection differently. The caller supplies the identity a mutable collection takes; persistent
/// collections are values and have none.
/// </summary>
internal static class FletCollectionFactory
{
    /// <summary>An empty collection of <paramref name="kind"/>; false when the kind is not a constructible collection.</summary>
    public static bool TryCreateEmpty(FletValueKind kind, long identity, out FletValue created)
    {
        created = kind switch
        {
            FletValueKind.Set => FletValue.FromSet(new FletSet(identity)),
            FletValueKind.Deque => FletValue.FromDeque(new FletDeque(identity)),
            FletValueKind.PriorityQueue => FletValue.FromPriorityQueue(new FletPriorityQueue(identity)),
            FletValueKind.SortedSet => FletValue.FromSortedSet(new FletSortedSet(identity)),
            FletValueKind.SortedMap => FletValue.FromSortedMap(new FletSortedMap(identity)),
            FletValueKind.SlotMap => FletValue.FromSlotMap(new FletSlotMap(identity)),
            // The empty persistent collections are shared: nothing can change them.
            FletValueKind.PersistentList => FletValue.FromPersistentList(FletPersistentList.Empty),
            FletValueKind.PersistentMap => FletValue.FromPersistentMap(FletPersistentMap.Empty),
            _ => FletValue.Null
        };
        return created.Kind != FletValueKind.Null;
    }

    /// <summary>Whether a collection kind takes the optional source argument of its construction.</summary>
    public static bool AcceptsSource(FletValueKind kind) =>
        kind is FletValueKind.PersistentList or FletValueKind.PersistentMap;

    /// <summary>
    /// A persistent collection holding what <paramref name="source"/> holds: a PersistentList from any List, Set,
    /// Deque or PersistentList, in iteration order; a PersistentMap from a Map or a PersistentMap. On failure,
    /// <paramref name="error"/> is the FLET code and message to raise.
    /// </summary>
    public static bool TryCreateFrom(
        FletValueKind kind,
        FletValue source,
        out FletValue created,
        out (string Code, string Message)? error)
    {
        error = null;
        if (kind == FletValueKind.PersistentList)
        {
            FletPersistentList? list = source.Kind switch
            {
                FletValueKind.List => FletPersistentList.Create(source.AsList()),
                FletValueKind.Set => FletPersistentList.Create(source.AsSet().Values.ToArray()),
                FletValueKind.Deque => FletPersistentList.Create(source.AsDeque().Values.ToArray()),
                FletValueKind.PersistentList => source.AsPersistentList(),
                _ => null
            };
            if (list is not null)
            {
                created = FletValue.FromPersistentList(list);
                return true;
            }
        }
        else if (kind == FletValueKind.PersistentMap)
        {
            FletPersistentMap? map = source.Kind switch
            {
                FletValueKind.Map => FletPersistentMap.Create(source.AsMap().Entries),
                FletValueKind.PersistentMap => source.AsPersistentMap(),
                _ => null
            };
            if (map is not null)
            {
                created = FletValue.FromPersistentMap(map);
                return true;
            }
        }

        created = FletValue.Null;
        error = ("FLET2503",
            $"A {kind} cannot be built from a value of type '{FletTypeFacts.GetTypeName(source)}'.");
        return false;
    }
}
