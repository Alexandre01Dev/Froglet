using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>
/// Reads the <c>forbid</c> lines of a manifest (FLET1526):
/// <list type="bullet">
/// <item><c>forbid net fs</c>: capabilities (<see cref="FletCapabilities.All"/>);</item>
/// <item><c>forbid module std.process http</c>: host modules, and the modules under them;</item>
/// <item><c>forbid package left_pad</c>: packages, direct or transitive.</item>
/// </list>
/// In the project block they are statements, commas between the names (<c>forbid net, fs</c>); in the old line format,
/// lines (<c>forbid net fs</c>). Both reach <see cref="ParseEntry"/> as the same words, each with its own span.
/// The statement is repeatable. A manifest that both forbids something and asks for it (<c>capabilities net</c>,
/// a dependency on <c>left_pad</c>, <c>include http</c> with <c>forbid module http</c>) is refused on the <c>forbid</c>
/// line, so that it is the line a person reads first.
/// </summary>
internal static class FletProjectForbidsReader
{
    public const string Keyword = FletProjectManifestLoader.ForbidKeyword;

    public const string Code = "FLET1526";

    public static void ParseEntry(FletManifestEntry entry, SourceText source, List<FletForbid> forbids, DiagnosticBag diagnostics)
    {
        IReadOnlyList<FletManifestWord> words = entry.Words;
        if (words.Count < 2)
        {
            diagnostics.Report(Code,
                $"'forbid' needs what it forbids: capabilities ({string.Join(", ", FletCapabilities.All)}), " +
                "'module <name>…' or 'package <name>…'.", source, words[0].Span);
            return;
        }

        (FletForbidKind kind, int first) = words[1].Text switch
        {
            "module" => (FletForbidKind.Module, 2),
            "package" => (FletForbidKind.Package, 2),
            _ => (FletForbidKind.Capability, 1)
        };
        if (first >= words.Count)
        {
            diagnostics.Report(Code,
                $"'forbid {words[1].Text}' needs at least one {(kind == FletForbidKind.Module ? "module" : "package")} name.",
                source, TextSpan.FromBounds(words[0].Span.Start, words[1].Span.End));
            return;
        }

        // As written, comment removed: 'forbid net, fs' in the block, 'forbid net fs' in a line.
        string text = words[0].Text + " " + (first == 2 ? words[1].Text + " " : "") +
                      string.Join(entry.FromBlock ? ", " : " ", words.Skip(first).Select(word => word.Text));
        foreach (FletManifestWord word in words.Skip(first))
        {
            string name = word.Text;
            TextSpan span = word.Span;
            string? problem = kind switch
            {
                FletForbidKind.Capability when !FletCapabilities.IsKnown(name) =>
                    $"Unknown capability '{name}' in 'forbid'; expected one of {string.Join(", ", FletCapabilities.All)}, " +
                    $"or 'forbid module {name}' for a module, 'forbid package {name}' for a package.",
                FletForbidKind.Module when !IsModuleName(name) => $"'{name}' is not a module name (such as std.process or http).",
                FletForbidKind.Package when !FletPackageMetadata.IsValidName(name) =>
                    $"'{name}' is not a package name: lowercase letters, digits and '_', starting with a letter.",
                _ => null
            };
            if (problem is not null)
            {
                diagnostics.Report(Code, problem, source, span);
                continue;
            }
            if (forbids.Any(existing => existing.Kind == kind && string.Equals(existing.Name, name, StringComparison.Ordinal)))
            {
                diagnostics.Report(Code, $"'{name}' is already forbidden.", source, span);
                continue;
            }
            forbids.Add(new FletForbid(kind, name, entry.Line, text) { FileName = FileNameOf(source.FilePath) });
        }
    }

    /// <summary>The manifest's own file name, as messages name it; the current name for a manifest read from memory.</summary>
    private static string FileNameOf(string path) =>
        FletProjectManifest.IsLegacyFileName(path) ? FletProjectManifest.LegacyFileName : FletProjectManifest.DefaultFileName;

    /// <summary>Refuses a manifest that forbids what it also asks for, on the <c>forbid</c> line.</summary>
    public static void CheckContradictions(
        IReadOnlyList<FletForbid> forbids,
        FletPackageMetadata package,
        IReadOnlyList<FletAutoInclude> includes,
        SourceText source,
        DiagnosticBag diagnostics,
        IReadOnlyList<FletCapabilityRequest>? requests = null)
    {
        if (forbids.Count == 0)
            return;
        FletProjectForbids set = new(forbids);
        // A 'capability' line grants at run time what a 'forbid' line refuses everywhere: one of them is a mistake.
        foreach (FletCapabilityRequest request in requests ?? [])
        {
            string capability = request.Name == "fs-read" ? FletCapabilities.Fs : request.Name;
            if (set.Capability(capability) is { } forbid)
            {
                diagnostics.Report(Code,
                    $"The manifest forbids '{capability}' and line {request.Line} grants it ('capability {request.Name}'): " +
                    "remove one of the two.", source, SpanOfLine(source, forbid.Line));
            }
        }
        foreach (string capability in package.Capabilities)
        {
            if (set.Capability(capability) is { } forbid)
            {
                diagnostics.Report("FLET1526",
                    $"The manifest forbids '{capability}' and its 'capabilities' line declares it: remove one of the two.",
                    source, SpanOfLine(source, forbid.Line));
            }
        }
        foreach (FletProjectDependency dependency in package.Dependencies)
        {
            if (set.Package(dependency.Name) is { } forbid)
            {
                diagnostics.Report("FLET1526",
                    $"The manifest forbids package '{dependency.Name}' and line {dependency.Line} depends on it: remove one " +
                    "of the two.", source, SpanOfLine(source, forbid.Line));
            }
        }
        foreach (FletAutoInclude include in includes)
        {
            if (set.Module(include.ModuleName) is { } forbid)
            {
                diagnostics.Report("FLET1526",
                    $"The manifest forbids module '{forbid.Name}' and includes '{include.ModuleName}': remove one of the two.",
                    source, SpanOfLine(source, forbid.Line));
            }
        }
    }

    /// <summary>The span of a 1-based line, without its line break.</summary>
    internal static TextSpan SpanOfLine(SourceText source, int line)
    {
        if (line < 1 || line > source.LineCount)
            return new TextSpan(0, 0);
        return TextSpan.FromBounds(source.GetLineStart(line - 1), source.GetLineEnd(line - 1));
    }

    private static bool IsModuleName(string value) =>
        value.Split('.').All(segment => segment.Length > 0 && (char.IsLetter(segment[0]) || segment[0] == '_') &&
                                        segment.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_'));
}
