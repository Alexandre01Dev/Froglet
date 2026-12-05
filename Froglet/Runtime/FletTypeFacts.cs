using System.Text;

namespace Froglet.Runtime;

/// <summary>Provides canonical Froglet type names and gradual assignability rules.</summary>
public static partial class FletTypeFacts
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

    /// <summary>
    /// C's <c>long</c>, for an extern (FROGLET_SPEC.md §14.6.2): an alias, as <see cref="Byte"/> is, of <c>Int64</c>
    /// where C's <c>long</c> is 64 bits (macOS, Linux) and of <c>Int32</c> on Windows, where it is 32 bits. The width
    /// is the platform's that compiles and runs the program, so a value that needs 64 bits does not fit on Windows.
    /// </summary>
    public const string CLong = "CLong";

    /// <summary>C's <c>unsigned long</c>: <c>UInt64</c> on macOS and Linux, <c>UInt32</c> on Windows (see <see cref="CLong"/>).</summary>
    public const string CULong = "CULong";
    public const string Float = "Float";
    public const string Float32 = "Float32";
    public const string Float64 = "Float64";
    public const string Number = "Number";
    public const string Duration = "Duration";
    public const string Angle = "Angle";
    public const string Length = "Length";
    public const string LengthUnit = "LengthUnit";
    public const string String = "String";
    public const string List = "List";
    public const string Map = "Map";
    public const string Optional = "Optional";
    public const string Void = "Void";
    public const string Error = "Error";
    public const string Future = "Future";
    public const string Worker = "Worker";
    public const string WorkerChannel = "WorkerChannel";
    public const string WorkerStep = "WorkerStep";
    public const string Disposable = "Disposable";
    public const string Never = "Never";

    /// <summary>
    /// An opaque C pointer (<c>void *</c>) only a native function produces (FROGLET_SPEC.md §14.6.2). Erased to its
    /// address as an <c>Int</c> at runtime, as a newtype is to its underlying type; the checker keeps it distinct,
    /// so nothing but a <c>Pointer</c> is assignable to one and it has no literal, constructor, member or arithmetic.
    /// </summary>
    public const string Pointer = "Pointer";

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
            [CLong] = OperatingSystem.IsWindows() ? Int32Type : Int64Type,
            [CULong] = OperatingSystem.IsWindows() ? UInt32Type : UInt64Type,
            [Float] = Float64Type,
            [Float32] = Float32Type,
            [Float64] = Float64Type
        };

    /// <summary>Gets all canonical numeric representations supported by Froglet.</summary>
    public static IReadOnlyList<FletNumericType> NumericTypes { get; } =
        [Int8Type, Int16Type, Int32Type, Int64Type, UInt8Type, UInt16Type, UInt32Type, UInt64Type,
            Float32Type, Float64Type];

    // The collections of one type argument beside List (see FletTypeFacts.Collections.cs). Declared in this file, ahead
    // of BuiltInTypeNames, because static initializers run in textual order only within one file of a partial class.
    private static readonly string[] ElementCollectionNames =
        [Set, Deque, PriorityQueue, PersistentList, SortedSet, SlotMap];

    // The collections of a key and a value beside Map, under the same rule.
    private static readonly string[] KeyedCollectionNames = [PersistentMap, SortedMap];

    // The non-numeric names IsBuiltIn accepts written bare. Kept as one array, read both by IsBuiltIn and by
    // BuiltInTypeNames, so the checker and anything that lists types to a user (the language server's completion)
    // cannot disagree about which names exist. IsBuiltIn scans it linearly: fifteen ordinal comparisons, most
    // rejected on length, cost less than building any set.
    private static readonly string[] NamedBuiltInTypes =
        [Any, Null, Bool, Number, String, List, Map, Optional, Void, Error, Disposable, Duration, Angle, Length, LengthUnit,
            ReadList, ReadMap, Pointer];

    /// <summary>
    /// Gets every built-in type name a source file can write in a type position without declaring it.
    /// </summary>
    /// <remarks>
    /// The named built-ins, every name and alias of the numeric table (<c>Int</c>, <c>Byte</c> and <c>Float</c>
    /// included), and <see cref="Result"/>, which the compiler resolves through its prelude enum rather than through
    /// <see cref="IsBuiltIn"/> but which a user writes exactly like any other built-in, and <see cref="Future"/>,
    /// which A8 made writable so a signature, a field or a <c>Future.from</c> executor can name it. <c>Never</c> is
    /// absent on purpose: the checker produces it, a source file cannot name it.
    /// </remarks>
    public static IReadOnlyList<string> BuiltInTypeNames { get; } =
        [.. NamedBuiltInTypes, .. NumericTypesByName.Keys, Result, Future, .. ElementCollectionNames,
            .. KeyedCollectionNames, Worker, WorkerChannel];

    /// <summary>
    /// Gets how many type arguments a built-in generic takes when written with them, or zero for a type that
    /// takes none.
    /// </summary>
    public static int GetTypeArgumentCount(string baseTypeName) => baseTypeName switch
    {
        List or Optional or Set or Deque or PriorityQueue or PersistentList or SortedSet or SlotMap or ReadList or
            Future or Worker or WorkerChannel => 1,
        Map or Result or PersistentMap or SortedMap or ReadMap => 2,
        _ => 0
    };

    /// <summary>Returns whether a built-in type name accepts the <c>?</c> nullable suffix.</summary>
    /// <remarks><c>Null?</c>, <c>Void?</c> and <c>Optional&lt;T&gt;?</c> are invalid or redundant (FLET1235).</remarks>
    public static bool AcceptsNullableSuffix(string baseTypeName) =>
        baseTypeName is not (Null or Void or Optional);

    /// <summary>Returns whether a name identifies a built-in Froglet type.</summary>
    public static bool IsBuiltIn(string typeName)
    {
        if (TryGetOptionalValueType(typeName, out _) || IsFunctionType(typeName))
            return true;

        string nonNullableTypeName = GetNonNullableTypeName(typeName);
        return Array.IndexOf(NamedBuiltInTypes, nonNullableTypeName) >= 0 ||
            TryGetNumericType(nonNullableTypeName, out _) ||
            TryGetListElementType(nonNullableTypeName, out _) ||
            TryGetMapTypes(nonNullableTypeName, out _, out _) ||
            TryGetResultTypes(nonNullableTypeName, out _, out _) ||
            IsElementCollectionType(nonNullableTypeName) ||
            TryGetKeyedCollectionType(nonNullableTypeName, out _, out _, out _) ||
            IsFutureTypeName(nonNullableTypeName) ||
            IsSharedWorkerTypeName(nonNullableTypeName);
    }

    /// <summary>Returns whether a type explicitly permits the absence of a value.</summary>
    public static bool IsNullableType(string typeName) =>
        !IsFunctionType(typeName) && typeName.Length > 1 &&
        (typeName.EndsWith("?", StringComparison.Ordinal) || TryGetOptionalValueType(typeName, out _));

    /// <summary>Gets the value type represented by a nullable suffix or Optional view.</summary>
    public static string GetNonNullableTypeName(string typeName)
    {
        if (IsFunctionType(typeName))
            return typeName;
        if (typeName.Length > 1 && typeName.EndsWith("?", StringComparison.Ordinal))
            return typeName[..^1];
        return TryGetOptionalValueType(typeName, out string valueTypeName) ? valueTypeName : typeName;
    }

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

    /// <summary>Reads the element type from a canonical List or ReadList type name.</summary>
    public static bool TryGetListElementType(string typeName, out string elementTypeName)
    {
        const string prefix = "List<";
        const string viewPrefix = "ReadList<";
        string nonNullableTypeName = GetNonNullableTypeName(typeName);
        if (nonNullableTypeName.StartsWith(prefix, StringComparison.Ordinal) &&
            nonNullableTypeName.EndsWith('>') &&
            nonNullableTypeName.Length > prefix.Length + 1)
        {
            elementTypeName = nonNullableTypeName[prefix.Length..^1].Trim();
            return elementTypeName.Length > 0;
        }
        if (nonNullableTypeName.StartsWith(viewPrefix, StringComparison.Ordinal) &&
            nonNullableTypeName.EndsWith('>') &&
            nonNullableTypeName.Length > viewPrefix.Length + 1)
        {
            elementTypeName = nonNullableTypeName[viewPrefix.Length..^1].Trim();
            return elementTypeName.Length > 0;
        }

        elementTypeName = Any;
        return false;
    }

    /// <summary>Creates the canonical name for a typed Froglet Map.</summary>
    public static string MakeMapType(string keyTypeName, string valueTypeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyTypeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueTypeName);
        return $"{Map}<{keyTypeName}, {valueTypeName}>";
    }

    /// <summary>Returns whether a type is a raw or typed Froglet Map.</summary>
    public static bool IsMapType(string typeName) =>
        GetNonNullableTypeName(typeName) == Map || TryGetMapTypes(typeName, out _, out _);

    /// <summary>Reads the key and value types from a canonical Map or ReadMap type name.</summary>
    public static bool TryGetMapTypes(string typeName, out string keyTypeName, out string valueTypeName)
    {
        if (TryGetGenericArguments(typeName, Map, 2, out string[] arguments) ||
            TryGetGenericArguments(typeName, ReadMap, 2, out arguments))
        {
            keyTypeName = arguments[0];
            valueTypeName = arguments[1];
            return true;
        }

        keyTypeName = Any;
        valueTypeName = Any;
        return false;
    }

    /// <summary>Creates the explicit API-facing view of a nullable Froglet value.</summary>
    public static string MakeOptionalType(string valueTypeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(valueTypeName);
        return $"{Optional}<{valueTypeName}>";
    }

    /// <summary>Reads the value type from an explicit Optional type name.</summary>
    public static bool TryGetOptionalValueType(string typeName, out string valueTypeName)
    {
        if (TryGetGenericArguments(typeName, Optional, 1, out string[] arguments))
        {
            valueTypeName = arguments[0];
            return true;
        }

        valueTypeName = Any;
        return false;
    }

    /// <summary>Gets the non-generic runtime type used for native member lookup.</summary>
    public static string GetRuntimeTypeName(string typeName)
    {
        string nonNullableTypeName = GetNonNullableTypeName(typeName);
        if (TryGetResultTypes(nonNullableTypeName, out _, out _))
            return Result;
        if (IsListType(nonNullableTypeName))
            return List;
        if (IsMapType(nonNullableTypeName))
            return Map;
        if (TryGetElementCollectionType(nonNullableTypeName, out string collectionName, out _))
            return collectionName;
        if (TryGetKeyedCollectionType(nonNullableTypeName, out string keyedName, out _, out _))
            return keyedName;
        if (IsFutureTypeName(nonNullableTypeName))
            return Future;
        if (IsWorkerTypeName(nonNullableTypeName))
            return Worker;
        if (IsWorkerChannelTypeName(nonNullableTypeName))
            return WorkerChannel;
        return nonNullableTypeName;
    }

    internal static string DisplayRuntimeTypeName(string runtimeTypeName)
    {
        StringBuilder result = new(runtimeTypeName.Length);
        for (int index = 0; index < runtimeTypeName.Length; index++)
        {
            if (runtimeTypeName[index] == '\u001F')
            {
                int separator = runtimeTypeName.IndexOf('\u001E', index + 1);
                if (separator < 0)
                {
                    result.Append("<record>");
                    break;
                }
                index = separator;
                continue;
            }
            result.Append(runtimeTypeName[index]);
        }
        return result.ToString();
    }

    /// <summary>Gets the canonical runtime type name for a Froglet value.</summary>
    public static string GetTypeName(FletValue value) => value.Kind switch
    {
        FletValueKind.Null => Null,
        FletValueKind.Bool => Bool,
        FletValueKind.Integer => Int,
        FletValueKind.Float => Float,
        FletValueKind.Length => Length,
        FletValueKind.LengthUnit => LengthUnit,
        FletValueKind.String => String,
        FletValueKind.NativeObject => value.NativeTypeName,
        FletValueKind.Object => value.ObjectTypeName,
        FletValueKind.List => List,
        FletValueKind.Map => Map,
        FletValueKind.Error => Error,
        FletValueKind.Reference => "Ref",
        FletValueKind.Function => "Function",
        FletValueKind.Enum => value.AsEnum().EnumName,
        FletValueKind.Record => value.AsRecord().RecordName,
        // Unparameterised, like every generic a runtime value reports: the awaited type lives in the written
        // type, not in the value.
        FletValueKind.Future => Future,
        FletValueKind.Set => Set,
        FletValueKind.Deque => Deque,
        FletValueKind.PriorityQueue => PriorityQueue,
        FletValueKind.PersistentList => PersistentList,
        FletValueKind.PersistentMap => PersistentMap,
        FletValueKind.SortedSet => SortedSet,
        FletValueKind.SortedMap => SortedMap,
        FletValueKind.SlotMap => SlotMap,
        FletValueKind.Shared => value.AsShared().TypeName,
        _ => throw new InvalidOperationException($"Unknown Froglet value kind: {value.Kind}.")
    };

    /// <summary>
    /// The message of a failed <c>value as T</c> (FLET2012), shared by the virtual machine and typed IL so that both
    /// say the same thing: it names the type the value has at run time and the type it was cast to.
    /// </summary>
    public static string DescribeFailedCast(FletValue value, string displayTargetTypeName)
    {
        if (value.Kind == FletValueKind.Null)
            return $"Cannot cast null to '{displayTargetTypeName}'.";
        string actual = GetTypeName(value);
        string article = actual.Length > 0 && "AEIOU".Contains(actual[0]) ? "an" : "a";
        return $"Cannot cast {article} '{actual}' to '{displayTargetTypeName}'.";
    }

    /// <summary>Checks whether a runtime value satisfies a type contract.</summary>
    public static bool IsValueAssignableTo(FletValue value, string targetTypeName)
    {
        if (IsFunctionType(targetTypeName))
            return IsFunctionValueAssignableTo(value, targetTypeName);
        if (IsNullableType(targetTypeName))
        {
            return value.Kind == FletValueKind.Null ||
                IsValueAssignableTo(value, GetNonNullableTypeName(targetTypeName));
        }
        if (TryGetResultTypes(targetTypeName, out string successTypeName, out string errorTypeName))
        {
            if (value.Kind != FletValueKind.Enum || value.AsEnum().EnumName != Result ||
                value.AsEnum().Payload.Count != 1)
            {
                return false;
            }

            return value.AsEnum().VariantName switch
            {
                "Ok" => IsValueAssignableTo(value.AsEnum().Payload[0], successTypeName),
                "Err" => IsValueAssignableTo(value.AsEnum().Payload[0], errorTypeName),
                _ => false
            };
        }
        if (targetTypeName == Any)
            return value.Kind != FletValueKind.Null;
        if (targetTypeName == Number)
            return value.Kind is FletValueKind.Integer or FletValueKind.Float;
        if (targetTypeName is Duration or Angle)
            return value.Kind == FletValueKind.Float;
        if (targetTypeName == Pointer)
            return value.Kind == FletValueKind.Integer;
        if (targetTypeName == Length)
            return value.Kind == FletValueKind.Length;
        if (targetTypeName == LengthUnit)
            return value.Kind == FletValueKind.LengthUnit;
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
        if (value.Kind == FletValueKind.Record)
            return false; // Record identity needs the compiled module's definition table.
        if (IsFutureTypeName(targetTypeName))
            return value.Kind == FletValueKind.Future; // What it will carry is checked when it completes.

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
        if (TryGetResultTypes(sourceTypeName, out string sourceSuccessType, out string sourceErrorType) &&
            TryGetResultTypes(targetTypeName, out string targetSuccessType, out string targetErrorType))
        {
            return IsTypeAssignableTo(sourceSuccessType, targetSuccessType) &&
                IsTypeAssignableTo(sourceErrorType, targetErrorType);
        }
        if (TryGetReadOnlyViewAssignability(sourceTypeName, targetTypeName, IsTypeAssignableTo, out bool viewAssignable))
            return viewAssignable;
        if (IsListType(sourceTypeName) && targetTypeName == List)
            return true;
        if (sourceTypeName == List && IsListType(targetTypeName))
            return true;
        if (TryGetListElementType(sourceTypeName, out string sourceElementType) &&
            TryGetListElementType(targetTypeName, out string targetElementType))
        {
            return sourceElementType == targetElementType;
        }
        if (IsMapType(sourceTypeName) && targetTypeName == Map)
            return true;
        if (sourceTypeName == Map && IsMapType(targetTypeName))
            return true;
        if (TryGetMapTypes(sourceTypeName, out string sourceKeyType, out string sourceValueType) &&
            TryGetMapTypes(targetTypeName, out string targetKeyType, out string targetMapValueType))
        {
            return sourceKeyType == targetKeyType && sourceValueType == targetMapValueType;
        }
        if (TryGetElementCollectionAssignability(sourceTypeName, targetTypeName, out bool collectionAssignable))
            return collectionAssignable;
        if (TryGetFutureAssignability(sourceTypeName, targetTypeName, out bool futureAssignable))
            return futureAssignable;
        if (TryGetWorkerAssignability(sourceTypeName, targetTypeName, out bool workerAssignable))
            return workerAssignable;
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

    private static bool TryGetGenericArguments(
        string typeName,
        string genericTypeName,
        int expectedCount,
        out string[] arguments)
    {
        string nonNullableTypeName = typeName.EndsWith("?", StringComparison.Ordinal)
            ? typeName[..^1]
            : typeName;
        // Matched without building the prefix. Concatenating `genericTypeName + "<"` allocated a string on
        // every call, before a test that fails for every ordinary type name — and this runs once per field of
        // every record construction, per enum payload and per argument contract check.
        int contentStart = genericTypeName.Length + 1;
        if (nonNullableTypeName.Length <= contentStart ||
            !nonNullableTypeName.EndsWith('>') ||
            !nonNullableTypeName.StartsWith(genericTypeName, StringComparison.Ordinal) ||
            nonNullableTypeName[genericTypeName.Length] != '<')
        {
            arguments = [];
            return false;
        }

        string contents = nonNullableTypeName[contentStart..^1];
        List<string> parsed = [];
        int depth = 0;
        int argumentStart = 0;
        for (int index = 0; index < contents.Length; index++)
        {
            switch (contents[index])
            {
                case '<':
                case '(':
                    depth++;
                    break;
                case '>':
                case ')':
                    depth--;
                    if (depth < 0)
                    {
                        arguments = [];
                        return false;
                    }
                    break;
                case ',' when depth == 0:
                    parsed.Add(contents[argumentStart..index].Trim());
                    argumentStart = index + 1;
                    break;
            }
        }

        if (depth != 0)
        {
            arguments = [];
            return false;
        }
        parsed.Add(contents[argumentStart..].Trim());
        if (parsed.Count != expectedCount || parsed.Any(string.IsNullOrWhiteSpace))
        {
            arguments = [];
            return false;
        }

        arguments = parsed.ToArray();
        return true;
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
