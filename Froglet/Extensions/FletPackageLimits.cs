using Froglet.Syntax;

namespace Froglet.Extensions;

/// <summary>
/// The hard limits every <c>froglet-package.json</c> obeys. A package is data written by someone else: these bounds
/// make reading it, activating it and lowering the code that uses it take time and memory proportional to the
/// package and the source, never more, so a recursive or exploding package cannot freeze the compiler, the language
/// server or the playground. Each limit has one diagnostic code (see <see cref="FletPackageCodes"/>), and
/// <c>Examples/Froglet/packages/froglet-package.schema.json</c> states the same numbers.
/// </summary>
public static class FletPackageLimits
{
    /// <summary>Largest package document, in bytes (UTF-8, byte-order mark included): 256 KB.</summary>
    public const int MaxFileBytes = 256 * 1024;

    /// <summary>Deepest nesting of JSON objects and arrays in a package document.</summary>
    public const int MaxJsonDepth = 32;

    /// <summary>Deepest nesting of <c>optional</c>, <c>repeat</c> and <c>choice</c> pattern elements.</summary>
    public const int MaxPatternNesting = 4;

    /// <summary>Deepest nesting of expression templates (<c>call</c> arguments, <c>binary</c> operands).</summary>
    public const int MaxExpressionNesting = 8;

    public const int MaxFeatures = 32;

    /// <summary>Syntaxes of the whole package, every feature together.</summary>
    public const int MaxSyntaxes = 128;

    /// <summary>Annotations of the whole package, every feature together.</summary>
    public const int MaxAnnotations = 128;

    /// <summary>Pattern elements of one syntax, nested elements included.</summary>
    public const int MaxPatternElements = 64;

    /// <summary>Most iterations a <c>repeat</c> pattern element may declare.</summary>
    public const int MaxRepeatCount = 256;

    /// <summary>Declarations one syntax lowers to.</summary>
    public const int MaxLoweringDeclarations = 16;

    /// <summary>Generated fields of one declaration.</summary>
    public const int MaxFields = 64;

    /// <summary>Handler references of one declaration.</summary>
    public const int MaxHandlers = 8;

    /// <summary>Parameters of one annotation; arguments of one <c>call</c> expression template.</summary>
    public const int MaxParameters = 32;

    /// <summary>Entries of one <c>metadata</c> object.</summary>
    public const int MaxMetadataEntries = 32;

    public const int MaxDependencies = 64;

    /// <summary>Entries of <c>requiredModules</c>, <c>incompatibleFeatures</c>, <c>permissions</c>, <c>interfaces</c>.</summary>
    public const int MaxNameListEntries = 64;

    /// <summary>Longest id or name (package, feature, syntax, handler, module).</summary>
    public const int MaxNameLength = 128;

    /// <summary>Longest identifier (keyword, capture, annotation, parameter, metadata key).</summary>
    public const int MaxIdentifierLength = 64;

    /// <summary>Longest <c>template</c> or <c>stringTemplate</c> text.</summary>
    public const int MaxTemplateLength = 256;

    /// <summary>Longest free text (<c>documentation</c>, <c>snippet</c>, metadata values, string defaults).</summary>
    public const int MaxTextLength = 8 * 1024;

    /// <summary>Longest name or type a template may produce once its captures are substituted.</summary>
    public const int MaxGeneratedNameLength = 1024;

    /// <summary>Longest string literal a <c>stringTemplate</c> may produce once its captures are substituted.</summary>
    public const int MaxGeneratedStringLength = 64 * 1024;

    /// <summary>Deepest nesting of extension constructs inside one another, in the source and in lowering.</summary>
    public const int MaxExpansionDepth = 16;

    /// <summary>
    /// The lowering budget of one module: every node lowering visits inside an extension expansion, every
    /// declaration it produces and every 64 characters of generated text cost one unit. A module may spend
    /// <see cref="BaseExpansionBudget"/> units plus <see cref="ExpansionBudgetPerSourceCharacter"/> per character of
    /// its source, so a legitimate expansion (proportional to the source) always fits and a duplicating one (each
    /// level copying its capture several times) stops with FLET1746 long before it costs seconds.
    /// </summary>
    public const int BaseExpansionBudget = 100_000;

