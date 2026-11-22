namespace Froglet.Runtime.Workers;

/// <summary>
/// What crosses between two workers, and how (FROGLET_SPEC.md §10.6). Workers share no mutable memory, so a value
/// crosses a boundary — a <c>Worker.spawn</c> argument, a capture of the spawned function, a value sent on a
/// <c>WorkerChannel</c>, a worker's result — in one of three ways:
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Shared as it is</b>, when it is immutable all the way down: scalars, strings, errors, records, enums
/// and persistent collections of such values, and the shared objects themselves (a channel, a worker handle).
/// Nothing can write through such a value in either runtime, so "copied" and "shared" cannot be told apart, and on
/// .NET the copy is free.</item>
/// <item><b>Moved</b>, for a mutable collection or a class instance the sender gave up with <c>move</c>: the object
/// itself goes over, without copying, and the compiler has proved that the sender holds no other reference to it.
/// Its contents must be shareable, so the move hands over exactly one mutable object and nothing it could alias.</item>
/// <item><b>Handed back</b> when a worker has ended: the whole heap of the worker is unreachable then, so its result
/// may be any graph of mutable values, which the joining runtime adopts.</item>
/// </list>
/// A function, a Future, a reference, a native object or a struct never crosses.
/// </remarks>
internal static class FletWorkerTransfer
{
    /// <summary>
    /// Whether the value is immutable all the way down, so two runtimes may both hold it; when it is not,
    /// <c>reason</c> says what makes it mutable, written for an error message.
    /// </summary>
    public static bool IsShareable(FletValue value, out string? reason)
    {
        Stack<FletValue> pending = new();
        pending.Push(value);
        while (pending.Count > 0)
        {
            FletValue current = pending.Pop();
            switch (current.Kind)
            {
                case FletValueKind.Null or FletValueKind.Bool or FletValueKind.Integer or FletValueKind.Float or
                    FletValueKind.String or FletValueKind.Length or FletValueKind.LengthUnit or FletValueKind.Error:
                    continue;
                case FletValueKind.Shared when current.AsShared() is not FletWorkerStep:
                    continue;
                case FletValueKind.Record:
                {
                    FletRecordValue record = current.AsRecord();
                    for (int index = 0; index < record.Count; index++)
                        pending.Push(record.GetField(index));
                    continue;
                }
                case FletValueKind.Enum:
                    foreach (FletValue item in current.AsEnum().Payload)
                        pending.Push(item);
                    continue;
                case FletValueKind.PersistentList:
                    foreach (FletValue item in current.AsPersistentList())
                        pending.Push(item);
                    continue;
                case FletValueKind.PersistentMap:
                    foreach (KeyValuePair<FletValue, FletValue> entry in current.AsPersistentMap().Entries)
                    {
                        pending.Push(entry.Key);
                        pending.Push(entry.Value);
                    }
                    continue;
                default:
                    reason = Describe(current);
                    return false;
            }
        }

        reason = null;
        return true;
    }

    /// <summary>
    /// Checks a value given up with <c>move</c>: a mutable collection or a class instance whose contents are
    /// shareable, so that handing the object over hands nothing else.
    /// </summary>
    /// <remarks>
    /// <c>contentsKnownShareable</c>: the compiler proved the element or field types shareable (a
    /// <c>List&lt;Float&gt;</c>), so the contents need no scan; a value typed <c>Any</c> is scanned.
    /// </remarks>
    public static bool IsMovable(FletValue value, bool contentsKnownShareable, out string? reason)
    {
        reason = null;
        switch (value.Kind)
        {
            case FletValueKind.List:
            {
                FletList list = value.AsList();
                if (contentsKnownShareable || list.HoldsIntegers)
                    return true;
                for (int index = 0; index < list.Count; index++)
                {
                    if (!IsShareable(list.GetUnchecked(index), out string? inner))
                        return Refuse($"its element {index} is {inner}", out reason);
                }
                return true;
            }
            case FletValueKind.Map:
                return contentsKnownShareable || EntriesShareable(value.AsMap().Entries, out reason);
            case FletValueKind.SortedMap:
                return contentsKnownShareable || EntriesShareable(value.AsSortedMap().Entries, out reason);
            case FletValueKind.Set:
                return contentsKnownShareable || ValuesShareable(value.AsSet().Values, out reason);
            case FletValueKind.Deque:
                return contentsKnownShareable || ValuesShareable(value.AsDeque().Values, out reason);
            case FletValueKind.SortedSet:
                return contentsKnownShareable || ValuesShareable(value.AsSortedSet().Values, out reason);
            case FletValueKind.SlotMap:
                return contentsKnownShareable || ValuesShareable(value.AsSlotMap().Values, out reason);
            case FletValueKind.PriorityQueue:
                return contentsKnownShareable ||
                    ValuesShareable(value.AsPriorityQueue().InPopOrder().Select(entry => entry.Item), out reason);
            case FletValueKind.Object:
            {
                FletObject target = value.AsObject();
                if (target.ClassDefinition.IsStruct)
                    return Refuse("a struct, which is copied on every assignment and has nothing to move", out reason);
                if (target is not FletArrayObject)
                    return Refuse("an object built by typed IL, which cannot change runtimes yet", out reason);
                if (contentsKnownShareable)
                    return true;
                int slot = 0;
                foreach (FletValue field in target.FieldValues)
                {
                    if (!IsShareable(field, out string? inner))
                    {
                        return Refuse(
                            $"its field '{target.ClassDefinition.Fields[slot].Name}' holds {inner}", out reason);
                    }
                    slot++;
                }
                return true;
            }
            default:
                if (IsShareable(value, out _))
                    return true; // Moving an immutable value is copying it: harmless, and nothing to undo.
                return Refuse(Describe(value) + ", which cannot move", out reason);
        }
    }

