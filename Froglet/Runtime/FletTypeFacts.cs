namespace Froglet.Runtime;

/// <summary>Provides canonical Froglet type names and gradual assignability rules.</summary>
public static class FletTypeFacts
{
    public const string Any = "Any";
    public const string Null = "Null";
    public const string Bool = "Bool";
    public const string Int = "Int";
    public const string Int8 = "Int8";
    public const string Int16 = "Int16";
    public const string Int32 = "Int32";
    public const string Int64 = "Int64";
    public const string UInt8 = "UInt8";
    public const string UInt16 = "UInt16";
    public const string UInt32 = "UInt32";
    public const string UInt64 = "UInt64";
    public const string Byte = "Byte";
    public const string Float = "Float";
    public const string Float32 = "Float32";
    public const string Float64 = "Float64";
    public const string Number = "Number";
    public const string String = "String";
    public const string List = "List";
    public const string Map = "Map";
    public const string Void = "Void";
    public const string Error = "Error";
    public const string Disposable = "Disposable";
    public const string Never = "Never";

    private static readonly FletNumericType Int8Type = new(
        Int8, typeof(sbyte), 8, true, true, sbyte.MinValue, sbyte.MaxValue);
    private static readonly FletNumericType Int16Type = new(
        Int16, typeof(short), 16, true, true, short.MinValue, short.MaxValue);
    private static readonly FletNumericType Int32Type = new(
        Int32, typeof(int), 32, true, true, int.MinValue, int.MaxValue);
    private static readonly FletNumericType Int64Type = new(
        Int64, typeof(long), 64, true, true, long.MinValue, long.MaxValue);
    private static readonly FletNumericType UInt8Type = new(
        UInt8, typeof(byte), 8, true, false, byte.MinValue, byte.MaxValue);
    private static readonly FletNumericType UInt16Type = new(
        UInt16, typeof(ushort), 16, true, false, ushort.MinValue, ushort.MaxValue);
    private static readonly FletNumericType UInt32Type = new(
        UInt32, typeof(uint), 32, true, false, uint.MinValue, uint.MaxValue);
    private static readonly FletNumericType UInt64Type = new(
        UInt64, typeof(ulong), 64, true, false, ulong.MinValue, 18446744073709551615m);
    private static readonly FletNumericType Float32Type = new(
        Float32, typeof(float), 32, false, true);
    private static readonly FletNumericType Float64Type = new(
        Float64, typeof(double), 64, false, true);

    private static readonly IReadOnlyDictionary<string, FletNumericType> NumericTypesByName =
        new Dictionary<string, FletNumericType>(StringComparer.Ordinal)
        {
            [Int] = Int64Type,
            [Int8] = Int8Type,
            [Int16] = Int16Type,
            [Int32] = Int32Type,
            [Int64] = Int64Type,
            [UInt8] = UInt8Type,
            [UInt16] = UInt16Type,
            [UInt32] = UInt32Type,
            [UInt64] = UInt64Type,
            [Byte] = UInt8Type,
            [Float] = Float64Type,
            [Float32] = Float32Type,
            [Float64] = Float64Type
        };

    /// <summary>Gets all canonical numeric representations supported by Froglet.</summary>
    public static IReadOnlyList<FletNumericType> NumericTypes { get; } =
        [Int8Type, Int16Type, Int32Type, Int64Type, UInt8Type, UInt16Type, UInt32Type, UInt64Type,
            Float32Type, Float64Type];

    /// <summary>Returns whether a name identifies a built-in Froglet type.</summary>
    public static bool IsBuiltIn(string typeName)
    {
        string nonNullableTypeName = GetNonNullableTypeName(typeName);
        return nonNullableTypeName is Any or Null or Bool or Number or String or List or Map or Void or Error or
            Disposable ||
            TryGetNumericType(nonNullableTypeName, out _) || TryGetListElementType(nonNullableTypeName, out _);
    }

    /// <summary>Returns whether a type explicitly permits the absence of a value.</summary>
    public static bool IsNullableType(string typeName) =>
        typeName.Length > 1 && typeName.EndsWith("?", StringComparison.Ordinal);

