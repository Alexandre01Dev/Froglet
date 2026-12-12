using System.Text;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Syntax;
using Froglet.Text;
using LilyFrame.Style.Moss;

namespace Froglet.Moss;

/// <summary>
/// <c>include "styles/app.moss" as s;</c> (LILYFRAME_FLETX_MOSS_PLAN.md §3.1, §3.2): a MOSS file as a Froglet
/// module whose styles are typed functions returning std.ui's <c>Style</c>.
/// </summary>
/// <example>
/// <code>
/// // app.moss:  style item { padding: 4px 8px  variant selected { font-weight: 600 }  variant size: small | default medium | large { … } }
/// // app.fletx: include "app.moss" as s;
/// //            &lt;span class={s.item(selected: true, size: ItemSize.large)}&gt;…&lt;/span&gt;
/// // The class attribute is the style's atomic classes ("lf-94f6… lf-ba09… …"), and app.css is written beside the page.
/// // s.item(chosen: true) or ItemSize.huge does not compile.
/// </code>
/// Run by a test: Examples/Froglet/fletx/styles.
/// </example>
/// <remarks>
/// <para>
/// A style is a function: <c>s.card</c> (or <c>s.card()</c>) is the style, and a style with variants takes them as
/// named arguments, <c>s.item(selected: true, size: ItemSize.small)</c>. A yes/no variant is a <c>Bool</c> (false
/// when left out); a choice is an enum named after the style and the variant (<c>ItemSize</c>), null when left out,
/// which takes the choice's default. A name or a value that does not exist is a compile error, as for any call.
/// </para>
/// <para>
/// The value is the class names LilyFrame's emitter gives each part, joined in the order the three cascade layers
/// are declared (base, variants, combinations), so that no class is ever concatenated by hand. The tokens are
/// <c>s.tokens.colorText</c>, a record of their resolved CSS text. The CSS itself is the build's to write
/// (<see cref="FletSourceModuleResult.StyleSheet"/>).
/// </para>
/// </remarks>
public sealed class MossSourceModuleProvider : IFletSourceModuleProvider
{
    /// <summary>
    /// Where the page base applies in a sheet without a <c>page { }</c> section: as the sheet says (<c>page scoped</c>),
    /// or scoped or global whatever it says (frog's <c>--page-reset</c>).
    /// </summary>
    public MossPageReset PageReset { get; init; } = MossPageReset.AsTheSheetSays;

    /// <summary>
    /// Classes named by where a declaration is written, not by its value (frog's <c>--moss-classes stable</c>): an
    /// edited value changes the CSS alone. False, the default: atomic classes, identical declarations shared. Only
    /// with a LilyFrame that has them (<see cref="SupportsStableClassNames"/>).
    /// </summary>
    public bool StableClassNames { get; init; }