    /// <summary>
    /// Whether a worker's result may be handed back: any value but a function, a Future, a reference or a native
    /// object, which belong to the runtime or the host that made them.
    /// </summary>
    public static bool CanHandBack(FletValue value, out string? reason)
    {
        HashSet<object> visited = new(ReferenceEqualityComparer.Instance);
        Stack<FletValue> pending = new();
        pending.Push(value);
        while (pending.Count > 0)
        {
            FletValue current = pending.Pop();
            switch (current.Kind)
            {
                case FletValueKind.Function or FletValueKind.Future or FletValueKind.Reference or
                    FletValueKind.NativeObject:
                    reason = Describe(current);
                    return false;
                case FletValueKind.Object when current.AsObject() is not FletArrayObject:
                    reason = "an object built by typed IL, which cannot change runtimes yet";
                    return false;
            }
            if (current.RawReference is { } reference && IsContainer(current.Kind) && !visited.Add(reference))
                continue;
            PushChildren(current, pending);
        }

        reason = null;
        return true;
    }

    /// <summary>
    /// Makes the class instances of a value that crossed into <paramref name="receiver"/> its own: their owner, which
    /// runs their equality, hashing and display hooks, and a fresh identity from the receiver, so two objects of one
    /// runtime never share a number. <paramref name="deep"/> walks the whole graph (a worker's result); a moved value
    /// has only its root to adopt, its contents being shareable.
    /// </summary>
    public static void Adopt(FletValue value, IFletWorkerRuntime receiver, bool deep)
    {
        if (!deep)
        {
            if (value.Kind == FletValueKind.Object && value.AsObject() is FletArrayObject root)
                root.Rehome(receiver.ObjectRuntime, receiver.NextObjectIdentity());
            return;
        }

        HashSet<object> visited = new(ReferenceEqualityComparer.Instance);
        Stack<FletValue> pending = new();
        pending.Push(value);
        while (pending.Count > 0)
        {
            FletValue current = pending.Pop();
            if (current.RawReference is { } reference && IsContainer(current.Kind) && !visited.Add(reference))
                continue;
            if (current.Kind == FletValueKind.Object && current.AsObject() is FletArrayObject target)
                target.Rehome(receiver.ObjectRuntime, receiver.NextObjectIdentity());
            PushChildren(current, pending);
        }
    }

    /// <summary>A value's kind as an error message names it.</summary>
    public static string Describe(FletValue value) => value.Kind switch
    {
        FletValueKind.List => "a mutable List",
        FletValueKind.Map => "a mutable Map",
        FletValueKind.Set => "a mutable Set",
        FletValueKind.Deque => "a mutable Deque",
        FletValueKind.PriorityQueue => "a mutable PriorityQueue",
        FletValueKind.SortedSet => "a mutable SortedSet",
        FletValueKind.SortedMap => "a mutable SortedMap",
        FletValueKind.SlotMap => "a mutable SlotMap",
        FletValueKind.Object when value.AsObject().ClassDefinition.IsStruct =>
            $"a struct '{value.AsObject().ClassDefinition.Name}'",
        FletValueKind.Object => $"an instance of the class '{value.AsObject().ClassDefinition.Name}'",
        FletValueKind.Function => "a function",
        FletValueKind.Future => "a Future",
        FletValueKind.Reference => "a reference",
        FletValueKind.NativeObject => $"the native object '{value.NativeTypeName}'",
        _ => $"a {FletTypeFacts.GetTypeName(value)}"
    };

