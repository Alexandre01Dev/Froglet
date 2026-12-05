using Froglet.Diagnostics;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.ProjectSystem;
using Froglet.Text;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;

namespace Froglet.LanguageServer.Analysis;

/// <summary>
/// The analyzer of <c>froglet.fletproj</c> (<c>"analyzer": "froglet-project"</c>): the manifest's own diagnostics where
/// they are written — a malformed or contradictory <c>forbid</c> line (FLET1522), and an installed package the
/// <c>forbid</c> lines refuse (FLET1747), on the line that refuses it — plus hover and completion for <c>forbid</c>.
/// Without it a manifest error only showed, relocated, at the top of whatever source file was open.
/// </summary>
public sealed class ManifestDocumentAnalyzer : IDocumentLanguageAnalyzer
{
    public string Id => "froglet-project";

    public IReadOnlyList<FrogletDiagnostic> Diagnose(TextDocumentState document, ResolvedLanguage language,
        CancellationToken cancellationToken)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(document.Content, document.FilePath);
        if (!result.IsSuccess)
            return Own(result.Diagnostics, document);

        List<FrogletDiagnostic> diagnostics = [.. Own(result.Diagnostics, document)];
        FletProjectManifest manifest = result.Manifest!;
        if (manifest.Forbids.IsEmpty || !File.Exists(document.FilePath))
            return diagnostics;
        // What is installed, against the buffer's forbid lines: only the refusals, which belong on this file.
        DiagnosticBag installed = new();
        FletInstalledPackageSet.Load(manifest, installed);
        diagnostics.AddRange(installed.Where(diagnostic => diagnostic.Code == "FLET1747").Select(diagnostic =>
            Reanchor(diagnostic, document)));
        return diagnostics;
    }

    public IReadOnlyList<LanguageToken> Tokens(TextDocumentState document, ResolvedLanguage language) => [];

    public LanguageHover? Hover(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        (int start, int end) = LineAround(document.Content, offset);
        string line = document.Content[start..end];
        string[] words = line.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words[0] != "forbid")
            return null;
        string text = words.Length > 1 && words[1] is "module" or "package"
            ? $"**forbid {words[1]}**: no code of this project or of any dependency may use " +
              (words[1] == "module" ? "these host modules (nor the modules under them)." : "these packages, direct or transitive.")
            : "**forbid**: no code of this project or of any dependency may use:\n\n" +
              string.Join("\n", words.Skip(1).Where(FletCapabilities.IsKnown)
                  .Select(capability => $"- `{capability}`: {FletCapabilities.Describe(capability)}"));
        return new LanguageHover(TextSpan.FromBounds(start, end), text +
            "\n\nRefused at `frog add` before download, at `frog update` (the old version is kept) and by the compiler. " +
            "No command-line option lifts it: only editing this line does.");
    }

    public IReadOnlyList<LanguageCompletion> Complete(TextDocumentState document, ResolvedLanguage language, int offset)
    {
        (int start, _) = LineAround(document.Content, offset);
        string before = document.Content[start..Math.Min(offset, document.Content.Length)].TrimStart();
        if (!before.StartsWith("forbid ", StringComparison.Ordinal))
            return [new LanguageCompletion("forbid", CompletionEntryKind.Keyword, "forbid net | module <m> | package <p>")];
        if (before.StartsWith("forbid module ", StringComparison.Ordinal) || before.StartsWith("forbid package ", StringComparison.Ordinal))
            return [];
        return
        [
            .. FletCapabilities.All.Take(5).Select(capability =>
                new LanguageCompletion(capability, CompletionEntryKind.Keyword, FletCapabilities.Describe(capability))),
            new LanguageCompletion("module", CompletionEntryKind.Keyword, "forbid module std.process"),
            new LanguageCompletion("package", CompletionEntryKind.Keyword, "forbid package left_pad")
        ];
    }

    private static IReadOnlyList<FrogletDiagnostic> Own(IEnumerable<FrogletDiagnostic> diagnostics, TextDocumentState document) =>
        diagnostics.Select(diagnostic => Reanchor(diagnostic, document)).ToArray();

    /// <summary>A diagnostic of this manifest, on the open document's path (the buffer may be unsaved).</summary>
    private static FrogletDiagnostic Reanchor(FrogletDiagnostic diagnostic, TextDocumentState document)
    {
        if (!string.Equals(Path.GetFullPath(diagnostic.FilePath), Path.GetFullPath(document.FilePath), StringComparison.OrdinalIgnoreCase))
        {
            return diagnostic with
            {
                FilePath = document.FilePath,
                Span = new TextSpan(0, Math.Min(1, document.Content.Length)),
                Position = new TextPosition(1, 1)
            };
        }
        return diagnostic with { FilePath = document.FilePath };
    }

    private static (int Start, int End) LineAround(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int start = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        int end = text.IndexOf('\n', offset);
        end = end < 0 ? text.Length : end;
        if (end > start && text[end - 1] == '\r')
            end--;
        return (start, end);
    }
}
