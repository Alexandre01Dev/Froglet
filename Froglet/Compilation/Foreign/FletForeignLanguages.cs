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
/// so the author of a pack never writes JNI nor a C shim.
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
        if (prefix is not (Kotlin or Swift))
            return false;
        language = prefix;
        owner = library[(colon + 1)..];
        return true;
    }

    /// <summary>Whether <paramref name="owner"/> is a class (Kotlin) or a type (Swift) name the glue can reach.</summary>
    public static bool IsValidOwner(string language, string owner) =>
        owner.Length is > 0 and <= 256 && (language == Kotlin ? KotlinClass : SwiftType).IsMatch(owner);

    /// <summary>The platforms whose programs may call the language: android for Kotlin, macos and ios for Swift.</summary>
    public static FletPlatformSet PlatformsOf(string language) =>
        language == Kotlin ? FletPlatformSet.Of("android") : FletPlatforms.Expand(FletPlatforms.Apple);

    /// <summary>
    /// The C symbol of the glue function for <paramref name="name"/> of <paramref name="owner"/>:
    /// <c>fletkt_com_example_Haptics_vibrate</c>, <c>fletsw_Haptics_vibrate</c>.
    /// </summary>
    public static string GlueSymbol(string language, string owner, string name) =>
        (language == Kotlin ? "fletkt_" : "fletsw_") + owner.Replace('.', '_').Replace('$', '_') + "_" + name;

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