    /// <summary>Removes a single nullable suffix from a canonical Froglet type name.</summary>
    public static string GetNonNullableTypeName(string typeName) =>
        IsNullableType(typeName) ? typeName[..^1] : typeName;

    /// <summary>Returns whether a type is part of Froglet's numeric hierarchy.</summary>
    public static bool IsNumericType(string typeName) =>
        typeName == Number || TryGetNumericType(typeName, out _);

    /// <summary>Returns whether a type has a concrete integer representation.</summary>
    public static bool IsIntegerType(string typeName) =>
        TryGetNumericType(typeName, out FletNumericType? numericType) && numericType!.IsInteger;

    /// <summary>Resolves a numeric alias to its canonical representation.</summary>
    public static bool TryGetNumericType(string typeName, out FletNumericType? numericType) =>
        NumericTypesByName.TryGetValue(typeName, out numericType);

    /// <summary>Finds the result representation used by arithmetic on two concrete numeric types.</summary>
    public static bool TryPromoteNumericTypes(
        string leftTypeName,
        string rightTypeName,
        out FletNumericType? resultType)
    {
        resultType = null;
        if (!TryGetNumericType(leftTypeName, out FletNumericType? left) ||
            !TryGetNumericType(rightTypeName, out FletNumericType? right))
        {
            return false;
        }

        if (left!.IsFloatingPoint || right!.IsFloatingPoint)
        {
            int floatWidth = Math.Max(
                left.IsFloatingPoint ? left.BitWidth : 0,
                right!.IsFloatingPoint ? right.BitWidth : 0);
            int integerWidth = Math.Max(
                left.IsInteger ? left.BitWidth : 0,
                right.IsInteger ? right.BitWidth : 0);
            resultType = floatWidth == 64 || integerWidth > 32 ? Float64Type : Float32Type;
            return true;
        }

        int minimumWidth = Math.Max(32, Math.Max(left.BitWidth, right.BitWidth));
        if (left.IsSigned == right.IsSigned)
        {
            resultType = FindIntegerType(minimumWidth, left.IsSigned);
            return resultType is not null;
        }

        FletNumericType signed = left.IsSigned ? left : right;
        FletNumericType unsigned = left.IsUnsigned ? left : right;
        int signedWidth = Math.Max(32, signed.BitWidth);
        if (signedWidth <= unsigned.BitWidth)
            signedWidth = unsigned.BitWidth < 64 ? 64 : 0;

        resultType = FindIntegerType(signedWidth, true);
        return resultType is not null;
    }

    /// <summary>Gets the source-facing name for a promoted numeric result.</summary>
    public static string GetPromotedTypeName(
        string leftTypeName,
        string rightTypeName,
        FletNumericType resultType)
    {
        if (resultType == Int64Type && (leftTypeName == Int || rightTypeName == Int))
            return Int;
        if (resultType == Float64Type && (leftTypeName == Float || rightTypeName == Float))
            return Float;
        return resultType.CanonicalName;
    }

    /// <summary>Creates the canonical name for a typed Froglet List.</summary>
    public static string MakeListType(string elementTypeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(elementTypeName);
        return $"{List}<{elementTypeName}>";
    }

    /// <summary>Returns whether a type is a raw or typed Froglet List.</summary>
    public static bool IsListType(string typeName) =>
        GetNonNullableTypeName(typeName) == List || TryGetListElementType(typeName, out _);

    /// <summary>Reads the element type from a canonical List type name.</summary>
    public static bool TryGetListElementType(string typeName, out string elementTypeName)
    {
        const string prefix = "List<";
        string nonNullableTypeName = GetNonNullableTypeName(typeName);
        if (nonNullableTypeName.StartsWith(prefix, StringComparison.Ordinal) &&
            nonNullableTypeName.EndsWith('>') &&
            nonNullableTypeName.Length > prefix.Length + 1)
        {
            elementTypeName = nonNullableTypeName[prefix.Length..^1].Trim();
            return elementTypeName.Length > 0;
        }

        elementTypeName = Any;
        return false;
    }