    /// <inheritdoc cref="BaseExpansionBudget"/>
    public const int ExpansionBudgetPerSourceCharacter = 16;

    /// <summary>The expansion budget of a module whose source has <paramref name="sourceLength"/> characters.</summary>
    public static long ExpansionBudgetFor(int sourceLength) =>
        BaseExpansionBudget + (long)ExpansionBudgetPerSourceCharacter * Math.Max(0, sourceLength);
}

/// <summary>The diagnostic codes of the package rules, with what each one means.</summary>
public static class FletPackageCodes
{
    /// <summary>The package document is larger than <see cref="FletPackageLimits.MaxFileBytes"/>.</summary>
    public const string FileTooLarge = "FLET1740";

    /// <summary>JSON, pattern or expression-template nesting is deeper than its limit.</summary>
    public const string TooDeep = "FLET1741";

    /// <summary>A list, a string or an id is longer than its limit.</summary>
    public const string TooMany = "FLET1742";

    /// <summary>An id, a name or an identifier uses characters outside its strict alphabet.</summary>
    public const string InvalidIdentifier = "FLET1743";

    /// <summary>A package redefines or shadows a core Froglet keyword or the built-in <c>@allow</c>.</summary>
    public const string CoreKeyword = "FLET1744";

    /// <summary>Two packages claim the same syntax keyword or annotation name.</summary>
    public const string ClaimConflict = "FLET1745";

    /// <summary>Lowering a module spent its expansion budget, or generated a name or string that is too long.</summary>
    public const string ExpansionBudget = "FLET1746";

    /// <summary>A <c>froglet</c> lowering the project did not allow (<c>lowering-code</c>).</summary>
    public const string LoweringCodeRefused = "FLET1750";

    /// <summary>A <c>froglet</c> lowering failed: it did not compile without capabilities, ran past a budget, or failed.</summary>
    public const string LoweringCodeFailed = "FLET1751";

    /// <summary>A <c>froglet</c> lowering reported an error in the construct it read (<c>!line:column: message</c>).</summary>
    public const string LoweringCodeReported = "FLET1752";
}

/// <summary>
/// The words a package may never take: every keyword of the Froglet lexer, every contextual word the parser reads by
/// its text, and the names of the built-in annotations. A syntax starting with one of them, or an annotation named
/// like one, would redefine or shadow the language itself (FLET1744).
/// </summary>
public static class FletCoreKeywords
{
    /// <summary>Words the parser recognises by their text rather than as lexer keywords.</summary>
    private static readonly HashSet<string> Contextual = new(StringComparer.Ordinal)
    {
        "async", "await", "extern", "match", "record", "step", "strict", "type", "with",
        // Words of the project manifest and the interface files, and words the language reserves.
        "native", "module", "package", "feature", "new", "let", "yield", "case", "default", "switch", "do",
    };

    /// <summary>Annotations the compiler itself understands.</summary>
    private static readonly HashSet<string> BuiltInAnnotations = new(StringComparer.Ordinal) { "allow", "symbol", "platform" };

    /// <summary>True when <paramref name="word"/> is a Froglet keyword, lexer or contextual.</summary>
    public static bool IsKeyword(string word) =>
        SyntaxFacts.GetKeywordKind(word) != SyntaxKind.IdentifierToken || Contextual.Contains(word);

    /// <summary>True when an annotation may not be named <paramref name="name"/>.</summary>
    public static bool IsReservedAnnotation(string name) => BuiltInAnnotations.Contains(name) || IsKeyword(name);
}

