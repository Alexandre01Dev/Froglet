using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Hosting;

namespace Froglet.Compilation.Foreign;

/// <summary>
/// The languages an <c>extern</c> may bind besides C (FROGLET_SPEC.md §15.4.15): Kotlin (or Java) on android, through
/// JNI, and Swift on the apple systems, through a shim exported to the C ABI. The library string names the language
/// and where the function lives — <c>extern "kotlin:com.example.Haptics" fun vibrate(ms: Int32): Bool</c> calls the
/// static method <c>vibrate</c> of the class <c>com.example.Haptics</c>; <c>extern "swift:Haptics" fun …</c> the
/// static function of the Swift type <c>Haptics</c> — and Froglet generates the glue (<see cref="FletForeignBindings"/>),
/// so the author of a pack never writes JNI nor a C shim. On the jvm target (FROGLET_SPEC.md §15.4.16),
/// <c>extern "java:java.lang.Math" fun max(a: Int, b: Int): Int</c> calls the static method of a Java class directly:
/// Tools/FletJvm compiles the call to an <c>invokestatic</c> whose descriptor the Froglet types give (<see cref="JniSignature"/>),
/// with no glue at all.
/// </summary>
/// <example>
/// <code>
/// FletForeignLanguages.TryParse("kotlin:dev.example.Haptics", out string language, out string owner)
///     // true; language "kotlin", owner "dev.example.Haptics"
/// FletForeignLanguages.GlueSymbol("kotlin", "dev.example.Haptics", "vibrate")  // "fletkt_dev_example_Haptics_vibrate"
/// FletForeignLanguages.GlueSymbol("swift", "Haptics", "vibrate")               // "fletsw_Haptics_vibrate"
/// FletForeignLanguages.JniSignature(FletExternScalar.Int32)                    // "I", as in "(I)Z"
/// </code>
/// </example>
public static class FletForeignLanguages
{
    /// <summary>Kotlin or Java on android, through JNI.</summary>
    public const string Kotlin = "kotlin";

    /// <summary>Swift on macos and ios, through a shim exported to the C ABI.</summary>
    public const string Swift = "swift";

    /// <summary>Java on the jvm target: a static method called by the program's own class files.</summary>
    public const string Java = "java";

    /// <summary>The run-time error of a Kotlin exception or a Swift error, or of a string that is not UTF-8.</summary>
    public const string FailureCode = "FLET3106";

