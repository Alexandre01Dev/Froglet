namespace Froglet.Bytecode;

public enum OpCode : byte
{
    LoadConstant,
    LoadGlobal,
    StoreGlobal,
    LoadLocal,
    StoreLocal,
    CreateLocalReference,
    CreateGlobalReference,
    CreateObjectFieldReference,
    CreateNativePropertyReference,
    CreateIndexReference,
    LoadReference,
    StoreReference,
    StoreReferenceDiscard,
    CheckType,
    TypeIs,
    CopyValue,
    Duplicate,
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Negate,
    Not,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    ToBoolean,
    Jump,
    JumpIfFalse,
    CallFlet,
    CallObjectMethod,
    CallNative,
    CreateObject,
    CreateError,
    GetObjectField,
    SetObjectField,
    InitializeObjectField,
    CreateList,
    CreateMap,
    GetIndex,
    SetIndex,
    SliceList,
    GetIterationVersion,
    GetIterationCount,
    GetIterationItem,
    CheckRangeStep,
    EnterTry,
    LeaveTry,
    LeaveCatch,
    Throw,
    GetNativeProperty,
    CallNativeMethod,
    Return,
    Pop,
    Halt,
    AppendChildren,
    MakeClosure,
    LoadUpvalue,
    StoreUpvalue,
    CreateUpvalueReference,
    CallValue,
    FreshLocalCell,
    FreshGlobalCell,
    MakeEnum,
    IsEnumVariant,
    GetEnumPayload,
    MakeRecord,
    CopyRecord,
    GetRecordField,
    UpdateRecordField,

    /// <summary>
    /// Calls <c>Externs[Operand]</c> through the C ABI with the <c>Operand2</c> values on top of the stack,
    /// and pushes its result (<c>null</c> for a <c>Void</c> one). It is only ever the body of the function an
    /// <c>extern</c> declaration compiles to, so its arguments have already met the parameter contracts.
    /// </summary>
    CallExtern,

    /// <summary>Pushes an empty Set, Deque or PriorityQueue; the operand is its <c>FletValueKind</c>.</summary>
    CreateCollection,

    /// <summary>Pushes a new pending Future whose continuations go to the runtime's scheduler.</summary>
    CreateFuture,

    /// <summary>
    /// Pops a <c>Result</c> and the Future under it and completes that Future with it. Completing one twice is a
    /// runtime error (FLET2031), never a silently ignored second answer.
    /// </summary>
    CompleteFuture,

    /// <summary>
    /// Pops a value and pushes a Future already completed with it: <c>Ok(value)</c> when the operand is 0, and
    /// <c>Err(value)</c>, the value being an Error, when it is 1.
    /// </summary>
    CompletedFuture,

    /// <summary>
    /// Pops a callback and the Future under it and registers the callback to receive the Future's
    /// <c>Result&lt;T, Error&gt;</c>. It is always posted to the scheduler, never run here, even when the Future has
    /// already completed.
    /// </summary>
    FutureThen,

    /// <summary>
    /// The guard of a checked cast, <c>value as T</c>: peeks the value and fails with FLET2012, naming the value's
    /// type and <c>T</c>, unless the value is a <c>T</c> as <see cref="TypeIs"/> tests it. The value stays on the
    /// stack unchanged; the compiler follows the guard with a <see cref="CheckType"/> against the same type, which
    /// narrows the value for the typed tiers and can no longer fail.
    /// </summary>
    CastType,

    /// <summary>
    /// The value half of <c>for (key, value in map)</c>: pops the expected version, the index and the map, as
    /// <see cref="GetIterationItem"/> does, and pushes the value of the entry whose key GetIterationItem gives at that
    /// index (FLET2504 when the map changed since the version was taken). Only a Map, SortedMap or PersistentMap
    /// has values; anything else fails with FLET2503.
    /// </summary>
    GetIterationValue
}