/// <summary>The strict alphabets of package ids, names and identifiers.</summary>
public static class FletPackageNames
{
    /// <summary>
    /// A package id, dependency id or syntax id: <c>[a-z0-9._-]+</c>, starting and ending with a letter or digit, without
    /// <c>..</c>, at most <see cref="FletPackageLimits.MaxNameLength"/> characters. ASCII only, so no two ids look alike.
    /// </summary>
    public static bool IsStrictName(string value)
    {
        if (value.Length is 0 or > FletPackageLimits.MaxNameLength)
            return false;
        if (!IsLowerAlphanumeric(value[0]) || !IsLowerAlphanumeric(value[^1]) || value.Contains("..", StringComparison.Ordinal))
            return false;
        foreach (char character in value)
        {
            if (!IsLowerAlphanumeric(character) && character is not ('.' or '_' or '-'))
                return false;
        }
        return true;
    }

    /// <summary>
    /// A feature name: a strict name that is also a dotted name of at least two segments, each a lower-case ASCII
    /// identifier, because <c>use vendor.feature;</c> and the manifest's <c>feature</c> line must be able to name it.
    /// </summary>
    public static bool IsFeatureName(string value) =>
        IsStrictName(value) && value.Contains('.') && IsLowerQualifiedName(value);

    /// <summary>A module name (<c>requiredModules</c>): dotted lower-case ASCII identifiers.</summary>
    public static bool IsModuleName(string value) =>
        value.Length is > 0 and <= FletPackageLimits.MaxNameLength && IsLowerQualifiedName(value);

    /// <summary>
    /// A lowering handler id: ASCII letters, digits, <c>.</c>, <c>_</c> and <c>-</c>, starting and ending with a letter
    /// or digit. Handler ids name C# code a host registered (<c>froglet.lowering.lazyInstance</c>), so they keep their
    /// case; they are matched exactly.
    /// </summary>
    public static bool IsHandlerId(string value)
    {
        if (value.Length is 0 or > FletPackageLimits.MaxNameLength)
            return false;
        if (!char.IsAsciiLetterOrDigit(value[0]) || !char.IsAsciiLetterOrDigit(value[^1]) ||
            value.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }
        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-'))
                return false;
        }
        return true;
    }

    /// <summary>A source identifier (keyword, capture, annotation, parameter): <c>[A-Za-z_][A-Za-z0-9_]*</c>.</summary>
    public static bool IsIdentifier(string value)
    {
        if (value.Length is 0 or > FletPackageLimits.MaxIdentifierLength)
            return false;
        if (!char.IsAsciiLetter(value[0]) && value[0] != '_')
            return false;
        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
                return false;
        }
        return true;
    }

    /// <summary>A metadata key: ASCII letters, digits, <c>.</c>, <c>_</c> and <c>-</c>.</summary>
    public static bool IsMetadataKey(string value)
    {
        if (value.Length is 0 or > FletPackageLimits.MaxIdentifierLength)
            return false;
        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-'))
                return false;
        }
        return true;
    }

    /// <summary>Punctuation a pattern may match: one to three ASCII symbols, never a letter, digit or space.</summary>
    public static bool IsPunctuation(string value)
    {
        if (value.Length is 0 or > 3)
            return false;
        foreach (char character in value)
        {
            if (character is < '!' or > '~' || char.IsAsciiLetterOrDigit(character) || character is '_' or '"' or '\'')
                return false;
        }
        return true;
    }

    /// <summary>
    /// A name or type template: identifier characters, <c>?</c>, <c>.</c>, <c>&lt;</c>, <c>&gt;</c>, <c>,</c> and
    /// <c>{capture}</c> placeholders.
    /// </summary>
    public static bool IsNameTemplate(string value)
    {
        if (value.Length is 0 or > FletPackageLimits.MaxTemplateLength)
            return false;
        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '?' or '.' or '<' or '>' or ',' or ' ' or '{' or '}'))
                return false;
        }
        return true;
    }

    private static bool IsLowerQualifiedName(string value)
    {
        foreach (string segment in value.Split('.'))
        {
            if (segment.Length == 0 || !(char.IsAsciiLetterLower(segment[0]) || segment[0] == '_'))
                return false;
            foreach (char character in segment)
            {
                if (!IsLowerAlphanumeric(character) && character != '_')
                    return false;
            }
        }
        return true;
    }

    private static bool IsLowerAlphanumeric(char character) => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character);
}