    private static readonly Regex KotlinClass = new(
        @"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_$]*)*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex SwiftType = new(
        @"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>
    /// The foreign language a library string names (<c>kotlin:…</c>, <c>swift:…</c>) and the class or type after the
    /// colon; false for a C library.
    /// </summary>
    public static bool TryParse(string? library, out string language, out string owner)
    {
        language = string.Empty;
        owner = string.Empty;
        if (library is null)
            return false;
        int colon = library.IndexOf(':');
        if (colon <= 0)
            return false;
        string prefix = library[..colon];
        if (prefix is not (Kotlin or Swift or Java))
            return false;
        language = prefix;
        owner = library[(colon + 1)..];
        return true;
    }

    /// <summary>Whether <paramref name="owner"/> is a class (Kotlin) or a type (Swift) name the glue can reach.</summary>
    public static bool IsValidOwner(string language, string owner) =>
        owner.Length is > 0 and <= 256 && (language == Swift ? SwiftType : KotlinClass).IsMatch(owner);

    /// <summary>The language's name in a message: Kotlin, Swift, Java.</summary>
    public static string DisplayName(string language) => language switch
    {
        Kotlin => "Kotlin",
        Swift => "Swift",
        _ => "Java",
    };

    /// <summary>The annotation that puts a declaration in the language's program: @platform(android), @target(jvm)…</summary>
    public static string PlacementAnnotation(string language) => language switch
    {
        Kotlin => "@platform(android)",
        Swift => "@platform(" + FletPlatforms.Apple + ")",
        _ => "@target(jvm)",
    };

    /// <summary>
    /// Why <paramref name="descriptor"/> cannot be the method an extern of these types calls, or null when it can: one
    /// letter per parameter, each of a type the Froglet one converts to (an Int to J, I, S or B; a Float to D or F; a
    /// Bool to Z; a String to Ljava/lang/String;), and a result Froglet's converts from (V for Void).
    /// </summary>
    public static string? CheckJavaDescriptor(string descriptor, IReadOnlyList<FletExternType> parameters, FletExternType result)
    {
        if (!TrySplitJavaDescriptor(descriptor, out List<string> arguments, out string returned))
            return "not a JVM method descriptor such as (JI)J or (Ljava/lang/String;)Z.";
        if (arguments.Count != parameters.Count)
            return $"the descriptor takes {arguments.Count} argument(s), the extern {parameters.Count}.";
        for (int index = 0; index < arguments.Count; index++)
        {
            if (!JavaLetterFits(arguments[index], parameters[index].Scalar))
                return $"argument {index + 1} is {arguments[index]}, which a {parameters[index].Scalar} does not convert to.";
        }
        return JavaLetterFits(returned, result.Scalar)
            ? null
            : $"the result is {returned}, which does not convert to {result.Scalar}.";
    }

    /// <summary>A descriptor as letters, digits and underscores, for a symbol: <c>(JJ)J</c> is <c>JJ_J</c>.</summary>
    public static string MangleDescriptor(string descriptor) =>
        new(descriptor.Replace("Ljava/lang/String;", "T", StringComparison.Ordinal).Replace(")", "_", StringComparison.Ordinal)
            .Where(character => char.IsAsciiLetterOrDigit(character) || character == '_').ToArray());

    /// <summary>The argument types and the result type of a JVM method descriptor of the types Java externs carry.</summary>
    public static bool TrySplitJavaDescriptor(string descriptor, out List<string> arguments, out string result)
    {
        arguments = [];
        result = string.Empty;
        if (descriptor.Length < 3 || descriptor[0] != '(')
            return false;
        int index = 1;
        while (index < descriptor.Length && descriptor[index] != ')')
        {
            if (descriptor.AsSpan(index).StartsWith("Ljava/lang/String;"))
            {
                arguments.Add("Ljava/lang/String;");
                index += "Ljava/lang/String;".Length;
            }
            else if ("JISBDFZ".Contains(descriptor[index]))
                arguments.Add(descriptor[index++].ToString());
            else
                return false;
        }
        if (index >= descriptor.Length)
            return false;
        result = descriptor[(index + 1)..];
        return result is "J" or "I" or "S" or "B" or "D" or "F" or "Z" or "V" or "Ljava/lang/String;";
    }

    private static bool JavaLetterFits(string letter, FletExternScalar scalar) => letter switch
    {
        "J" or "I" or "S" or "B" => scalar is FletExternScalar.Int64 or FletExternScalar.Int32,
        "D" or "F" => scalar is FletExternScalar.Float64 or FletExternScalar.Float32,
        "Z" => scalar == FletExternScalar.Bool,
        "V" => scalar == FletExternScalar.Void,
        _ => scalar == FletExternScalar.String,
    };

    /// <summary>
    /// The JVM method descriptor of a Java extern: <c>(JJ)J</c> for <c>(a: Int, b: Int): Int</c>,
    /// <c>(Ljava/lang/String;)I</c> for <c>(s: String): Int32</c>.
    /// </summary>
    public static string JavaDescriptor(IEnumerable<FletExternType> parameters, FletExternType result) =>
        "(" + string.Concat(parameters.Select(parameter => JniSignature(parameter.Scalar))) + ")" + JniSignature(result.Scalar);

    /// <summary>The platforms whose programs may call the language: android for Kotlin, macos and ios for Swift.</summary>
    public static FletPlatformSet PlatformsOf(string language) => language switch
    {
        Kotlin => FletPlatformSet.Of("android"),
        Java => FletPlatforms.ExpandTarget(FletPlatforms.Jvm),
        _ => FletPlatforms.Expand(FletPlatforms.Apple),
    };

    /// <summary>
    /// The C symbol of the glue function for <paramref name="name"/> of <paramref name="owner"/>:
    /// <c>fletkt_com_example_Haptics_vibrate</c>, <c>fletsw_Haptics_vibrate</c>.
    /// </summary>
    public static string GlueSymbol(string language, string owner, string name) =>
        (language switch { Kotlin => "fletkt_", Java => "fletjv_", _ => "fletsw_" }) + owner.Replace('.', '_').Replace('$', '_') + "_" + name;

    /// <summary>
    /// Whether a type crosses to Kotlin or Swift: Bool, the Int and Float types, String; anything else is refused
    /// (FLET1858) until byte buffers, handles and callbacks are added.
    /// </summary>
    public static bool Crosses(FletExternType type, bool asResult) =>
        !type.IsList && !type.IsRecord && !type.IsReference && !type.IsNullable &&
        type.Scalar switch
        {
            FletExternScalar.Bool or FletExternScalar.Int32 or FletExternScalar.Int64 or FletExternScalar.Float32 or
                FletExternScalar.Float64 or FletExternScalar.String => true,
            FletExternScalar.Void => asResult,
            _ => false
        };

    /// <summary>The JNI signature letter of a type: <c>Z I J F D V</c>, <c>Ljava/lang/String;</c>.</summary>
    public static string JniSignature(FletExternScalar scalar) => scalar switch
    {
        FletExternScalar.Bool => "Z",
        FletExternScalar.Int32 => "I",
        FletExternScalar.Int64 => "J",
        FletExternScalar.Float32 => "F",
        FletExternScalar.Float64 => "D",
        FletExternScalar.String => "Ljava/lang/String;",
        FletExternScalar.Void => "V",
        _ => throw new ArgumentOutOfRangeException(nameof(scalar))
    };

    /// <summary>The JNI C type of a value: <c>jboolean jint jlong jfloat jdouble jstring</c>.</summary>
    public static string JniType(FletExternScalar scalar) => scalar switch
    {
        FletExternScalar.Bool => "jboolean",
        FletExternScalar.Int32 => "jint",
        FletExternScalar.Int64 => "jlong",
        FletExternScalar.Float32 => "jfloat",
        FletExternScalar.Float64 => "jdouble",
        FletExternScalar.String => "jstring",
        FletExternScalar.Void => "void",
        _ => throw new ArgumentOutOfRangeException(nameof(scalar))
    };

    /// <summary>The Kotlin type of a value: <c>Boolean Int Long Float Double String Unit</c>.</summary>
    public static string KotlinType(FletExternScalar scalar) => scalar switch
    {
        FletExternScalar.Bool => "Boolean",
        FletExternScalar.Int32 => "Int",
        FletExternScalar.Int64 => "Long",
        FletExternScalar.Float32 => "Float",
        FletExternScalar.Float64 => "Double",
        FletExternScalar.String => "String",
        FletExternScalar.Void => "Unit",
        _ => throw new ArgumentOutOfRangeException(nameof(scalar))
    };

    /// <summary>The Java type of a value: <c>boolean int long float double String void</c>.</summary>
    public static string JavaType(FletExternScalar scalar) => scalar switch
    {
        FletExternScalar.Bool => "boolean",
        FletExternScalar.Int32 => "int",
        FletExternScalar.Int64 => "long",
        FletExternScalar.Float32 => "float",
        FletExternScalar.Float64 => "double",
        FletExternScalar.String => "String",
        FletExternScalar.Void => "void",
        _ => throw new ArgumentOutOfRangeException(nameof(scalar))
    };

    /// <summary>The Swift type of a value: <c>Bool Int32 Int64 Float Double String Void</c>.</summary>
    public static string SwiftTypeName(FletExternScalar scalar) => scalar switch
    {
        FletExternScalar.Bool => "Bool",
        FletExternScalar.Int32 => "Int32",
        FletExternScalar.Int64 => "Int64",
        FletExternScalar.Float32 => "Float",
        FletExternScalar.Float64 => "Double",
        FletExternScalar.String => "String",
        FletExternScalar.Void => "Void",
        _ => throw new ArgumentOutOfRangeException(nameof(scalar))
    };

    /// <summary>The C type of a value at the glue's boundary: <c>bool int32_t int64_t float double</c>, strings UTF-8.</summary>
    public static string CType(FletExternScalar scalar, bool asResult) => scalar switch
    {
        FletExternScalar.Bool => "bool",
        FletExternScalar.Int32 => "int32_t",
        FletExternScalar.Int64 => "int64_t",
        FletExternScalar.Float32 => "float",
        FletExternScalar.Float64 => "double",
        FletExternScalar.String => asResult ? "char *" : "const char *",
        FletExternScalar.Void => "void",
        _ => throw new ArgumentOutOfRangeException(nameof(scalar))
    };
}
