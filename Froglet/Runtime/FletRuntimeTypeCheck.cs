using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>
/// A runtime type contract resolved once from its written name, so checking a value against it costs a kind
/// test instead of re-reading the name.
/// </summary>
/// <remarks>
/// <para>
/// The contract of a record field, an enum payload or a parameter is a string fixed at compile time, yet it
/// was re-interpreted on every check: tested for a nullable suffix, parsed as a possible generic, compared
/// against a dozen reserved names and looked up in the module's record table. That work is paid per field of
/// every construction, which measured at roughly 470 ns a field.
/// </para>
/// <para>
/// Only the shapes whose answer reduces to a kind test — and a reference comparison for a record — are
/// resolved here. Everything else keeps <see cref="Kind.Unresolved"/> and takes the original path unchanged:
/// function types, <c>Result</c>, collections, class names and anything unrecognised. A cache that answered
/// those too would be a second implementation of assignability, and two implementations of one rule disagree
/// eventually.
/// </para>
/// </remarks>
internal readonly struct FletRuntimeTypeCheck
{
    internal enum Kind : byte
    {
        /// <summary>No fast answer; the caller must use the full check.</summary>
        Unresolved,

        /// <summary>Any non-null value.</summary>
        Any,

        /// <summary>Exactly one value kind.</summary>
        ExactKind,

        /// <summary>An Integer or a Float.</summary>
        Number,

        /// <summary>A numeric type with a range, so the value must also fit.</summary>
        Numeric,

        /// <summary>A record of one definition, compared by reference.</summary>
        Record
    }

    private FletRuntimeTypeCheck(
        Kind shape,
        bool nullable,
        FletValueKind valueKind = default,
        FletNumericType? numeric = null,
        FletRecordDefinition? record = null)
    {
        Shape = shape;
        Nullable = nullable;
        ValueKind = valueKind;
        Numeric = numeric;
        Record = record;
    }

    // These five are read by the C backend, which renders a resolved contract as a static C table instead of
    // answering it here. That keeps one implementation of assignability and two renderings of it; a second
    // resolver in the emitter would be the "two implementations of one rule" mistake this type exists to
    // avoid, and the one it would make is the worst kind — a native binary accepting a value the interpreter
    // refuses.
    internal Kind Shape { get; }

    internal bool Nullable { get; }

    internal FletValueKind ValueKind { get; }

    internal FletNumericType? Numeric { get; }

    internal FletRecordDefinition? Record { get; }

    internal static readonly FletRuntimeTypeCheck Unresolved = new(Kind.Unresolved, false);

    /// <summary>
    /// True for a floating-point contract (<c>Float</c>, <c>Float32</c>, their nullable forms and newtypes over
    /// them): an Int it accepts is stored as the Float it widens to, so <c>Float y = 7; y / 2</c> is 3.5 here as
    /// in typed IL and native C, which hold the place as a double.
    /// </summary>
    internal bool WidensIntegers => Shape == Kind.Numeric && Numeric!.IsFloatingPoint;

    /// <summary>
    /// The value a place of this contract holds once <paramref name="value"/>, which the contract accepts, is
    /// stored in it: the value itself, except an Int under a floating-point contract, which becomes its Float.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal FletValue Store(FletValue value) =>
        value.Kind == FletValueKind.Integer && WidensIntegers ? FletValue.FromFloat(value.AsInteger()) : value;

    /// <summary>Answers the contract. Only valid when <see cref="Shape"/> is not <see cref="Kind.Unresolved"/>.</summary>
    internal bool Accepts(FletValue value)
    {
        if (value.Kind == FletValueKind.Null)
            return Nullable;

        return Shape switch
        {
            Kind.Any => true,
            Kind.ExactKind => value.Kind == ValueKind,
            Kind.Number => value.Kind is FletValueKind.Integer or FletValueKind.Float,
            Kind.Numeric => value.Kind switch
            {
                FletValueKind.Integer => Numeric!.Contains(value.AsInteger()),
                FletValueKind.Float => Numeric!.Contains(value.AsFloat()),
                _ => false
            },
            Kind.Record => value.Kind == FletValueKind.Record &&
                ReferenceEquals(value.AsRecord().Definition, Record),
            _ => throw new InvalidOperationException("An unresolved runtime type check cannot answer.")
        };
    }

    /// <summary>
    /// Resolves a written type name, or returns <see cref="Unresolved"/> when the answer does not reduce to a
    /// kind test. Called once per name per module; the result is cached by the module.
    /// </summary>
    internal static FletRuntimeTypeCheck Resolve(BytecodeModule module, string typeName)
    {
        // A function type may end in '?' without being nullable in this sense, and the original check treats
        // it specially, so it is left to the full path along with everything else unrecognised here.
        if (FletTypeFacts.IsFunctionType(typeName))
            return Unresolved;

        bool nullable = false;
        string name = typeName;
        if (name.Length > 1 && name[^1] == '?')
        {
            nullable = true;
            name = name[..^1];
            // A nullable wrapper around something unresolved stays unresolved, and an Optional view is not
            // handled here: GetNonNullableTypeName knows more about it than this does.
            if (name.Length == 0 || name[^1] == '?')
                return Unresolved;
        }

        // A newtype is its underlying type at run time: `Style` is checked as the String it wraps.
        if (module.NewtypeErasures.TryGetValue(name, out string? erased) && erased != name)
            return Resolve(module, nullable ? erased + "?" : erased);

        // Plain `Any` rejects null; only `Any?` accepts it. Hardcoding nullable here would have widened a
        // contract, which is the one kind of mistake a cache must never make.
        if (name == FletTypeFacts.Any)
            return new FletRuntimeTypeCheck(Kind.Any, nullable);
        if (name == FletTypeFacts.Number)
            return new FletRuntimeTypeCheck(Kind.Number, nullable);
        if (name == FletTypeFacts.Bool)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Bool);
        if (name == FletTypeFacts.String)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.String);
        if (name == FletTypeFacts.Length)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Length);
        if (name == FletTypeFacts.LengthUnit)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.LengthUnit);
        if (name is FletTypeFacts.Duration or FletTypeFacts.Angle)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Float);
        // A Pointer is its address, erased to an Int as a newtype is to its underlying type.
        if (name == FletTypeFacts.Pointer)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Integer);
        if (FletTypeFacts.TryGetNumericType(name, out FletNumericType? numeric))
            return new FletRuntimeTypeCheck(Kind.Numeric, nullable, numeric: numeric);
        if (module.TryGetRecordDefinition(name, out FletRecordDefinition? record))
            return new FletRuntimeTypeCheck(Kind.Record, nullable, record: record);

        return Unresolved;
    }
}