    /// <summary>Whether the LilyFrame this was built with names classes stably (its <c>MossClassNames</c>).</summary>
    public static bool SupportsStableClassNames =>
#if LILYFRAME_MOSS_CLASS_NAMES
        true;
#else
        false;
#endif

    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".moss"];

    /// <inheritdoc />
    public FletSourceModuleResult Load(FletSourceModuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
#if LILYFRAME_MOSS_CLASS_NAMES
        MossModuleDescription description = MossModuleDescriber.Describe(request.Text, request.FilePath,
            CssTokenExports.Default, StableClassNames ? MossClassNames.Stable : MossClassNames.Atomic);
#else
        MossModuleDescription description = MossModuleDescriber.Describe(request.Text, request.FilePath);
#endif
        if (!description.IsSuccess)
        {
            List<FletProviderDiagnostic> errors = description.Diagnostics
                .Where(diagnostic => diagnostic.IsError)
                .Select(diagnostic => new FletProviderDiagnostic(
                    diagnostic.Code,
                    diagnostic.Help is null ? diagnostic.Message : diagnostic.Message + " " + diagnostic.Help,
                    new TextSpan(diagnostic.Start, diagnostic.Length)))
                .ToList();
            if (errors.Count == 0)
                errors.Add(new FletProviderDiagnostic("FLET1286", "The MOSS file could not be compiled.", new TextSpan(0, 0)));
            return FletSourceModuleResult.Failure(errors);
        }

        List<FletProviderDiagnostic> problems = [];
        string source = Generate(description, problems);
        return problems.Count > 0
            ? FletSourceModuleResult.Failure(problems)
            : FletSourceModuleResult.SuccessSource(source, HasPageSection(request.Text) ? description.Css : PageReset switch
                {
                    MossPageReset.Scoped => description.ScopedFullCss,
                    MossPageReset.Global => description.GlobalFullCss,
                    _ => description.FullCss,
                }, isStyleModule: true);
    }

    /// <summary>The Froglet module a described MOSS file is; a name that cannot be a Froglet name is a problem.</summary>
    public static string Generate(MossModuleDescription description, List<FletProviderDiagnostic> problems)
    {
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(problems);
        StringBuilder code = new();
        code.Append("import std.ui.{Style};\n\n");
        HashSet<string> names = new(StringComparer.Ordinal) { "tokens", "Tokens", "Style" };

        string Name(string moss, bool type, string what)
        {
            string name = Identifier(moss, type);
            if (name.Length == 0 || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.IdentifierToken)
            {
                problems.Add(new FletProviderDiagnostic("FLET1283",
                    $"The {what} '{moss}' cannot be named in Froglet ('{name}' is not a name): rename it.", new TextSpan(0, 0)));
            }
            return name;
        }

        foreach (MossStyleDescription style in description.Styles)
        {
            string function = Name(style.Name, type: false, "style");
            if (!names.Add(function))
            {
                problems.Add(new FletProviderDiagnostic("FLET1283",
                    $"Two styles are named '{function}' in Froglet ('{style.Name}' is one): rename one.", new TextSpan(0, 0)));
                continue;
            }

            // One enum per choice, named after the style and the variant.
            Dictionary<string, string> enums = new(StringComparer.Ordinal);
            foreach (MossVariantDescription variant in style.Variants.Where(variant => variant.Kind == MossVariantKind.Choice))
            {
                string enumName = Name(style.Name, type: true, "style") + Name(variant.Name, type: true, "variant");
                if (!names.Add(enumName))
                {
                    problems.Add(new FletProviderDiagnostic("FLET1283",
                        $"The variant '{variant.Name}' of '{style.Name}' is '{enumName}' in Froglet, a name already taken: rename it.",
                        new TextSpan(0, 0)));
                }
                enums[variant.Name] = enumName;
                code.Append("export enum ").Append(enumName).Append(" { ")
                    .AppendJoin(", ", variant.Options.Select(option => Name(option.Name, type: false, "option")))
                    .Append(" }\n");
            }

            code.Append("export fun ").Append(function).Append('(');
            code.AppendJoin(", ", style.Variants.Select(variant => variant.Kind == MossVariantKind.Toggle
                ? Name(variant.Name, type: false, "variant") + ": Bool = false"
                : Name(variant.Name, type: false, "variant") + ": " + enums[variant.Name] + "? = null"));
            code.Append("): Style {\n");
            if (style.Variants.IsEmpty && style.Combinations.IsEmpty)
            {
                code.Append("    return Style(").Append(Quote(string.Join(' ', style.BaseClasses))).Append(");\n}\n\n");
                continue;
            }

            code.Append("    var classes = ").Append(Quote(string.Join(' ', style.BaseClasses))).Append(";\n");
            foreach (MossVariantDescription variant in style.Variants)
            {
                string parameter = Name(variant.Name, type: false, "variant");
                if (variant.Kind == MossVariantKind.Toggle)
                {
                    Add(code, parameter, variant.Classes);
                    continue;
                }
                // The choice in a variable of its own: the default when the argument is left out.
                string chosen = "chosen" + Name(variant.Name, type: true, "variant");
                string enumName = enums[variant.Name];
                string fallback = variant.DefaultOption ?? variant.Options[0].Name;
                code.Append("    var ").Append(chosen).Append(": ").Append(enumName).Append(" = ").Append(enumName).Append('.')
                    .Append(Name(fallback, type: false, "option")).Append(";\n");
                code.Append("    if (").Append(parameter).Append(" != null) {\n        const given: ").Append(enumName)
                    .Append(" = ").Append(parameter).Append(";\n        ").Append(chosen).Append(" = given;\n    }\n");
                foreach (MossVariantOptionDescription option in variant.Options)
                    Add(code, chosen + " == " + enumName + "." + Name(option.Name, type: false, "option"), option.Classes);
            }
            foreach (MossCombinationDescription combination in style.Combinations)
            {
                // (A `when` whose terms are all an ancestor's, `when in pane(focused)`, has no term of the style's own:
                // its classes are always given, and the page's ancestor decides.)
                if (combination.Terms.IsEmpty)
                {
                    Add(code, "true", combination.Classes);
                    continue;
                }
                string condition = string.Join(" && ", combination.Terms.Select(term =>
                {
                    MossVariantDescription? variant = style.FindVariant(term.Variant);
                    string test = term.Option is null || variant is null || variant.Kind == MossVariantKind.Toggle
                        ? Name(term.Variant, type: false, "variant")
                        : "chosen" + Name(term.Variant, type: true, "variant") + " == " + enums[term.Variant] + "." +
                          Name(term.Option, type: false, "option");
                    return term.Negated ? "!(" + test + ")" : test;
                }));
                Add(code, condition, combination.Classes);
            }
            code.Append("    return Style(classes);\n}\n\n");
        }

        if (!description.Tokens.IsEmpty)
        {
            HashSet<string> fields = new(StringComparer.Ordinal);
            List<(string Field, string Value)> tokens = [];
            foreach (MossTokenDescription token in description.Tokens)
            {
                string field = Name(token.Name, type: false, "token");
                if (fields.Add(field))
                    tokens.Add((field, token.CssText));
                else
                    problems.Add(new FletProviderDiagnostic("FLET1283",
                        $"Two tokens are named '{field}' in Froglet ('{token.Name}' is one): rename one.", new TextSpan(0, 0)));
            }
            code.Append("export record Tokens { ").AppendJoin(", ", tokens.Select(token => token.Field + ": String")).Append(" }\n");
            code.Append("export fun tokens(): Tokens {\n    return Tokens(")
                .AppendJoin(", ", tokens.Select(token => token.Field + ": " + Quote(token.Value))).Append(");\n}\n");
        }
        return code.ToString();
    }

    /// <summary>
    /// True when the file says its page's own rules (a <c>page { … }</c> section): its CSS is then the whole page's, and
    /// LilyFrame's page base (every element <c>position: relative</c>, <c>box-sizing: content-box</c>) is left out.
    /// </summary>
    private static bool HasPageSection(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^\s*page\s*\{", System.Text.RegularExpressions.RegexOptions.Multiline);

    private static void Add(StringBuilder code, string condition, IEnumerable<string> classes)
    {
        string joined = string.Join(' ', classes);
        if (joined.Length == 0)
            return;
        code.Append("    if (").Append(condition).Append(") { classes = classes + ").Append(Quote(" " + joined)).Append("; }\n");
    }

    /// <summary>
    /// A MOSS name as a Froglet one: the parts between dots and hyphens joined in camel case (<c>color.text</c> is
    /// <c>colorText</c>, <c>tree-head</c> is <c>treeHead</c>), the first letter upper-case for a type.
    /// </summary>
    public static string Identifier(string moss, bool type)
    {
        ArgumentNullException.ThrowIfNull(moss);
        StringBuilder name = new(moss.Length);
        bool upper = type;
        foreach (char character in moss)
        {
            if (character is '.' or '-')
            {
                upper = true;
                continue;
            }
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
                return string.Empty;
            name.Append(upper ? char.ToUpperInvariant(character) : character);
            upper = false;
        }
        return name.Length > 0 && char.IsAsciiDigit(name[0]) ? "_" + name : name.ToString();
    }

    private static string Quote(string text)
    {
        StringBuilder quoted = new("\"", text.Length + 2);
        foreach (char character in text)
        {
            switch (character)
            {
                case '"': quoted.Append("\\\""); break;
                case '\\': quoted.Append("\\\\"); break;
                case '$': quoted.Append("\\$"); break;
                case '\n': quoted.Append("\\n"); break;
                case '\r': quoted.Append("\\r"); break;
                case '\t': quoted.Append("\\t"); break;
                default:
                    // (A class name or a token's CSS text holds no other control character.)
                    if (character >= ' ')
                        quoted.Append(character);
                    break;
            }
        }
        return quoted.Append('"').ToString();
    }
}

/// <summary>Where a MOSS sheet's page base (LilyFrame's PageBaseStylesheet) applies.</summary>
public enum MossPageReset
{
    /// <summary>As the sheet says: the whole page, or inside <c>[data-lf-root]</c> after <c>page scoped</c>.</summary>
    AsTheSheetSays,

    /// <summary>Only inside <c>[data-lf-root]</c>: a site that embeds a component keeps its own elements.</summary>
    Scoped,

    /// <summary>The whole page.</summary>
    Global,
}
