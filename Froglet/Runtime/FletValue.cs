using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime.Workers;

namespace Froglet.Runtime;

/// <summary>
/// The uniform runtime value of Froglet. Its storage is deliberately narrow: every value is one 64-bit payload word,
/// one managed reference slot and two discriminator bytes, because values are copied on every push, argument pass and
/// return. <see cref="Kind"/> is the only thing that says how the two storage slots must be read.
/// </summary>
/// <remarks>
/// <para>
/// <c>_bits</c> carries whichever scalar the kind implies: the Int payload, the Bool flag, the native object handle,
/// the reference slot, the LengthUnit ordinal, or the IEEE-754 bit pattern of a Float or of a Length value. Float
/// storage goes through <see cref="BitConverter.DoubleToInt64Bits(double)"/> rather than an overlapping explicit
/// layout, so no field of this struct ever aliases another.
/// </para>
/// <para>
/// <c>_reference</c> is the single managed slot. The four reference-typed fields this struct used to carry were
/// mutually exclusive — <see cref="Kind"/> already told which one was live — so they are merged. They cannot be
/// overlapped instead: .NET allows <c>LayoutKind.Explicit</c> between value types but refuses to overlap a managed
/// reference with anything else.
/// </para>
/// </remarks>
public readonly partial struct FletValue : IEquatable<FletValue>
{
    private readonly long _bits;
    private readonly object? _reference;

    /// <summary>
    /// The secondary discriminator: a <see cref="FletReferenceKind"/> when <see cref="Kind"/> is
    /// <see cref="FletValueKind.Reference"/>, a <see cref="LengthUnit"/> when it is
    /// <see cref="FletValueKind.Length"/>, and unused otherwise.
    /// </summary>
    private readonly byte _auxiliary;

    private FletValue(
        FletValueKind kind,
        long bits = 0,
        object? reference = null,
        byte auxiliary = 0)
    {
        Kind = kind;
        _bits = bits;
        _reference = reference;
        _auxiliary = auxiliary;
    }

    /// <summary>Holds the three operands of a native property reference, which cannot share the single slot.</summary>
    private sealed class NativePropertyTarget(string typeName, long handle, NativeMemberDescriptor member)
    {
        public string TypeName { get; } = typeName;

        public long Handle { get; } = handle;

        public NativeMemberDescriptor Member { get; } = member;

        public bool HasSameTarget(NativePropertyTarget other) =>
            Handle == other.Handle &&
            string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
            ReferenceEquals(Member, other.Member);

        public int TargetHashCode() =>
            HashCode.Combine(StringComparer.Ordinal.GetHashCode(TypeName), RuntimeHelpers.GetHashCode(Member));
    }

    public static FletValue Null { get; } = new(FletValueKind.Null);

    public static FletValue True { get; } = new(FletValueKind.Bool, bits: 1);

    public static FletValue False { get; } = new(FletValueKind.Bool);

    public FletValueKind Kind { get; }

    private double FloatBits => BitConverter.Int64BitsToDouble(_bits);

    private string? ReferenceText => (string?)_reference;

    private NativePropertyTarget NativeProperty => (NativePropertyTarget)_reference!;

    public static FletValue FromInteger(long value) => new(FletValueKind.Integer, bits: value);

    public static FletValue FromBoolean(bool value) => value ? True : False;

    public static FletValue FromFloat(double value) =>
        new(FletValueKind.Float, bits: BitConverter.DoubleToInt64Bits(value));

    /// <summary>Creates a context-preserving Froglet Length value.</summary>
    public static FletValue FromLength(Length value)
    {
        if (!double.IsFinite(value.Value))
            throw new ArgumentOutOfRangeException(nameof(value), "A Length value must be finite.");
        if (!Enum.IsDefined(value.Unit))
            throw new ArgumentOutOfRangeException(nameof(value), "A Length value must use a supported unit.");
        return new FletValue(
            FletValueKind.Length,
            bits: BitConverter.DoubleToInt64Bits(value.Value),
            auxiliary: (byte)value.Unit);
    }

    /// <summary>Creates a LengthUnit enum value.</summary>
    public static FletValue FromLengthUnit(LengthUnit value)
    {
        if (!Enum.IsDefined(value))
            throw new ArgumentOutOfRangeException(nameof(value));
        return new FletValue(FletValueKind.LengthUnit, bits: (long)value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue FromString(string value) =>
        new(FletValueKind.String, reference: value ?? ThrowNullArgument<string>(nameof(value)));

    public static FletValue FromNativeObject(string typeName, long handle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        if (handle <= 0)
            throw new ArgumentOutOfRangeException(nameof(handle), "A native object handle must be positive.");

        return new FletValue(FletValueKind.NativeObject, bits: handle, reference: typeName);
    }

    internal static FletValue FromObject(FletObject value) =>
        new(FletValueKind.Object, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromList(FletList value) =>
        new(FletValueKind.List, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromMap(FletMap value) =>
        new(FletValueKind.Map, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromSet(FletSet value) =>
        new(FletValueKind.Set, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromDeque(FletDeque value) =>
        new(FletValueKind.Deque, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromPriorityQueue(FletPriorityQueue value) =>
        new(FletValueKind.PriorityQueue, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromPersistentList(FletPersistentList value) =>
        new(FletValueKind.PersistentList, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromPersistentMap(FletPersistentMap value) =>
        new(FletValueKind.PersistentMap, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromSortedSet(FletSortedSet value) =>
        new(FletValueKind.SortedSet, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromSortedMap(FletSortedMap value) =>
        new(FletValueKind.SortedMap, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromSlotMap(FletSlotMap value) =>
        new(FletValueKind.SlotMap, reference: value ?? throw new ArgumentNullException(nameof(value)));

    internal static FletValue FromError(FletRuntimeError value) =>
        new(FletValueKind.Error, reference: value ?? throw new ArgumentNullException(nameof(value)));

    // Payloads and record fields are snapshotted from already-created values. Do not add a direct
    // back-reference or mutable structural child: cyclic structural roots compare by identity.
    internal static FletValue FromEnum(string enumName, string variantName, IReadOnlyList<FletValue> payload) =>
        new(FletValueKind.Enum, reference: new FletArrayEnumValue(enumName, variantName, payload.ToArray()));

    /// <summary>
    /// Builds an enum value over a payload array the caller gives up, saving the copy. Both backends build
    /// the payload off their stack and drop it, so the copy was never needed. The array must be freshly
    /// allocated and reachable from nowhere else.
    /// </summary>
    internal static FletValue FromEnumOwning(string enumName, string variantName, FletValue[] ownedPayload) =>
        new(FletValueKind.Enum, reference: new FletArrayEnumValue(
            enumName,
            variantName,
            // A variant carrying nothing — and most carry nothing — keeps the shared empty array rather than
            // the one the backend was obliged to build for the call.
            ownedPayload.Length == 0 ? [] : ownedPayload));

    /// <summary>Wraps an enum value that already exists, where <see cref="FromEnum"/> would rebuild it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FletValue FromEnumValue(FletEnumValue value) =>
        new(FletValueKind.Enum, reference: value ?? ThrowNullArgument<FletEnumValue>(nameof(value)));

    internal static FletValue FromRecord(FletRecordDefinition definition, IReadOnlyList<FletValue> fields) =>
        new(FletValueKind.Record, reference: FletRecordValue.Create(definition, fields));

    /// <summary>
    /// Wraps a record value that already exists. Free, where <see cref="FromRecord(FletRecordDefinition,
    /// IReadOnlyList{FletValue})"/> would build a second one over a copy of the same fields.
    /// </summary>
    internal static FletValue FromRecordValue(FletRecordValue value) =>
        new(FletValueKind.Record, reference: value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>
    /// Builds a record over an array the caller gives up, saving the defensive copy. The array must be
    /// freshly allocated and unreachable from anywhere else.
    /// </summary>
    internal static FletValue FromRecordOwning(FletRecordDefinition definition, FletValue[] ownedFields) =>
        new(FletValueKind.Record, reference: FletRecordValue.Adopt(definition, ownedFields));

    internal FletRecordValue AsRecord() => Kind == FletValueKind.Record
        ? (FletRecordValue)_reference!
        : throw new InvalidOperationException($"Expected Record, found {Kind}.");

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal FletEnumValue AsEnum() => Kind == FletValueKind.Enum
        ? (FletEnumValue)_reference!
        : ThrowExpected<FletEnumValue>("Enum", Kind);

    internal static FletValue FromClosure(FletClosure value) =>
        new(FletValueKind.Function, reference: value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>Wraps a future. A future is told apart by identity, never by the value it will carry.</summary>
    public static FletValue FromFuture(FletFuture value) =>
        new(FletValueKind.Future, reference: value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>The wrapped future.</summary>
    public FletFuture AsFuture() => Kind == FletValueKind.Future
        ? (FletFuture)_reference!
        : throw new InvalidOperationException($"Expected Future, found {Kind}.");

    /// <summary>Wraps a host object that workers share: a WorkerChannel or a Worker handle (§10.6).</summary>
    internal static FletValue FromShared(FletSharedObject value) =>
        new(FletValueKind.Shared, reference: value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>The wrapped shared object.</summary>
    internal FletSharedObject AsShared() => Kind == FletValueKind.Shared
        ? (FletSharedObject)_reference!
        : throw new InvalidOperationException($"Expected a shared object, found {Kind}.");

    internal FletClosure AsClosure() => Kind == FletValueKind.Function
        ? (FletClosure)_reference!
        : throw new InvalidOperationException($"Expected Function, found {Kind}.");

    internal static FletValue FromLocalReference(int stackIndex) =>
        new(FletValueKind.Reference, bits: stackIndex, auxiliary: (byte)FletReferenceKind.Local);

    internal static FletValue FromGlobalReference(int slot) =>
        new(FletValueKind.Reference, bits: slot, auxiliary: (byte)FletReferenceKind.Global);

    internal static FletValue FromObjectFieldReference(FletObject value, int fieldSlot) =>
        new(
            FletValueKind.Reference,
            bits: fieldSlot,
            reference: value,
            auxiliary: (byte)FletReferenceKind.ObjectField);

    internal static FletValue FromNativePropertyReference(
        FletValue receiver,
        NativeMemberDescriptor member)
    {
        if (receiver.Kind != FletValueKind.NativeObject)
            throw new ArgumentException("A native property reference requires a native object.", nameof(receiver));
        ArgumentNullException.ThrowIfNull(member);
        return new FletValue(
            FletValueKind.Reference,
            bits: receiver._bits,
            reference: new NativePropertyTarget(receiver.ReferenceText!, receiver._bits, member),
            auxiliary: (byte)FletReferenceKind.NativeProperty);
    }

    /// <summary>Creates a ref value backed by a mutable C# cell.</summary>
    public static FletValue FromReferenceCell(FletReferenceCell cell) =>
        new(
            FletValueKind.Reference,
            reference: cell ?? throw new ArgumentNullException(nameof(cell)),
            auxiliary: (byte)FletReferenceKind.External);

    internal static FletValue FromIndexReference(FletValue receiver, FletValue index) =>
        new(
            FletValueKind.Reference,
            reference: new FletIndexReference(receiver, index),
            auxiliary: (byte)FletReferenceKind.Index);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long AsInteger() => Kind == FletValueKind.Integer
        ? _bits
        : ThrowExpected<long>("Integer", Kind);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool AsBoolean() => Kind == FletValueKind.Bool
        ? _bits != 0
        : ThrowExpected<bool>("Bool", Kind);

    public double AsFloat() => Kind switch
    {
        FletValueKind.Integer => _bits,
        FletValueKind.Float => FloatBits,
        _ => throw new InvalidOperationException($"Expected a number, found {Kind}.")
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string AsString() => Kind == FletValueKind.String
        ? ReferenceText!
        : ThrowExpected<string>("String", Kind);

    // Kept out of line so that the accessors above stay small enough to inline into generated code.
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T ThrowExpected<T>(string expected, FletValueKind found) =>
        throw new InvalidOperationException($"Expected {expected}, found {found}.");

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T ThrowNullArgument<T>(string name) => throw new ArgumentNullException(name);

    /// <summary>Gets the inline Length struct carried by this value.</summary>
    public Length AsLength() => Kind == FletValueKind.Length
        ? new Length(FloatBits, (LengthUnit)_auxiliary)
        : throw new InvalidOperationException($"Expected Length, found {Kind}.");

    /// <summary>Gets the LengthUnit enum carried by this value.</summary>
    public LengthUnit AsLengthUnit() => Kind == FletValueKind.LengthUnit
        ? (LengthUnit)_bits
        : throw new InvalidOperationException($"Expected LengthUnit, found {Kind}.");

    public string NativeTypeName => Kind == FletValueKind.NativeObject
        ? ReferenceText!
        : throw new InvalidOperationException($"Expected NativeObject, found {Kind}.");

    public long AsNativeHandle() => Kind == FletValueKind.NativeObject
        ? _bits
        : throw new InvalidOperationException($"Expected NativeObject, found {Kind}.");

    /// <summary>Gets the mutable cell carried by an external native ref argument.</summary>
    public FletReferenceCell AsReferenceCell() =>
        Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.External
            ? (FletReferenceCell)_reference!
            : throw new InvalidOperationException("Expected an external ref value.");

    public string ObjectTypeName => Kind == FletValueKind.Object
        ? ((FletObject)_reference!).ClassDefinition.Name
        : throw new InvalidOperationException($"Expected Object, found {Kind}.");

    internal FletObject AsObject() => Kind == FletValueKind.Object
        ? (FletObject)_reference!
        : throw new InvalidOperationException($"Expected Object, found {Kind}.");

    internal FletList AsList() => Kind == FletValueKind.List
        ? (FletList)_reference!
        : throw new InvalidOperationException($"Expected List, found {Kind}.");

    internal FletMap AsMap() => Kind == FletValueKind.Map
        ? (FletMap)_reference!
        : throw new InvalidOperationException($"Expected Map, found {Kind}.");

    internal FletSet AsSet() => Kind == FletValueKind.Set
        ? (FletSet)_reference!
        : throw new InvalidOperationException($"Expected Set, found {Kind}.");

    internal FletDeque AsDeque() => Kind == FletValueKind.Deque
        ? (FletDeque)_reference!
        : throw new InvalidOperationException($"Expected Deque, found {Kind}.");

    internal FletPriorityQueue AsPriorityQueue() => Kind == FletValueKind.PriorityQueue
        ? (FletPriorityQueue)_reference!
        : throw new InvalidOperationException($"Expected PriorityQueue, found {Kind}.");

    internal FletPersistentList AsPersistentList() => Kind == FletValueKind.PersistentList
        ? (FletPersistentList)_reference!
        : throw new InvalidOperationException($"Expected PersistentList, found {Kind}.");

    internal FletPersistentMap AsPersistentMap() => Kind == FletValueKind.PersistentMap
        ? (FletPersistentMap)_reference!
        : throw new InvalidOperationException($"Expected PersistentMap, found {Kind}.");

    internal FletSortedSet AsSortedSet() => Kind == FletValueKind.SortedSet
        ? (FletSortedSet)_reference!
        : throw new InvalidOperationException($"Expected SortedSet, found {Kind}.");

    internal FletSortedMap AsSortedMap() => Kind == FletValueKind.SortedMap
        ? (FletSortedMap)_reference!
        : throw new InvalidOperationException($"Expected SortedMap, found {Kind}.");

    internal FletSlotMap AsSlotMap() => Kind == FletValueKind.SlotMap
        ? (FletSlotMap)_reference!
        : throw new InvalidOperationException($"Expected SlotMap, found {Kind}.");

    public FletRuntimeError AsError() => Kind == FletValueKind.Error
        ? (FletRuntimeError)_reference!
        : throw new InvalidOperationException($"Expected Error, found {Kind}.");

    internal FletReferenceKind ReferenceKind => Kind == FletValueKind.Reference
        ? (FletReferenceKind)_auxiliary == FletReferenceKind.CompactIndex
            ? FletReferenceKind.Index
            : (FletReferenceKind)_auxiliary
        : throw new InvalidOperationException($"Expected Reference, found {Kind}.");

    internal int ReferenceSlot => Kind == FletValueKind.Reference
        ? checked((int)_bits)
        : throw new InvalidOperationException($"Expected Reference, found {Kind}.");

    internal FletObject ReferenceObject =>
        Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.ObjectField
            ? (FletObject)_reference!
            : throw new InvalidOperationException("Expected an object field reference.");

    internal NativeMemberDescriptor ReferenceMember =>
        Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.NativeProperty
            ? NativeProperty.Member
            : throw new InvalidOperationException("Expected a native property reference.");

    internal FletValue ReferenceNativeReceiver =>
        Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.NativeProperty
            ? FromNativeObject(NativeProperty.TypeName, NativeProperty.Handle)
            : throw new InvalidOperationException("Expected a native property reference.");

    internal FletReferenceCell ReferenceCell =>
        Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.External
            ? (FletReferenceCell)_reference!
            : throw new InvalidOperationException("Expected an external reference.");

    internal FletIndexReference ReferenceIndex =>
        Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.Index
            ? (FletIndexReference)_reference!
            : Kind == FletValueKind.Reference && (FletReferenceKind)_auxiliary == FletReferenceKind.CompactIndex
                ? new FletIndexReference(CompactIndexReceiver, FromInteger(_bits))
                : throw new InvalidOperationException("Expected an index reference.");

    internal bool HasSameReferenceTarget(FletValue other)
    {
        if (Kind != FletValueKind.Reference || other.Kind != FletValueKind.Reference ||
            _auxiliary != other._auxiliary)
        {
            return false;
        }
        return (FletReferenceKind)_auxiliary switch
        {
            FletReferenceKind.Local or FletReferenceKind.Global => _bits == other._bits,
            FletReferenceKind.ObjectField =>
                _bits == other._bits && ReferenceEquals(_reference, other._reference),
            FletReferenceKind.NativeProperty => NativeProperty.HasSameTarget(other.NativeProperty),
            FletReferenceKind.Index =>
                ReferenceIndex.Receiver.Equals(other.ReferenceIndex.Receiver) &&
                ReferenceIndex.Index.Equals(other.ReferenceIndex.Index),
            FletReferenceKind.External => ReferenceEquals(_reference, other._reference),
            _ => false
        };
    }

    [ThreadStatic]
    private static FletValueDisplayContext? _activeDisplayContext;

    /// <summary>How many threads have a display context: while none has, <see cref="NoDisplayUnderWay"/>.</summary>
    private static int _displaysUnderWay;

    public string ToDisplayString()
    {
        FletValueDisplayContext? existing = _activeDisplayContext;
        if (existing is not null)
            return ToDisplayString(existing, depth: 0);
        if (TryFormatTopLevelScalar(out string? scalar))
            return scalar;

        FletValueDisplayContext context = new();
        _activeDisplayContext = context;
        Interlocked.Increment(ref _displaysUnderWay);
        try
        {
            return ToDisplayString(context, depth: 0);
        }
        finally
        {
            _activeDisplayContext = null;
            Interlocked.Decrement(ref _displaysUnderWay);
        }
    }

    internal string ToDisplayString(FletValueDisplayContext context, int depth)
    {
        if (!context.TryVisit(depth))
            return context.Limit();

        return Kind switch
        {
            FletValueKind.Null => context.Append("null"),
            FletValueKind.Bool => context.Append(_bits != 0 ? "true" : "false"),
            FletValueKind.Integer => context.Append(_bits.ToString(CultureInfo.InvariantCulture)),
            FletValueKind.Float => context.Append(FletFloatText.Shortest(FloatBits)),
            FletValueKind.Length => context.Append(
                $"{FletFloatText.Shortest(FloatBits)}{AsLength().UnitText}"),
            FletValueKind.LengthUnit => context.Append(LengthUnitText((LengthUnit)_bits)),
            FletValueKind.String => context.Append(ReferenceText!),
            FletValueKind.NativeObject => context.Append($"<{ReferenceText} #{_bits}>"),
            FletValueKind.Object => FormatObject(AsObject(), context, depth),
            FletValueKind.List => FormatList(AsList(), context, depth),
            FletValueKind.Map => FormatMap(AsMap(), context, depth),
            FletValueKind.Set => FormatSequence(AsSet(), "Set{", AsSet().Values, "}", context, depth),
            FletValueKind.Deque => FormatSequence(AsDeque(), "Deque[", AsDeque().Values, "]", context, depth),
            FletValueKind.PriorityQueue => FormatPriorityQueue(AsPriorityQueue(), context, depth),
            FletValueKind.PersistentList =>
                FormatSequence(AsPersistentList(), "PersistentList[", AsPersistentList(), "]", context, depth),
            FletValueKind.PersistentMap =>
                FormatEntries(AsPersistentMap(), "PersistentMap{", AsPersistentMap().Entries, context, depth),
            FletValueKind.SortedSet => FormatSequence(AsSortedSet(), "SortedSet{", AsSortedSet().Values, "}", context, depth),
            FletValueKind.SlotMap => FormatSequence(AsSlotMap(), "SlotMap[", AsSlotMap().Values, "]", context, depth),
            FletValueKind.SortedMap =>
                FormatEntries(AsSortedMap(), "SortedMap{", AsSortedMap().Entries, context, depth),
            FletValueKind.Error => FormatError(AsError(), context),
            FletValueKind.Reference => context.Append("<ref>"),
            FletValueKind.Function => context.Append("<function>"),
            FletValueKind.Future => context.Append("<future>"),
            FletValueKind.Shared => context.Append(AsShared().DisplayText),
            FletValueKind.Enum => FormatEnum(AsEnum(), context, depth),
            FletValueKind.Record => FormatRecord(AsRecord(), context, depth),
            _ => throw new InvalidOperationException($"Unknown Froglet value kind: {Kind}.")
        };
    }

    public bool Equals(FletValue other)
    {
        if (IsStructuralComposite(Kind) && ReferenceEquals(_reference, other._reference) && Kind == other.Kind)
            return true;
        if (!IsStructuralComposite(Kind) && !IsStructuralComposite(other.Kind))
        {
            if (Kind == other.Kind)
                return EqualsNonStructural(other);
            return IsNumber(Kind) && IsNumber(other.Kind) && AsFloat().Equals(other.AsFloat()); // NOSONAR: value equality of the language: exact, Int and Float compared as Float
        }
        if (Kind != other.Kind)
            return false;
        // Two enum values of different variants, or two without payload (a token kind against SyntaxKind.Dot):
        // decided here, as the walk below would decide them, without the two cycle searches and the walk's own
        // collections — five allocations for every `==` between enum values.
        if (Kind == FletValueKind.Enum)
        {
            FletEnumValue left = AsEnum();
            FletEnumValue right = other.AsEnum();
            if (!string.Equals(left.EnumName, right.EnumName, StringComparison.Ordinal) ||
                !string.Equals(left.VariantName, right.VariantName, StringComparison.Ordinal) ||
                left.Payload.Count != right.Payload.Count)
            {
                return false;
            }
            if (left.Payload.Count == 0)
                return true;
        }
        if (HasStructuralCycle(this) || HasStructuralCycle(other))
            return false;

        Stack<(FletValue Left, FletValue Right)> pending = new();
        HashSet<(object Left, object Right)> compared = new(StructuralPairComparer.Instance);
        pending.Push((this, other));
        while (pending.TryPop(out (FletValue Left, FletValue Right) pair))
        {
            FletValue left = pair.Left;
            FletValue right = pair.Right;
            if (left.Kind != right.Kind)
            {
                if (!IsNumber(left.Kind) || !IsNumber(right.Kind) || !left.AsFloat().Equals(right.AsFloat())) // NOSONAR: value equality of the language: exact, Int and Float compared as Float
                    return false;
                continue;
            }

            if (left.Kind == FletValueKind.Record)
            {
                FletRecordValue leftRecord = left.AsRecord();
                FletRecordValue rightRecord = right.AsRecord();
                if (!ReferenceEquals(leftRecord.Definition, rightRecord.Definition) ||
                    leftRecord.Count != rightRecord.Count)
                {
                    return false;
                }
                if (!compared.Add((left._reference!, right._reference!)))
                    continue;
                for (int index = 0; index < leftRecord.Count; index++)
                    pending.Push((leftRecord.GetField(index), rightRecord.GetField(index)));
                continue;
            }

            if (left.Kind == FletValueKind.Enum)
            {
                FletEnumValue leftEnum = left.AsEnum();
                FletEnumValue rightEnum = right.AsEnum();
                if (!string.Equals(leftEnum.EnumName, rightEnum.EnumName, StringComparison.Ordinal) ||
                    !string.Equals(leftEnum.VariantName, rightEnum.VariantName, StringComparison.Ordinal) ||
                    leftEnum.Payload.Count != rightEnum.Payload.Count)
                {
                    return false;
                }
                if (!compared.Add((left._reference!, right._reference!)))
                    continue;
                for (int index = 0; index < leftEnum.Payload.Count; index++)
                    pending.Push((leftEnum.Payload[index], rightEnum.Payload[index]));
                continue;
            }

            if (left.Kind == FletValueKind.PersistentList)
            {
                FletPersistentList leftList = left.AsPersistentList();
                FletPersistentList rightList = right.AsPersistentList();
                if (leftList.Count != rightList.Count)
                    return false;
                if (!compared.Add((left._reference!, right._reference!)))
                    continue;
                for (int index = 0; index < leftList.Count; index++)
                    pending.Push((leftList[index], rightList[index]));
                continue;
            }

            if (left.Kind == FletValueKind.PersistentMap)
            {
                // Not positional: equal maps iterate alike except where whole hashes collide, so each key of the
                // left one is looked up in the right one and the values are compared pairwise.
                FletPersistentMap leftMap = left.AsPersistentMap();
                FletPersistentMap rightMap = right.AsPersistentMap();
                if (leftMap.Count != rightMap.Count)
                    return false;
                if (!compared.Add((left._reference!, right._reference!)))
                    continue;
                foreach (KeyValuePair<FletValue, FletValue> entry in leftMap.Entries)
                {
                    if (!rightMap.TryGetValue(entry.Key, out FletValue rightValue))
                        return false;
                    pending.Push((entry.Value, rightValue));
                }
                continue;
            }

            if (!left.EqualsNonStructural(right))
                return false;
        }

        return true;
    }

    private bool EqualsNonStructural(FletValue other) => Kind switch
    {
        FletValueKind.Null => true,
        FletValueKind.Bool or FletValueKind.Integer => _bits == other._bits,
        FletValueKind.Float => FloatBits.Equals(other.FloatBits), // NOSONAR: value equality of the language is exact (and hashes alike)
        FletValueKind.Length => _auxiliary == other._auxiliary && FloatBits.Equals(other.FloatBits), // NOSONAR: value equality of the language is exact
        FletValueKind.LengthUnit => _bits == other._bits,
        FletValueKind.String => string.Equals(ReferenceText, other.ReferenceText, StringComparison.Ordinal),
        FletValueKind.NativeObject =>
            _bits == other._bits && string.Equals(ReferenceText, other.ReferenceText, StringComparison.Ordinal),
        FletValueKind.Object => AsObject().Owner.AreObjectsEqual(AsObject(), other.AsObject()),
        FletValueKind.List or FletValueKind.Map or FletValueKind.Function or FletValueKind.Future or
            FletValueKind.Set or FletValueKind.Deque or FletValueKind.PriorityQueue or FletValueKind.SortedSet or
            FletValueKind.SortedMap or FletValueKind.SlotMap or FletValueKind.Shared =>
            ReferenceEquals(_reference, other._reference),
        FletValueKind.Error => Equals(_reference, other._reference),
        FletValueKind.Reference => _auxiliary == other._auxiliary && _bits == other._bits &&
            ((FletReferenceKind)_auxiliary == FletReferenceKind.NativeProperty
                ? NativeProperty.HasSameTarget(other.NativeProperty)
                : ReferenceEquals(_reference, other._reference)),
        _ => false
    };

    public override bool Equals(object? obj) => obj is FletValue other && Equals(other);

    public override int GetHashCode()
    {
        if (!IsStructuralComposite(Kind))
            return GetNonStructuralHashCode();

        Stack<(FletValue Value, bool Expanded)> pending = new();
        Dictionary<object, int> hashes = new(ReferenceEqualityComparer.Instance);
        HashSet<object> visiting = new(ReferenceEqualityComparer.Instance);
        pending.Push((this, false));
        while (pending.TryPop(out (FletValue Value, bool Expanded) item))
        {
            FletValue value = item.Value;
            if (!IsStructuralComposite(value.Kind))
                continue;

            object identity = value._reference!;
            if (hashes.ContainsKey(identity))
                continue;
            if (!item.Expanded)
            {
                if (!visiting.Add(identity))
                    return StructuralCycleHash;
                pending.Push((value, true));
                IReadOnlyList<FletValue> children = GetStructuralChildren(value);
                for (int index = children.Count - 1; index >= 0; index--)
                {
                    FletValue child = children[index];
                    if (IsStructuralComposite(child.Kind) && !hashes.ContainsKey(child._reference!))
                        pending.Push((child, false));
                }
                continue;
            }

            int hash = FletHashing.Seed(value.Kind);
            switch (value.Kind)
            {
                case FletValueKind.Record:
                    hash = FletHashing.Combine(hash, FletHashing.String(value.AsRecord().RecordName));
                    break;
                case FletValueKind.Enum:
                    hash = FletHashing.Combine(hash, FletHashing.String(value.AsEnum().EnumName));
                    hash = FletHashing.Combine(hash, FletHashing.String(value.AsEnum().VariantName));
                    break;
            }

            IReadOnlyList<FletValue> hashedChildren = GetStructuralChildren(value);
            if (value.Kind == FletValueKind.PersistentMap)
            {
                // Order-independent, like the map's equality: a sum of key-value pair hashes.
                int sum = 0;
                for (int index = 0; index < hashedChildren.Count; index += 2)
                {
                    sum = unchecked(sum + FletHashing.Combine(
                        ChildHash(hashedChildren[index], hashes),
                        ChildHash(hashedChildren[index + 1], hashes)));
                }
                hash = FletHashing.Combine(hash, sum);
            }
            else
            {
                foreach (FletValue child in hashedChildren)
                    hash = FletHashing.Combine(hash, ChildHash(child, hashes));
            }
            hashes[identity] = hash;
            visiting.Remove(identity);
        }

        return hashes[_reference!];
    }

    private static int ChildHash(FletValue child, Dictionary<object, int> hashes) =>
        IsStructuralComposite(child.Kind) ? hashes[child._reference!] : child.GetNonStructuralHashCode();

    private int GetNonStructuralHashCode()
    {
        if (IsNumber(Kind))
            return AsFloat().GetHashCode();

        return Kind switch
        {
            FletValueKind.Null => 0,
            FletValueKind.Bool => FletHashing.Combine(FletHashing.Seed(Kind), (int)_bits),
            FletValueKind.Integer => AsFloat().GetHashCode(),
            FletValueKind.String => FletHashing.String(ReferenceText!),
            FletValueKind.Length => AsLength().GetHashCode(),
            FletValueKind.LengthUnit => FletHashing.Combine(FletHashing.Seed(Kind), (int)_bits),
            FletValueKind.NativeObject => FletHashing.Combine(
                FletHashing.Combine(FletHashing.Seed(Kind), StableIdentityHash(_bits)),
                FletHashing.String(ReferenceText!)),
            FletValueKind.Object => AsObject().Owner.GetObjectHashCode(AsObject()),
            FletValueKind.List => StableIdentityHash(AsList().Identity),
            FletValueKind.Map => StableIdentityHash(AsMap().Identity),
            FletValueKind.Set => StableIdentityHash(AsSet().Identity),
            FletValueKind.Deque => StableIdentityHash(AsDeque().Identity),
            FletValueKind.PriorityQueue => StableIdentityHash(AsPriorityQueue().Identity),
            FletValueKind.SortedSet => StableIdentityHash(AsSortedSet().Identity),
            FletValueKind.SortedMap => StableIdentityHash(AsSortedMap().Identity),
            FletValueKind.SlotMap => StableIdentityHash(AsSlotMap().Identity),
            FletValueKind.Error or FletValueKind.Function => _reference!.GetHashCode(),
            FletValueKind.Future => StableIdentityHash(AsFuture().Identity),
            FletValueKind.Shared => StableIdentityHash(AsShared().Identity),
            FletValueKind.Reference => HashCode.Combine(
                Kind,
                _auxiliary,
                _bits,
                (FletReferenceKind)_auxiliary == FletReferenceKind.NativeProperty
                    ? NativeProperty.TargetHashCode()
                    : _reference?.GetHashCode() ?? 0),
            _ => 0
        };
    }

    private static bool IsStructuralComposite(FletValueKind kind) =>
        kind is FletValueKind.Enum or FletValueKind.Record or FletValueKind.PersistentList or
            FletValueKind.PersistentMap;

    // The whole record/enum acyclicity guarantee lives in this one method: structural traversal follows record
    // fields, enum payloads and the elements of the persistent collections, and nothing else. All four are immutable
    // values built from values that already existed, so following them cannot loop. List, Map, Set, Deque,
    // PriorityQueue, class objects and closures are compared and hashed by reference identity, so traversal never
    // enters a mutable container and can never come back out through one.
    // That non-traversal is the load-bearing cause, not field immutability: a record *is* reachable from its own
    // List field (see RecordTests), and only the fact that this method refuses to follow that List keeps the
    // record/enum half of the heap a DAG. Widening this switch to a mutable container silently destroys the
    // guarantee that reference counting without weak references is complete on that half of the heap; see
    // MemoryModelTests, which fails if a container ever becomes traversable, and FROGLET_SPEC.md section 2.7.
    private static IReadOnlyList<FletValue> GetStructuralChildren(FletValue value) => value.Kind switch
    {
        FletValueKind.Enum => value.AsEnum().Payload,
        FletValueKind.Record => value.AsRecord().Fields,
        FletValueKind.PersistentList => value.AsPersistentList(),
        FletValueKind.PersistentMap => value.AsPersistentMap().Flattened,
        _ => []
    };

    // Record fields and enum payloads are snapshotted from values that already exist, so a structural cycle cannot
    // be produced today by any public or internal API. This guard is kept for a future producer that could build
    // one: such roots then compare by identity only, because combining coinductive equality with
    // traversal-order-dependent hashes would break Equals => GetHashCode.
    // Cost: two extra traversals per structural comparison; see RecordTests for the reachability evidence.
    private static bool HasStructuralCycle(FletValue root)
    {
        Stack<(FletValue Value, bool Exit)> pending = new();
        HashSet<object> visiting = new(ReferenceEqualityComparer.Instance);
        HashSet<object> complete = new(ReferenceEqualityComparer.Instance);
        pending.Push((root, false));
        while (pending.TryPop(out (FletValue Value, bool Exit) item))
        {
            object identity = item.Value._reference!;
            if (item.Exit)
            {
                visiting.Remove(identity);
                complete.Add(identity);
                continue;
            }
            if (complete.Contains(identity))
                continue;
            if (!visiting.Add(identity))
                return true;
            pending.Push((item.Value, true));
            IReadOnlyList<FletValue> children = GetStructuralChildren(item.Value);
            for (int index = children.Count - 1; index >= 0; index--)
            {
                FletValue child = children[index];
                if (IsStructuralComposite(child.Kind))
                    pending.Push((child, false));
            }
        }
        return false;
    }

    private const int StructuralCycleHash = 0x4F1BBCDC;

    private sealed class StructuralPairComparer : IEqualityComparer<(object Left, object Right)>
    {
        public static StructuralPairComparer Instance { get; } = new();

        public bool Equals((object Left, object Right) x, (object Left, object Right) y) =>
            ReferenceEquals(x.Left, y.Left) && ReferenceEquals(x.Right, y.Right);

        public int GetHashCode((object Left, object Right) pair) => HashCode.Combine(
            RuntimeHelpers.GetHashCode(pair.Left), RuntimeHelpers.GetHashCode(pair.Right));
    }

    public override string ToString() => ToDisplayString();

    public static bool operator ==(FletValue left, FletValue right) => left.Equals(right);

    public static bool operator !=(FletValue left, FletValue right) => !left.Equals(right);

    public bool IsTruthy() => Kind switch
    {
        FletValueKind.Null => false,
        FletValueKind.Bool => AsBoolean(),
        FletValueKind.Integer => _bits != 0,
        FletValueKind.Float => FloatBits != 0,
        FletValueKind.String => ReferenceText!.Length != 0,
        FletValueKind.List => AsList().Count != 0,
        FletValueKind.Map => AsMap().Count != 0,
        FletValueKind.Set => AsSet().Count != 0,
        FletValueKind.Deque => AsDeque().Count != 0,
        FletValueKind.PriorityQueue => AsPriorityQueue().Count != 0,
        FletValueKind.PersistentList => AsPersistentList().Count != 0,
        FletValueKind.PersistentMap => AsPersistentMap().Count != 0,
        FletValueKind.SortedSet => AsSortedSet().Count != 0,
        FletValueKind.SortedMap => AsSortedMap().Count != 0,
        FletValueKind.SlotMap => AsSlotMap().Count != 0,
        _ => true
    };

    private static int StableIdentityHash(long identity) => unchecked((int)(identity ^ (identity >> 32)));

    private static string LengthUnitText(LengthUnit unit) => unit switch
    {
        LengthUnit.Px => "px",
        LengthUnit.Em => "em",
        LengthUnit.Rem => "rem",
        LengthUnit.Vw => "vw",
        LengthUnit.Vh => "vh",
        LengthUnit.Percent => "%",
        LengthUnit.Fr => "fr",
        _ => throw new InvalidOperationException($"Unknown LengthUnit value '{unit}'.")
    };

    private static string FormatError(FletRuntimeError error, FletValueDisplayContext context)
    {
        StringBuilder result = new();
        result.Append(context.Append("Error("));
        result.Append(context.Append(error.Code));
        result.Append(context.Append("): "));
        result.Append(context.Append(error.Message));
        return result.ToString();
    }

    private static string FormatRecord(FletRecordValue value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Cycle();
        try
        {
            return FormatNamedValues(value.RecordName, value.Fields, context, depth);
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static string FormatEnum(FletEnumValue value, FletValueDisplayContext context, int depth)
    {
        if (value.Payload.Count == 0)
            return context.Append(value.VariantName);
        if (!context.EnterComposite(value))
            return context.Cycle();
        try
        {
            return FormatNamedValues(value.VariantName, value.Payload, context, depth);
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static string FormatObject(FletObject value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Cycle();
        try
        {
            return value.Owner.GetObjectDisplayString(value, context, depth + 1);
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    internal static string FormatObjectFields(
        string name, IEnumerable<FletValue> fields, FletValueDisplayContext context, int depth) =>
        FormatNamedValues(name, fields, context, depth);

    private static string FormatNamedValues(
        string name, IEnumerable<FletValue> fields, FletValueDisplayContext context, int depth)
    {
        StringBuilder result = new();
        result.Append(context.Append(name));
        result.Append(context.Append("("));
        bool first = true;
        foreach (FletValue field in fields)
        {
            if (context.IsLimited)
                break;
            if (!first)
                result.Append(context.Append(", "));
            first = false;
            result.Append(field.ToDisplayString(context, depth + 1));
        }
        if (!context.IsLimited)
            result.Append(context.Append(")"));
        return result.ToString();
    }

    private static string FormatList(FletList value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Append("[...]");
        try
        {
            StringBuilder result = new();
            result.Append(context.Append("["));
            for (int index = 0; index < value.Count && !context.IsLimited; index++)
            {
                if (index > 0)
                    result.Append(context.Append(", "));
                if (!context.IsLimited)
                    result.Append(value.Values[index].ToDisplayString(context, depth + 1));
            }
            if (!context.IsLimited)
                result.Append(context.Append("]"));
            return result.ToString();
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static string FormatMap(FletMap value, FletValueDisplayContext context, int depth) =>
        FormatEntries(value, "{", value.Entries, context, depth);

    private static string FormatSequence(
        object identity,
        string open,
        IEnumerable<FletValue> values,
        string close,
        FletValueDisplayContext context,
        int depth)
    {
        if (!context.EnterComposite(identity))
            return context.Append(open + "..." + close);
        try
        {
            StringBuilder result = new();
            result.Append(context.Append(open));
            bool first = true;
            foreach (FletValue value in values)
            {
                if (context.IsLimited)
                    break;
                if (!first)
                    result.Append(context.Append(", "));
                first = false;
                if (!context.IsLimited)
                    result.Append(value.ToDisplayString(context, depth + 1));
            }
            if (!context.IsLimited)
                result.Append(context.Append(close));
            return result.ToString();
        }
        finally
        {
            context.LeaveComposite(identity);
        }
    }

    private static string FormatEntries(
        object identity,
        string open,
        IEnumerable<KeyValuePair<FletValue, FletValue>> entries,
        FletValueDisplayContext context,
        int depth)
    {
        if (!context.EnterComposite(identity))
            return context.Append(open + "...}");
        try
        {
            StringBuilder result = new();
            result.Append(context.Append(open));
            bool first = true;
            foreach (KeyValuePair<FletValue, FletValue> entry in entries)
            {
                if (context.IsLimited)
                    break;
                if (!first)
                    result.Append(context.Append(", "));
                first = false;
                if (context.IsLimited)
                    break;
                result.Append(entry.Key.ToDisplayString(context, depth + 1));
                if (context.IsLimited)
                    break;
                result.Append(context.Append(": "));
                if (!context.IsLimited)
                    result.Append(entry.Value.ToDisplayString(context, depth + 1));
            }
            if (!context.IsLimited)
                result.Append(context.Append("}"));
            return result.ToString();
        }
        finally
        {
            context.LeaveComposite(identity);
        }
    }

    // A heap's array order means nothing to a reader, so the queue prints in the order it would pop, each item
    // with its priority.
    private static string FormatPriorityQueue(FletPriorityQueue value, FletValueDisplayContext context, int depth)
    {
        if (!context.EnterComposite(value))
            return context.Append("PriorityQueue[...]");
        try
        {
            StringBuilder result = new();
            result.Append(context.Append("PriorityQueue["));
            bool first = true;
            foreach ((FletValue item, double priority) in value.InPopOrder())
            {
                if (context.IsLimited)
                    break;
                if (!first)
                    result.Append(context.Append(", "));
                first = false;
                if (context.IsLimited)
                    break;
                result.Append(item.ToDisplayString(context, depth + 1));
                if (!context.IsLimited)
                    result.Append(context.Append(": " + FletPriorityQueue.FormatPriority(priority)));
            }
            if (!context.IsLimited)
                result.Append(context.Append("]"));
            return result.ToString();
        }
        finally
        {
            context.LeaveComposite(value);
        }
    }

    private static bool IsNumber(FletValueKind kind) =>
        kind is FletValueKind.Integer or FletValueKind.Float;
}