    private static bool IsContainer(FletValueKind kind) => kind is FletValueKind.Object or FletValueKind.List or
        FletValueKind.Map or FletValueKind.Set or FletValueKind.Deque or FletValueKind.PriorityQueue or
        FletValueKind.SortedSet or FletValueKind.SortedMap or FletValueKind.SlotMap;

    private static void PushChildren(FletValue current, Stack<FletValue> pending)
    {
        switch (current.Kind)
        {
            case FletValueKind.Record:
            {
                FletRecordValue record = current.AsRecord();
                for (int index = 0; index < record.Count; index++)
                    pending.Push(record.GetField(index));
                return;
            }
            case FletValueKind.Enum:
                foreach (FletValue item in current.AsEnum().Payload)
                    pending.Push(item);
                return;
            case FletValueKind.List:
            {
                FletList list = current.AsList();
                if (list.HoldsIntegers)
                    return;
                for (int index = 0; index < list.Count; index++)
                {
                    FletValue item = list.GetUnchecked(index);
                    if (item.RawReference is not null && item.Kind != FletValueKind.String)
                        pending.Push(item);
                }
                return;
            }
            case FletValueKind.Map:
                PushEntries(current.AsMap().Entries, pending);
                return;
            case FletValueKind.SortedMap:
                PushEntries(current.AsSortedMap().Entries, pending);
                return;
            case FletValueKind.PersistentMap:
                PushEntries(current.AsPersistentMap().Entries, pending);
                return;
            case FletValueKind.Set:
                PushValues(current.AsSet().Values, pending);
                return;
            case FletValueKind.Deque:
                PushValues(current.AsDeque().Values, pending);
                return;
            case FletValueKind.SortedSet:
                PushValues(current.AsSortedSet().Values, pending);
                return;
            case FletValueKind.SlotMap:
                PushValues(current.AsSlotMap().Values, pending);
                return;
            case FletValueKind.PersistentList:
                PushValues(current.AsPersistentList(), pending);
                return;
            case FletValueKind.PriorityQueue:
                PushValues(current.AsPriorityQueue().InPopOrder().Select(entry => entry.Item), pending);
                return;
            case FletValueKind.Object:
                PushValues(current.AsObject().FieldValues, pending);
                return;
        }
    }

    private static void PushValues(IEnumerable<FletValue> values, Stack<FletValue> pending)
    {
        foreach (FletValue item in values)
            pending.Push(item);
    }

    private static void PushEntries(IEnumerable<KeyValuePair<FletValue, FletValue>> entries, Stack<FletValue> pending)
    {
        foreach (KeyValuePair<FletValue, FletValue> entry in entries)
        {
            pending.Push(entry.Key);
            pending.Push(entry.Value);
        }
    }

    private static bool ValuesShareable(IEnumerable<FletValue> values, out string? reason)
    {
        foreach (FletValue item in values)
        {
            if (!IsShareable(item, out string? inner))
                return Refuse($"it holds {inner}", out reason);
        }
        reason = null;
        return true;
    }

    private static bool EntriesShareable(IEnumerable<KeyValuePair<FletValue, FletValue>> entries, out string? reason)
    {
        foreach (KeyValuePair<FletValue, FletValue> entry in entries)
        {
            if (!IsShareable(entry.Key, out string? inner) || !IsShareable(entry.Value, out inner))
                return Refuse($"it holds {inner}", out reason);
        }
        reason = null;
        return true;
    }

    private static bool Refuse(string why, out string? reason)
    {
        reason = why;
        return false;
    }
}

/// <summary>What <see cref="FletWorkerTransfer.Adopt"/> needs from the runtime a value crosses into.</summary>
internal interface IFletWorkerRuntime
{
    /// <summary>The owner adopted objects report, which runs their hooks.</summary>
    IFletObjectRuntime ObjectRuntime { get; }

    /// <summary>A fresh object identity in this runtime.</summary>
    long NextObjectIdentity();
}
