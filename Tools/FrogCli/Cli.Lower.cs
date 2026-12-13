using System.Text;
using System.Text.Json;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Text;
using Froglet.Workbench;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── language workbench ─────────────────────────────

    /// <summary>
    /// The workbench languages seen from a project (Docs/DESIGN-LANG-WORKBENCH.md §3.1): its .froglet/languages, its
    /// packages' languages, FROGLET_LANGUAGES, and the languages beside frog.
    /// </summary>
    private static IReadOnlyList<WorkbenchLanguageEntry> WorkbenchLanguages(string? projectRoot) =>
        WorkbenchCatalog.Find(WorkbenchCatalog.FoldersFor(
            projectRoot, Environment.GetEnvironmentVariable("FROGLET_LANGUAGES"), AppContext.BaseDirectory));

    /// <summary>Lets a Froglet file include the files of every workbench language it can see (§5.1).</summary>
    private static void AddWorkbenchLanguages(FletHostBuilder builder, string? projectRoot)
    {
        WorkbenchSourceModuleProvider provider = new(WorkbenchLanguages(projectRoot));
        if (provider.Extensions.Count > 0)
            builder.AddSourceModuleProvider(provider);
    }

    private static string? ProjectRootOf(string file) =>
        FrogProject.FindRoot(Path.GetDirectoryName(Path.GetFullPath(file))!);

    /// <summary>
    /// <c>frog lower file.dlg [--map]</c>: the typed Froglet a file of a workbench language becomes, as frog compiles
    /// it; with <c>--map</c>, the source map instead (which generated text comes from which source text).
    /// </summary>
    private int Lower()
    {
        string argument = _args.Positionals.FirstOrDefault()
                          ?? throw new CliUsageException("frog lower needs a file: frog lower tavern.dlg");
        string path = Path.GetFullPath(argument);
        if (!File.Exists(path))
            throw new FrogPackageException($"The file '{DisplayPath(path)}' does not exist.");

        WorkbenchSourceModuleProvider provider = new(WorkbenchLanguages(ProjectRootOf(path)));
        WorkbenchLanguageEntry? entry;
        var manifest = FletProjectManifest.Discover(path).Manifest;
        try
        {
            entry = FletModularity.LanguageFor(path, manifest) ?? provider.LanguageOf(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new FrogPackageException($"Cannot load the project grammar: {ex.Message}");
        }
        if (entry is null)
        {
            string claimed = provider.Extensions.Count == 0
                ? "no workbench language is installed"
                : "claimed: " + string.Join(", ", provider.Extensions.Order(StringComparer.OrdinalIgnoreCase));
            Fail($"No workbench language claims '{Path.GetExtension(path)}' files ({claimed})",
                "A language lives in .froglet/languages/<id>/ (language.json with \"analyzer\": \"workbench\" and its .fgram file),\n" +
                "in a package's languages/ folder, or in a folder of FROGLET_LANGUAGES.", null);
            return FailureExitCode;
        }

        LanguageDeclaration language;
        try
        {
            language = WorkbenchCatalog.Load(entry);
        }
        catch (FgramException refused)
        {
            foreach (FgramProblem problem in refused.Problems)
            {
                PrintProblem(_out.Bold(_out.Red("error")), WorkbenchCodes.Declaration, problem.Message, refused.Path,
                    new TextPosition(problem.Line, problem.Column), new TextSpan(0, 0), isError: true);
            }
            Fail($"The declaration of the '{entry.Id}' language is refused", null, null);
            return FailureExitCode;
        }

        if (manifest is not null && manifest.Modularity.Maps(path) &&
            manifest.Syntax.Denied.Any(d => d.Name == language.Id || d.Name == entry.Extensions[0][1..]))
            throw new FrogPackageException($"FLET1759: language '{language.Id}' is disabled by the project.");
        SourceText source = SourceText.From(File.ReadAllText(path, Encoding.UTF8), path);
        LoweredDocument lowered = WorkbenchEngine.Lower(language, source);
        if (!lowered.IsClean)
        {
            int errors = PrintDiagnostics(lowered.Diagnostics.Select(diagnostic => new Diagnostic(
                diagnostic.Code, diagnostic.Message, path, diagnostic.Span, source.GetPosition(diagnostic.Span.Start))));
            Fail($"'{DisplayPath(path)}' does not lower: {FrogFormat.Count(errors, "error", "errors")}", null, null);
            return FailureExitCode;
        }

        if (_args.Flag("map"))
        {
            using MemoryStream buffer = new();
            using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteString("source", path);
                writer.WriteString("generated", lowered.GeneratedPath);
                writer.WriteStartArray("segments");
                foreach (FletSourceMapSegment segment in lowered.Map!.Segments)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("generatedStart", segment.Generated.Start);
                    writer.WriteNumber("generatedLength", segment.Generated.Length);
                    writer.WriteNumber("sourceStart", segment.Source.Start);
                    writer.WriteNumber("sourceLength", segment.Source.Length);
                    writer.WriteBoolean("verbatim", segment.Verbatim);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            Console.Out.WriteLine(Encoding.UTF8.GetString(buffer.ToArray()));
            return 0;
        }

        Console.Out.Write(lowered.Froglet);
        return 0;
    }
}
