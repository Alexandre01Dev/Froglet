using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Expression-level casts: <c>value as T</c> and <c>value as? T</c>.
/// </summary>
/// <remarks>
/// <para>
/// A cast never converts. <c>value as T</c> is the value when <c>value is T</c> holds at run time, and otherwise the
/// run-time error FLET2012, which names the value's type and <c>T</c>; once it succeeds the value is exactly what a
/// <c>T</c> declaration initialised with it would hold. <c>value as? T</c> is the value or <c>null</c>, typed
/// <c>T?</c>. Numbers are converted by <c>Int(x)</c> and <c>Float(x)</c>, never by a cast.
/// </para>
/// <para>
/// The checker sorts every cast into one of four cases. A <b>dynamic</b> cast needs a run-time test: the source is
/// <c>Any</c>, a type parameter, a base class, an interface, <c>Number</c>, or a nullable form of the target. A
/// <b>redundant</b> cast cannot fail (an upcast, or the type the value already has): it is the warning FLET1471 and
/// emits nothing. A cast between two different numeric types is FLET1472. A cast that can never succeed (unrelated
/// classes, a String to a record, <c>null</c> to a non-nullable type) is FLET1470. A target the run time cannot
/// test — a generic instance, a type parameter, a newtype — is FLET1279, the limit <c>is</c> already has.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private enum CastKind
    {
        /// <summary>A run-time test decides.</summary>
        Dynamic,

        /// <summary>The static types already prove it: the cast cannot fail.</summary>
        Redundant,

        /// <summary>Two different numeric types: a conversion, which <c>as</c> is not.</summary>
        Numeric,

        /// <summary>No value of the source type can be of the target type.</summary>
        Impossible
    }

    private readonly HashSet<(string Code, int Start)> _reportedCastWarnings = [];

    /// <summary>The static type of a cast: its target, made nullable for <c>as?</c>.</summary>
    private string InferCastExpressionType(CastExpressionSyntax cast) =>
        cast.IsSafe ? MakeNullableTypeName(GetCastTargetValueType(cast)) : cast.Type.Name;

    /// <summary>The type a cast tests for: <c>T</c> for <c>as? T</c> and <c>as? T?</c> alike.</summary>
    private static string GetCastTargetValueType(CastExpressionSyntax cast) =>
        cast.IsSafe ? FletTypeFacts.GetNonNullableTypeName(cast.Type.Name) : cast.Type.Name;

    private static string MakeNullableTypeName(string typeName) =>
        FletTypeFacts.IsNullableType(typeName) || typeName is FletTypeFacts.Null or FletTypeFacts.Never
            ? typeName
            : typeName + "?";

    private void CompileCastExpression(CastExpressionSyntax cast)
    {
        ValidateTypeReference(cast.Type);
        bool erased = ValidateRuntimeTypeTest(cast.Type, "A cast");
        string sourceType = InferExpressionType(cast.Expression);
        string targetType = GetCastTargetValueType(cast);
        CompileExpression(cast.Expression);
        if (erased)
            return;

        // `as?` tests the value type and gives null otherwise, so it is judged as `as` to that value type would be,
        // from the value's own type: a nullable source adds only the null that `as?` passes through anyway.
        string judgedSource = cast.IsSafe ? FletTypeFacts.GetNonNullableTypeName(sourceType) : sourceType;
        switch (ClassifyCast(judgedSource, targetType))
        {
            case CastKind.Redundant:
                ReportRedundantCast(cast, sourceType);
                return;
            case CastKind.Numeric:
                ReportNumericCast(cast, judgedSource, targetType);
                return;
            case CastKind.Impossible:
                ReportImpossibleCast(cast, judgedSource, targetType);
                return;
        }

        string runtimeType = EncodeRuntimeTypeName(_currentModule, targetType);
        if (!cast.IsSafe)
        {
            Emit(OpCode.CastType, AddConstant(FletValue.FromString(runtimeType)), cast.Span);
            // An Int is a Float at run time (`3 is Float`), and a typed tier's check would make it one: the cast
            // leaves the value as it is instead, as `is` and `as?` do, so that every tier sees the same value.
            if (!IsFloatingNumericType(targetType))
                EmitTypeCheck(targetType, cast.Span);
            return;
        }

        // value as? T:  dup; is T; if not, drop it for null. Both paths reach the end by a jump of their own, even
        // the one that could fall through: typed IL widens the value and the null into one dynamic slot only where
        // every way into the merge is an unconditional jump (TypedBytecodeLowerer.TryWidenMergedStack).
        Emit(OpCode.Duplicate, cast.Span);
        Emit(OpCode.TypeIs, AddConstant(FletValue.FromString(runtimeType)), cast.Span);
        int toNull = EmitJump(OpCode.JumpIfFalse, cast.Span);
        // Typed IL may hold the value as its class — even an `Any` whose every assignment it has seen — so both
        // paths pass a check that cannot fail and leaves the value dynamic: the merge then joins two dynamic
        // values and needs no widening, which typed IL refuses in a function with a try and which, after a local
        // took the class, it cannot undo (FLETIL1306).
        EmitTypeCheck(MakeNullableTypeName(FletTypeFacts.Any), cast.Span);
        int valueToEnd = EmitJump(OpCode.Jump, cast.Span);
        PatchJump(toNull, _instructions.Count);
        Emit(OpCode.Pop, cast.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), cast.Span);
        // The null joins as the same dynamic value the other path carries, exactly as `Any? x = null` holds it, so
        // the merge needs no widening — which typed IL refuses in a function with a try (exception regions).
        EmitTypeCheck(MakeNullableTypeName(FletTypeFacts.Any), cast.Span);
        int nullToEnd = EmitJump(OpCode.Jump, cast.Span);
        PatchJump(valueToEnd, _instructions.Count);
        PatchJump(nullToEnd, _instructions.Count);
    }

    /// <summary>
    /// How a cast from a value of <paramref name="sourceType"/> to <paramref name="targetType"/> is decided. Also
    /// used by class type patterns in <c>match</c>, which test exactly what <c>as?</c> tests.
    /// </summary>
    private CastKind ClassifyCast(string sourceType, string targetType)
    {
        if (IsDynamicCastSource(sourceType))
            return CastKind.Dynamic;

        string sourceValue = FletTypeFacts.GetNonNullableTypeName(sourceType);
        string targetValue = FletTypeFacts.GetNonNullableTypeName(targetType);
        if (IsNumberLike(sourceValue) && IsNumberLike(targetValue) && sourceValue != targetValue)
        {
            // Number is the one numeric supertype a value can be cast down from; anything else is a conversion.
            if (targetValue == FletTypeFacts.Number)
                return CastKind.Redundant;
            if (sourceValue == FletTypeFacts.Number && FletTypeFacts.TryGetNumericType(targetValue, out _))
                return CastKind.Dynamic;
            return CastKind.Numeric;
        }

        if (sourceType != FletTypeFacts.Never && IsTypeAssignableTo(sourceType, targetType))
            return CastKind.Redundant;
        if (sourceType == FletTypeFacts.Null)
            return FletTypeFacts.IsNullableType(targetType) ? CastKind.Redundant : CastKind.Impossible;
        return CanCastSucceed(sourceValue, targetValue) ? CastKind.Dynamic : CastKind.Impossible;
    }

    /// <summary>A source whose static type says nothing about its run-time type.</summary>
    private bool IsDynamicCastSource(string sourceType)
    {
        string value = FletTypeFacts.GetNonNullableTypeName(sourceType);
        return value is FletTypeFacts.Any || IsTypeParameterInScope(value);
    }

    private static bool IsFloatingNumericType(string typeName) =>
        FletTypeFacts.TryGetNumericType(FletTypeFacts.GetNonNullableTypeName(typeName), out FletNumericType? numeric) &&
        numeric!.IsFloatingPoint;

    private static bool IsNumberLike(string typeName) =>
        FletTypeFacts.IsNumericType(typeName) || typeName is FletTypeFacts.Duration or FletTypeFacts.Angle;

    /// <summary>
    /// Whether some value of <paramref name="sourceType"/> can also be a <paramref name="targetType"/>; both are value
    /// (non-nullable) types and the source is not assignable to the target. Only a provable disjointness is false:
    /// two different kinds of run-time value, two classes unrelated by inheritance, or a struct that does not
    /// implement the interface.
    /// </summary>
    private bool CanCastSucceed(string sourceType, string targetType)
    {
        string? sourceKind = GetCastKind(sourceType);
        string? targetKind = GetCastKind(targetType);
        if (sourceKind is null || targetKind is null)
            return true;
        if (!string.Equals(sourceKind, targetKind, StringComparison.Ordinal))
            return false;
        if (sourceKind != "object")
            return true;
        if (!TryResolveClass(sourceType, out ClassBuilder? source) || source is null ||
            !TryResolveClass(targetType, out ClassBuilder? target) || target is null)
            return true;
        if (IsClassAssignableTo(target, source))
            return true;
        if (!source.IsInterface && !target.IsInterface)
            return false;
        if (source.IsInterface && target.IsInterface)
            return true;
        // A class that does not implement the interface may have a subclass that does; a struct has none.
        ClassBuilder concrete = source.IsInterface ? target : source;
        ClassBuilder contract = source.IsInterface ? source : target;
        return !concrete.IsStruct || IsClassAssignableTo(concrete, contract);
    }

    /// <summary>
    /// The kind of run-time value a static value type stands for — two different kinds never hold the same value —
    /// or null when the type does not settle it (<c>Any</c>, <c>Error</c>, a host type).
    /// </summary>
    private string? GetCastKind(string typeName)
    {
        if (typeName is FletTypeFacts.Any or FletTypeFacts.Error || IsTypeParameterInScope(typeName))
            return null;
        if (TryResolveClass(typeName, out _))
            return "object";
        string runtime = FletTypeFacts.GetRuntimeTypeName(typeName);
        int genericStart = runtime.IndexOf('<');
        string baseName = genericStart < 0 ? runtime : runtime[..genericStart];
        if (TryResolveNewtype(baseName, out _))
            return "newtype:" + baseName;
        if (TryResolveRecord(baseName, out RecordBuilder? record) && record is not null)
            return "record:" + record.Id;
        if (runtime == FletTypeFacts.Result)
            return "enum:" + FletTypeFacts.Result;
        if (TryResolveEnum(baseName, out EnumBuilder? enumBuilder) && enumBuilder is not null)
            return "enum:" + enumBuilder.Id;
        if (IsNumberLike(typeName))
            return "number";
        if (FletTypeFacts.IsFunctionType(typeName))
            return "function";
        return baseName switch
        {
            FletTypeFacts.ReadList => FletTypeFacts.List,
            FletTypeFacts.ReadMap => FletTypeFacts.Map,
            FletTypeFacts.String or FletTypeFacts.Bool or FletTypeFacts.Length or FletTypeFacts.LengthUnit or
                FletTypeFacts.List or FletTypeFacts.Map or FletTypeFacts.Future or FletTypeFacts.Null => baseName,
            _ when FletTypeFacts.TryGetElementCollectionType(typeName, out string collection, out _) => collection,
            _ when FletTypeFacts.TryGetKeyedCollectionType(typeName, out string keyed, out _, out _) => keyed,
            _ => null
        };
    }

    private void ReportRedundantCast(CastExpressionSyntax cast, string sourceType)
    {
        string target = InferCastExpressionType(cast);
        string message = string.Equals(sourceType, target, StringComparison.Ordinal)
            ? $"This cast is redundant: the value is already {Quote(target)}."
            : $"This cast is redundant: {Quote(sourceType)} is always {Quote(target)}, so the cast cannot fail. " +
              "Remove it, or declare the variable with that type.";
        if (_reportedCastWarnings.Add(("FLET1471", cast.AsKeyword.Span.Start)))
            ReportWarning("FLET1471", message, TextSpan.FromBounds(cast.AsKeyword.Span.Start, cast.Span.End));
    }

    private void ReportNumericCast(CastExpressionSyntax cast, string sourceType, string targetType)
    {
        string conversion = FletTypeFacts.IsIntegerType(targetType)
            ? "Convert it with Int(x), which truncates toward zero."
            : FletTypeFacts.TryGetNumericType(targetType, out FletNumericType? numeric) && numeric!.IsFloatingPoint
                ? "Convert it with Float(x)."
                : $"Build {Quote(targetType)} explicitly.";
        Report("FLET1472",
            $"'as' does not convert numbers: {Quote(sourceType)} never becomes {Quote(targetType)} by a cast. " +
            conversion,
            cast.Span);
    }

    private void ReportImpossibleCast(CastExpressionSyntax cast, string sourceType, string targetType)
    {
        string target = cast.IsSafe ? targetType : cast.Type.Name;
        string message = sourceType == FletTypeFacts.Null
            ? cast.IsSafe
                ? $"This cast can never succeed: null is never {Quote(target)}, so it is always null."
                : $"This cast can never succeed: null is never {Quote(target)}. Cast to '{target}?' or use 'as?'."
            : TryResolveNewtype(sourceType, out _)
                ? $"This cast can never succeed: {Quote(sourceType)} is never {Quote(target)}. Read its value " +
                  "with '.value'."
                : $"This cast can never succeed: {Quote(sourceType)} is never {Quote(target)}" +
                  (cast.IsSafe ? ", so it is always null." : ".");
        Report("FLET1470", message, cast.Span);
    }

    /// <summary><c>a 'Float'</c>, <c>an 'Enemy'</c>: a type name with its article, for a message.</summary>
    private static string Quote(string typeName) =>
        (typeName.Length > 0 && "AEIOU".Contains(typeName[0]) ? "an '" : "a '") + typeName + "'";
}