/// <summary>
/// The contract of one written type name, built once and shared by every check of that name: it answers exactly
/// what <see cref="FletVirtualMachine.IsRuntimeValueAssignableTo(BytecodeModule, FletValue, string)"/> answers.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="FletRuntimeTypeCheck"/> resolves only the names that reduce to a kind test; every other name — a
/// generic collection, an enum, a class, a <c>Result</c>, a function type — re-read its string on every check,
/// which was most of the time of a slice stored into a <c>List&lt;Int&gt;</c> local. This is the virtual
/// machine's own fast check (its <c>FastTypeCheck</c>) for the typed IL tier: no second rule of
/// assignability, only memos of answers the full check gave, kept where that answer provably depends on less
/// than the whole value (the value's kind, its class, its enum name, its closure's function).
/// </para>
/// <para>
/// Generated code may run on several threads, so a memo that pairs a key with its answer is one immutable
/// object, read once; a kind's answer is one byte, and two threads computing it write the same byte.
/// </para>
/// </remarks>
internal sealed class FletTypeChecker
{
    private readonly BytecodeModule _module;
    private readonly string _name;
    private readonly FletRuntimeTypeCheck _resolved;
    private readonly sbyte[] _kindAnswers = new sbyte[32];
    private readonly bool _enumNameDecides;
    private readonly bool _isFunctionType;
    private readonly bool _functionKindDecides;
    private readonly FletTypeChecker? _okCheck;
    private readonly FletTypeChecker? _errorCheck;
    private Memo? _lastClass;
    private Memo? _lastEnumName;
    private Memo? _lastFunction;

    private sealed record Memo(object Key, bool Accepted);

    /// <summary>The type name this checker answers for, as written.</summary>
    internal string Name => _name;

