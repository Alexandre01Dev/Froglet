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
    SlotMap
}
