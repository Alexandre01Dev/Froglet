namespace Froglet.Runtime;

public enum FletValueKind : byte
{
    Null,
    Bool,
    Integer,
    Float,
    String,
    NativeObject,
    Object,
    List,
    Map,
    Error,
    Reference,
    Length,
    LengthUnit,
    Function,
    Enum,
    Record,
    Future,
    Set,
    Deque,
    PriorityQueue,
    PersistentList,
    PersistentMap,
    SortedSet,
    SortedMap,
    SlotMap,
    /// <summary>
    /// A host object that several workers share by design: a <c>WorkerChannel</c> or a <c>Worker</c> handle. It is the
    /// only kind of value two runtimes may both hold, and it synchronises itself (FROGLET_SPEC.md §10.6).
    /// </summary>
    Shared
}