    /// <summary>Gets the non-generic runtime type used for native member lookup.</summary>
    public static string GetRuntimeTypeName(string typeName)
    {
        string nonNullableTypeName = GetNonNullableTypeName(typeName);
        return IsListType(nonNullableTypeName) ? List : nonNullableTypeName;
    }

    /// <summary>Gets the canonical runtime type name for a Froglet value.</summary>
    public static string GetTypeName(FletValue value) => value.Kind switch
    {
        FletValueKind.Null => Null,
        FletValueKind.Bool => Bool,
        FletValueKind.Integer => Int,
        FletValueKind.Float => Float,
        FletValueKind.String => String,
        FletValueKind.NativeObject => value.NativeTypeName,
        FletValueKind.Object => value.ObjectTypeName,
        FletValueKind.List => List,
        FletValueKind.Map => Map,
        FletValueKind.Error => Error,
        FletValueKind.Reference => "Ref",
        _ => throw new InvalidOperationException($"Unknown Froglet value kind: {value.Kind}.")
    };

    /// <summary>Checks whether a runtime value satisfies a type contract.</summary>
    public static bool IsValueAssignableTo(FletValue value, string targetTypeName)
    {
        if (IsNullableType(targetTypeName))
        {
            return value.Kind == FletValueKind.Null ||
                IsValueAssignableTo(value, GetNonNullableTypeName(targetTypeName));
        }
        if (targetTypeName == Any)
            return value.Kind != FletValueKind.Null;
        if (targetTypeName == Number)
            return value.Kind is FletValueKind.Integer or FletValueKind.Float;
        if (TryGetNumericType(targetTypeName, out FletNumericType? targetNumericType))
        {
            return value.Kind switch
            {
                FletValueKind.Integer => targetNumericType!.Contains(value.AsInteger()),
                FletValueKind.Float => targetNumericType!.Contains(value.AsFloat()),
                _ => false
            };
        }
        if (value.Kind == FletValueKind.Object)
            return value.AsObject().ClassDefinition.IsAssignableTo(targetTypeName);

        return IsTypeAssignableTo(GetTypeName(value), targetTypeName);
    }

    /// <summary>Checks gradual assignability between canonical type names.</summary>
    public static bool IsTypeAssignableTo(string sourceTypeName, string targetTypeName)
    {
        if (sourceTypeName == targetTypeName)
            return true;
        if (sourceTypeName == Never)
            return true;
        if (IsNullableType(targetTypeName))
        {
            string targetValueType = GetNonNullableTypeName(targetTypeName);
            return sourceTypeName == Null ||
                IsTypeAssignableTo(GetNonNullableTypeName(sourceTypeName), targetValueType);
        }
        if (IsNullableType(sourceTypeName))
            return false;
        if (sourceTypeName == Any)
            return true;
        if (targetTypeName == Any)
            return sourceTypeName != Null;
        if (IsListType(sourceTypeName) && targetTypeName == List)
            return true;
        if (sourceTypeName == List && IsListType(targetTypeName))
            return true;
        if (TryGetListElementType(sourceTypeName, out string sourceElementType) &&
            TryGetListElementType(targetTypeName, out string targetElementType))
        {
            return sourceElementType == Any || targetElementType == Any || sourceElementType == targetElementType;
        }
        if (targetTypeName == Number)
            return IsNumericType(sourceTypeName);
        if (TryGetNumericType(sourceTypeName, out FletNumericType? sourceNumericType) &&
            TryGetNumericType(targetTypeName, out FletNumericType? targetNumericType))
        {
            return targetNumericType!.IsFloatingPoint || sourceNumericType!.IsInteger;
        }
        if (targetTypeName == Void)
            return sourceTypeName == Null;

        return false;
    }

    private static FletNumericType? FindIntegerType(int bitWidth, bool isSigned) => (bitWidth, isSigned) switch
    {
        (32, true) => Int32Type,
        (64, true) => Int64Type,
        (32, false) => UInt32Type,
        (64, false) => UInt64Type,
        _ => null
    };
}
