using System.Text;
using Froglet.Diagnostics;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// A component file's variants by the device's form (LILYFRAME_FLETX_MOSS_PLAN.md §2.4): <c>Item.mobile.fletx</c>,
/// <c>Item.tablet.fletx</c> and <c>Item.desktop.fletx</c> beside <c>Item.fletx</c> replace its exported functions of
/// the same name on that form, with the same contract. The form is the page root's <c>data-form-factor</c>, read when
/// the function is called: one build runs on a phone and on a tablet.
/// </summary>
/// <example>
/// <code>
/// // Badge.fletx:        export fun Badge(text: String, count: Int = 1): Node { return &lt;span&gt;{text} ({count})&lt;/span&gt;; }
/// // Badge.mobile.fletx: export fun Badge(text: String, count: Int = 1): Node { return &lt;b&gt;{text}&lt;/b&gt;; }
/// // app.fletx:          import Badge.{Badge};  ... &lt;Badge text="Inbox" count={3}/&gt;
/// // shows "Inbox (3)" on a desktop or a tablet, "Inbox" where the page root says data-form-factor="mobile".
/// </code>
/// Run by a test: Examples/Froglet/fletx/form-variants.
/// </example>
/// <remarks>
/// The compiler writes, into the base module, one function per replaced export, <c>Name__form</c>, which reads the
/// form and calls the variant's function or the base's own; a module that imports <c>Name</c> is given that one.
/// Inside the base file itself, <c>Name</c> stays the base's.
/// </remarks>
internal static class FletFormVariants
{
    /// <summary>The forms a file may have a variant for, as <c>data-form-factor</c> names them.</summary>
    public static readonly IReadOnlyList<string> Forms = ["mobile", "tablet", "desktop"];

    /// <summary>What follows an export's name in the name of the function that picks its variant.</summary>
    public const string Suffix = "__form";

    /// <summary>True when <paramref name="path"/> is a variant file (<c>name.mobile.fletx</c>).</summary>
    public static bool IsVariantFile(string path)
    {
        if (!Lexer.IsMarkupFile(path))
            return false;
        string stem = Path.GetFileNameWithoutExtension(path);
        return Forms.Any(form => stem.EndsWith("." + form, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The text to append to the module <paramref name="tree"/>, or null when its file has no variant; a variant
    /// that does not keep the contract is reported (FLET1935).
    /// </summary>
    public static string? Generate(SyntaxTree tree, DiagnosticBag diagnostics)
    {
        string path = tree.Text.FilePath;
        if (!Lexer.IsMarkupFile(path) || path.StartsWith('<') || IsVariantFile(path))
            return null;
        string stem = path[..^".fletx".Length];
        Dictionary<string, FunctionDeclarationSyntax> exports = ExportedFunctions(tree);
        // Each replaced export, with the forms that replace it, in the order of the forms.
        Dictionary<string, List<string>> replaced = new(StringComparer.Ordinal);
        List<string> found = [];
        foreach (string form in Forms)
        {
            string variantPath = stem + "." + form + ".fletx";
            if (!File.Exists(variantPath))
                continue;
            SyntaxTree variant;
            try
            {
                variant = SyntaxTree.Parse(File.ReadAllText(variantPath, Encoding.UTF8), variantPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue; // (Reported when the module is included, below.)
            }
            found.Add(form);
            foreach ((string name, FunctionDeclarationSyntax function) in ExportedFunctions(variant))
            {
                if (!exports.TryGetValue(name, out FunctionDeclarationSyntax? original))
                {
                    diagnostics.Report("FLET1935",
                        $"'{Path.GetFileName(variantPath)}' exports '{name}', which '{Path.GetFileName(path)}' does not: a variant " +
                        "replaces what its file exports, with the same names.",
                        variant.Text, function.Identifier.Span);
                    continue;
                }
                string expected = Contract(original);
                string actual = Contract(function);
                if (expected != actual)
                {
                    diagnostics.Report("FLET1935",
                        $"'{name}' of '{Path.GetFileName(variantPath)}' does not keep the contract of '{Path.GetFileName(path)}': " +
                        $"it is {name}{actual}, the original is {name}{expected}.",
                        variant.Text, function.Identifier.Span);
                    continue;
                }
                if (!replaced.TryGetValue(name, out List<string>? forms))
                    replaced[name] = forms = [];
                forms.Add(form);
            }
        }
        if (found.Count == 0)
            return null;

        StringBuilder code = new("\n// The file's variants by the device's form, written by the compiler (FletFormVariants).\n");
        foreach (string form in found)
            code.Append("include \"").Append(Path.GetFileName(stem)).Append('.').Append(form).Append(".fletx\" as __fx_").Append(form).Append(";\n");
        foreach ((string name, List<string> forms) in replaced.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            FunctionDeclarationSyntax original = exports[name];
            string arguments = string.Join(", ", original.Parameters.Select(parameter => parameter.Identifier.Text));
            code.Append("export fun ").Append(name).Append(Suffix).Append('(');
            code.AppendJoin(", ", original.Parameters.Select(parameter =>
                parameter.Identifier.Text + (parameter.Type is null ? "" : ": " + parameter.Type.Name) +
                (parameter.DefaultValue is null ? "" : " = " + tree.Text.GetText(parameter.DefaultValue.Span))));
            code.Append(')');
            if (original.ReturnType is not null)
                code.Append(": ").Append(original.ReturnType.Name);
            code.Append(" {\n    const __fx_form = document.documentElement.getAttribute(\"data-form-factor\") ?? \"desktop\";\n");
            foreach (string form in forms)
            {
                code.Append("    if (__fx_form == \"").Append(form).Append("\") { return __fx_").Append(form).Append('.').Append(name)
                    .Append('(').Append(arguments).Append("); }\n");
            }
            code.Append("    return ").Append(name).Append('(').Append(arguments).Append(");\n}\n");
        }
        return code.ToString();
    }

    /// <summary>The name an importer is given for <paramref name="name"/>: its picker when the module has one.</summary>
    public static string ImportedName(SourceModule target, string name) =>
        target.Exports.ContainsKey(name + Suffix) ? name + Suffix : name;

    /// <summary>True for a name the compiler wrote, which no module imports by itself.</summary>
    public static bool IsPicker(string name) => name.EndsWith(Suffix, StringComparison.Ordinal);

    private static Dictionary<string, FunctionDeclarationSyntax> ExportedFunctions(SyntaxTree tree)
    {
        Dictionary<string, FunctionDeclarationSyntax> functions = new(StringComparer.Ordinal);
        foreach (ExportDeclarationSyntax export in tree.Root.Statements.OfType<ExportDeclarationSyntax>())
        {
            if (export.Declaration is FunctionDeclarationSyntax { Body: not null, TypeParameters: null } function)
                functions.TryAdd(function.Identifier.Text, function);
        }
        return functions;
    }

    /// <summary>A function's parameters and result as text: what a variant must keep.</summary>
    private static string Contract(FunctionDeclarationSyntax function) =>
        "(" + string.Join(", ", function.Parameters.Select(parameter =>
            parameter.Identifier.Text + ": " + (parameter.Type?.Name ?? "Any") + (parameter.HasDefault ? " = …" : ""))) +
        ")" + (function.ReturnType is null ? "" : ": " + function.ReturnType.Name);
}
