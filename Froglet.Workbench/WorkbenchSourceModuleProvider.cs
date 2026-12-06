using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>
/// <c>include "tavern.dlg" as tavern;</c> (Docs/DESIGN-LANG-WORKBENCH.md §5.1): a file of a workbench language is a
/// typed Froglet module, lowered by the language's declaration. Its syntax and name errors are reported in it; the
/// errors of the generated module are moved back into it by the source map.
/// </summary>
/// <example>
/// <code>
/// FletHost host = new FletHostBuilder()
///     .AddSourceModuleProvider(new WorkbenchSourceModuleProvider(WorkbenchCatalog.Find(folders)))
///     .Build();
/// </code>
/// </example>
public sealed class WorkbenchSourceModuleProvider : IFletSourceModuleProvider
{
    private readonly IReadOnlyList<WorkbenchLanguageEntry> _languages;

    public WorkbenchSourceModuleProvider(IReadOnlyList<WorkbenchLanguageEntry> languages)
    {
        ArgumentNullException.ThrowIfNull(languages);
        _languages = languages;
        Extensions = languages.SelectMany(language => language.Extensions)
            .Where(extension => !string.Equals(extension, ".flet", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; }

    /// <summary>The language of a file, by its extension.</summary>
    public WorkbenchLanguageEntry? LanguageOf(string filePath)
    {
        string extension = Path.GetExtension(filePath);
        return _languages.FirstOrDefault(language =>
            language.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }

    /// <inheritdoc />
    public FletSourceModuleResult Load(FletSourceModuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        WorkbenchLanguageEntry? entry = LanguageOf(request.FilePath);
        if (entry is null)
        {
            return FletSourceModuleResult.Failure([new FletProviderDiagnostic(WorkbenchCodes.Declaration,
                $"No workbench language claims '{Path.GetExtension(request.FilePath)}' files.", new TextSpan(0, 0))]);
        }

        LanguageDeclaration language;
        try
        {
            language = WorkbenchCatalog.Load(entry);
        }
        catch (FgramException problem)
        {
            return FletSourceModuleResult.Failure([new FletProviderDiagnostic(WorkbenchCodes.Declaration,
                $"The declaration of the '{entry.Id}' language is refused: {string.Join("; ", problem.Problems)}",
                new TextSpan(0, 0))]);
        }

        LoweredDocument lowered = WorkbenchEngine.Lower(language, SourceText.From(request.Text, request.FilePath));
        if (!lowered.IsClean)
        {
            List<FletProviderDiagnostic> diagnostics = lowered.Diagnostics
                .Select(diagnostic => new FletProviderDiagnostic(diagnostic.Code, diagnostic.Message, diagnostic.Span))
                .ToList();
            if (diagnostics.Count == 0)
                diagnostics.Add(new FletProviderDiagnostic(WorkbenchCodes.Output, "The file could not be lowered.", new TextSpan(0, 0)));
            return FletSourceModuleResult.Failure(diagnostics);
        }
        // The lowered module and its runtime are the language's code: they stay in its folder, under its package's grant.
        return FletSourceModuleResult.SuccessSource(lowered.Froglet!).WithSourceMap(lowered.Map!, entry.Folder);
    }
}