    /// <param name="module">The module whose records and contracts the name is read against.</param>
    /// <param name="name">The written type name.</param>
    /// <param name="unresolvedOnly">
    /// True for the payload check of a <c>Result</c>: the full check's loop answers the payload without the
    /// resolved shortcut, so this check must too.
    /// </param>
    internal FletTypeChecker(BytecodeModule module, string name, bool unresolvedOnly = false)
    {
        _module = module;
        _name = name;
        _resolved = unresolvedOnly ? FletRuntimeTypeCheck.Unresolved : module.GetRuntimeTypeCheck(name);

        if (!FletTypeFacts.IsNullableType(name) &&
            FletTypeFacts.TryGetResultTypes(name, out string successType, out string errorType))
        {
            _okCheck = new FletTypeChecker(module, successType, unresolvedOnly: true);
            _errorCheck = new FletTypeChecker(module, errorType, unresolvedOnly: true);
        }

        _isFunctionType = FletTypeFacts.IsFunctionType(name);
        _enumNameDecides = true;
        _functionKindDecides = true;
        string current = name;
        while (true)
        {
            bool isFunction = FletTypeFacts.IsFunctionType(current);
            if (isFunction)
                _functionKindDecides = false;
            if (isFunction || FletTypeFacts.TryGetResultTypes(current, out _, out _))
            {
                _enumNameDecides = false;
                break;
            }
            if (!FletTypeFacts.IsNullableType(current))
                break;
            string inner = FletTypeFacts.GetNonNullableTypeName(current);
            if (inner == current)
                break;
            current = inner;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public bool Accepts(in FletValue value) =>
        _resolved.Shape != FletRuntimeTypeCheck.Kind.Unresolved ? _resolved.Accepts(value) : AcceptsUnresolved(value);

    private bool AcceptsUnresolved(FletValue value)
    {
        switch (value.Kind)
        {
            case FletValueKind.Null:
            case FletValueKind.Bool:
            case FletValueKind.Length:
            case FletValueKind.LengthUnit:
            case FletValueKind.String:
            case FletValueKind.List:
            case FletValueKind.Map:
            case FletValueKind.Error:
            case FletValueKind.Reference:
            case FletValueKind.Future:
            case FletValueKind.Set:
            case FletValueKind.Deque:
            case FletValueKind.PriorityQueue:
                return AcceptsByKind(value);

            case FletValueKind.Object:
            {
                FletClass definition = ((FletObject)value.RawReference!).ClassDefinition;
                Memo? last = _lastClass;
                if (last is not null && ReferenceEquals(last.Key, definition))
                    return last.Accepted;
                bool accepted = FletVirtualMachine.IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
                _lastClass = new Memo(definition, accepted);
                return accepted;
            }

            case FletValueKind.Function when _isFunctionType:
            {
                // The full check's ownership test, then an answer that reads only the closure's definition.
                FletClosure closure = (FletClosure)value.RawReference!;
                bool belongsToModule = closure.Owner is { } owner
                    ? ReferenceEquals(((IFletObjectRuntime)owner).Module, _module)
                    : (uint)closure.FunctionId < (uint)_module.Functions.Count &&
                      ReferenceEquals(_module.Functions[closure.FunctionId], closure.Function);
                if (!belongsToModule)
                    return false;
                Memo? last = _lastFunction;
                if (last is not null && ReferenceEquals(last.Key, closure.Function))
                    return last.Accepted;
                bool accepted = FletVirtualMachine.IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
                _lastFunction = new Memo(closure.Function, accepted);
                return accepted;
            }

            case FletValueKind.Function when _functionKindDecides:
                return AcceptsByKind(value);

            case FletValueKind.Enum when _okCheck is not null:
            {
                // The full check's loop, once round: the payload is then checked from the top against S or E.
                FletEnumValue result = (FletEnumValue)value.RawReference!;
                if (result.EnumName != FletTypeFacts.Result || result.Payload.Count != 1)
                    return false;
                return result.VariantName switch
                {
                    "Ok" => _okCheck.Accepts(result.Payload[0]),
                    "Err" => _errorCheck!.Accepts(result.Payload[0]),
                    _ => false
                };
            }

            case FletValueKind.Enum when _enumNameDecides:
            {
                string enumName = ((FletEnumValue)value.RawReference!).EnumName;
                Memo? last = _lastEnumName;
                if (last is not null && string.Equals((string)last.Key, enumName, StringComparison.Ordinal))
                    return last.Accepted;
                bool accepted = FletVirtualMachine.IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
                _lastEnumName = new Memo(enumName, accepted);
                return accepted;
            }

            default:
                // Int and Float (a range), records and native objects depend on the value itself; a Result name
                // checked against a non-enum is answered by the full check without reading anything else.
                return FletVirtualMachine.IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
        }
    }

    private bool AcceptsByKind(FletValue value)
    {
        ref sbyte answer = ref _kindAnswers[(int)value.Kind];
        if (answer == 0)
        {
            answer = FletVirtualMachine.IsUnresolvedRuntimeValueAssignableTo(_module, value, _name)
                ? (sbyte)1
                : (sbyte)-1;
        }
        return answer > 0;
    }
}
