using Froglet.Interop;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Imports from other languages (Docs/froglet/python.md, "Python from Froglet"): <c>import python "m" as x</c> binds
/// the module the language generates for <c>m</c> under <c>x</c>, as an aliased include does, in a file that starts with
/// <c>interop python</c>, of a project whose project.pad says <c>interop python</c>. The language's bridge
/// (<c>froglet.python</c>) is included or imported under the same two conditions. The modules the languages generate
/// are exempt: they are the bridge's own users.
/// </summary>
internal sealed partial class SourceModuleGraphBuilder
{
    /// <summary>
    /// The file-start headers an <c>interop</c> line may follow, besides other <c>interop</c> lines: a header of
    /// another kind that heads a file joins this list when it lands.
    /// </summary>
    private static readonly HashSet<Type> HeaderSyntaxTypes = [typeof(InteropDirectiveSyntax)];

    private void ResolveForeignImports(SourceModule module, HashSet<string> importedNames)
    {
        CheckInteropHeaders(module);
        foreach (ForeignImportDeclarationSyntax import in
                 module.SyntaxTree.Root.Statements.OfType<ForeignImportDeclarationSyntax>())
        {
            IFletForeignLanguage? language = CheckInterop(module, import.Language.Text, import.Language.Span);
            if (language is null)
                continue;
            if (language.CheckModuleName(import.ModuleName) is { } problem)
            {
                Report("FLET1874", problem, module, import.ModuleLiteral.Span);
                continue;
            }

            string alias = import.LocalName;
            if (!ReserveModuleAlias(module, import.Span, alias, importedNames))
                continue;
            SourceModule? target = LoadGeneratedModule(language.Module(import.ModuleName), module, import.Span);
            if (target is not null)
                AddSourceModuleExports(module, import.Span, alias, target, importedNames);
        }
    }

    /// <summary>
    /// The bridge of a language, for an <c>include</c> or <c>import</c> of <paramref name="moduleName"/>, or null when
    /// it names none (the caller goes on) or the file may not use it (reported; <paramref name="refused"/> is set).
    /// </summary>
    private SourceModule? LoadForeignBridge(SourceModule module, string moduleName, TextSpan span, out bool refused)
    {
        refused = false;
        if (FletForeignLanguages.FindByBridge(moduleName) is not { } language)
            return null;
        if (!_generatedModules.Contains(module) && CheckInterop(module, language.Name, span) is null)
        {
            refused = true;
            return null;
        }
        SourceModule? bridge = LoadGeneratedModule(language.Bridge, module, span);
        refused = bridge is null;
        return bridge;
    }

    /// <summary>The language a file may import from here, or null with the reason reported.</summary>
    private IFletForeignLanguage? CheckInterop(SourceModule module, string languageName, TextSpan span)
    {
        if (FletForeignLanguages.Find(languageName) is not { } language)
        {
            Report("FLET1870",
                $"Froglet imports from no language named '{languageName}': it knows " +
                string.Join(", ", FletForeignLanguages.All.Select(known => known.Name)) + ".",
                module, span);
            return null;
        }
        if (_generatedModules.Contains(module))
            return language;

        bool headed = module.SyntaxTree.Root.Statements.OfType<InteropDirectiveSyntax>()
            .Any(directive => directive.Language.Text == language.Name);
        if (!headed)
        {
            Report("FLET1871",
                $"Only a file that starts with 'interop {language.Name}' uses {Display(language)} code: add that line at " +
                "the top of this file, so what depends on the embedded runtime stays in the files that say so.",
                module, span);
            return null;
        }

        if (language.RequiredTarget is { } target &&
            !((Platforms.FletPlatformFile.FileTargets(module.SyntaxTree) ?? _platforms?.FileTargetsOf(module.SyntaxTree.Text.FilePath))
                is { } targets && targets.Contains(target, StringComparer.Ordinal)))
        {
            Report("FLET4130",
                $"{Display(language)} code runs only in the {target} program: start this file with the line " +
                $"'target {target}' (above 'interop {language.Name}'), so the file belongs to that program alone. Common " +
                $"code reaches {Display(language)} through an abstract fun implemented in such a file.",
                module, span);
            return null;
        }

        if (_projectSettings.Manifest is not { } manifest)
        {
            Report("FLET1872",
                $"{Display(language)} imports need a project.pad that embeds the runtime: create one with the line " +
                $"'interop {language.Name}' ('frog init' makes a project.pad).",
                module, span);
            return null;
        }
        if (!manifest.Interop.Contains(language.Name, StringComparer.Ordinal))
        {
            Report("FLET1872",
                $"{Display(language)} is off in this project: add the line 'interop {language.Name}' to project.pad to " +
                $"embed {Display(language)} in its programs.",
                module, span);
            return null;
        }
        return language;
    }

    /// <summary>Every <c>interop</c> header names a known language and comes before the file's other statements.</summary>
    private void CheckInteropHeaders(SourceModule module)
    {
        bool pastHeaders = false;
        foreach (StatementSyntax statement in module.SyntaxTree.Root.Statements)
        {
            if (statement is InteropDirectiveSyntax directive)
            {
                if (pastHeaders)
                {
                    Report("FLET1873",
                        $"'interop {directive.Language.Text}' heads a file: move it above the file's first import, " +
                        "include or declaration.",
                        module, directive.Span);
                }
                else if (FletForeignLanguages.Find(directive.Language.Text) is null)
                {
                    Report("FLET1870",
                        $"Froglet imports from no language named '{directive.Language.Text}': it knows " +
                        string.Join(", ", FletForeignLanguages.All.Select(known => known.Name)) + ".",
                        module, directive.Language.Span);
                }
                continue;
            }
            if (!HeaderSyntaxTypes.Contains(statement.GetType()))
                pastHeaders = true;
        }
    }

    private static string Display(IFletForeignLanguage language) =>
        char.ToUpperInvariant(language.Name[0]) + language.Name[1..];
}
