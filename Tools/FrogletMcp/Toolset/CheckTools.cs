using Froglet.ProjectSystem;
using System.Text;
using System.Text.Json.Nodes;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Protocol;

namespace Froglet.LanguageServer.Mcp.Toolset;

internal sealed partial class FrogletToolset
{
    // ───────────────────────────── frog_check ─────────────────────────────

    private McpToolDefinition CheckTool() => new(
        "frog_check",
        "Check Froglet code",
        "Compiles Froglet code with the language server's engine (the compiler the editors and frog use) and " +
        "returns every diagnostic: code, severity, message, exact span, help, notes and mechanical fixes. Give a " +
        $".flet file or a folder (every .flet under it, a project when it holds {FletProjectManifest.DefaultFileName}); with 'source', " +
        "checks that text as the content of 'path' without writing it. Nothing is run. Call it after every edit " +
        "of .flet files; an empty diagnostics list with ok=true means the code compiles. " + PositionNote,
        McpSchema.Object(new JsonObject
        {
            ["path"] = McpSchema.String("A .flet file or a folder, absolute or relative to the server's folder. Default: the server's folder."),
            ["source"] = McpSchema.String("Unsaved content for 'path' (which must then be a .flet file), checked instead of the file on disk."),
            ["maxDiagnostics"] = McpSchema.Integer("The most diagnostics to return (default 200).", 1, 5000),
        }),
        McpSchema.Result(new JsonObject
        {
            ["ok"] = McpSchema.Typed("boolean", "True when no diagnostic is an error."),
            ["summary"] = McpSchema.Typed("string"),
            ["path"] = McpSchema.Typed("string"),
            ["filesChecked"] = McpSchema.Typed("integer"),
            ["errorCount"] = McpSchema.Typed("integer"),
            ["warningCount"] = McpSchema.Typed("integer"),
            ["diagnostics"] = McpSchema.Array(DiagnosticSchema()),
            ["truncated"] = McpSchema.Typed("boolean"),
            ["note"] = McpSchema.Typed("string"),
        }, "ok", "summary", "filesChecked", "errorCount", "warningCount", "diagnostics", "truncated"),
        new McpToolAnnotations(ReadOnly: true),
        Check);

    private async Task<JsonObject> Check(McpToolCall call)
    {
        McpArguments arguments = call.Arguments;
        int limit = (int)(arguments.Integer("maxDiagnostics") ?? DefaultDiagnosticLimit);
        using IDisposable turn = await workspace.EnterAsync(call.CancellationToken);

        (IReadOnlyList<PlacedDiagnostic> diagnostics, int files, string target, string? note, Locations locations) =
            await Collect(call, arguments.String("path"), arguments.String("source"));

        JsonObject result = Report(diagnostics, files, limit, locations);
        result["path"] = target;
        if (note is not null)
            result["note"] = note;
        return result;
    }

    /// <summary>Analyses the files a path stands for; the shared first half of frog_check and frog_fix.</summary>
    private async Task<(IReadOnlyList<PlacedDiagnostic> Diagnostics, int Files, string Target, string? Note, Locations Locations)>
        Collect(McpToolCall call, string? path, string? source)
    {
        Locations locations = new(workspace);
        string target = workspace.Resolve(path ?? ".");
        string? note = null;
        IReadOnlyList<string> files;

        if (source is not null)
        {
            if (path is null)
                throw new McpToolException("'source' needs 'path': the .flet file the text belongs to.");
            if (!target.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) || Directory.Exists(target))
                throw new McpToolException($"'{path}' is not a .flet file; 'source' is the content of one file.");
            if (!File.Exists(target))
                note = "The file does not exist on disk yet, so it was checked as a loose file: its project's " +
                       "manifest and sibling imports do not apply until it is written.";
            files = [target];
        }
        else
        {
            files = workspace.SourceFiles(target, FileLimit);
            if (files.Count == FileLimit)
                note = $"Only the first {FileLimit} files were checked.";
        }

        HashSet<(string, string, int, int, string)> seen = [];
        List<PlacedDiagnostic> found = [];
        for (int index = 0; index < files.Count; index++)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            string file = files[index];
            if (files.Count > 1)
                await call.ReportProgressAsync(index, files.Count, Path.GetFileName(file));

            TextDocumentState document = workspace.Snapshot(file, source);
            if (source is not null)
                locations.Remember(file, document.Text);
            foreach (PlacedDiagnostic placed in workspace.Check(document, call.CancellationToken))
            {
                Diagnostic diagnostic = placed.Diagnostic;
                if (seen.Add((placed.FilePath, diagnostic.Code, diagnostic.Span.Start, diagnostic.Span.Length, diagnostic.Message)))
                    found.Add(placed);
            }
        }
        if (files.Count > 1)
            await call.ReportProgressAsync(files.Count, files.Count, "done");

        return (found, files.Count, target, note, locations);
    }

    private static JsonObject Report(IReadOnlyList<PlacedDiagnostic> diagnostics, int files, int limit, Locations locations)
    {
        List<JsonObject> described = diagnostics.Select(locations.Describe)
            .OrderBy(json => SeverityRank(json["severity"]!.GetValue<string>()))
            .ThenBy(json => json["file"]!.GetValue<string>(), StringComparer.Ordinal)
            .ThenBy(json => json["line"]!.GetValue<int>())
            .ThenBy(json => json["column"]!.GetValue<int>())
            .ToList();
        int errors = diagnostics.Count(placed => placed.Diagnostic.Severity == FletDiagnosticSeverity.Error);
        int warnings = diagnostics.Count(placed => placed.Diagnostic.Severity == FletDiagnosticSeverity.Warning);

        string summary = errors == 0 && warnings == 0 && diagnostics.Count == 0
            ? $"No diagnostics in {Plural(files, "file", "files")}."
            : $"{Plural(errors, "error", "errors")}, {Plural(warnings, "warning", "warnings")}" +
              (diagnostics.Count > errors + warnings ? $", {diagnostics.Count - errors - warnings} other" : "") +
              $" in {Plural(files, "file", "files")}.";

        return new JsonObject
        {
            ["ok"] = errors == 0,
            ["summary"] = summary,
            ["filesChecked"] = files,
            ["errorCount"] = errors,
            ["warningCount"] = warnings,
            ["diagnostics"] = new JsonArray(described.Take(limit).Select(json => (JsonNode)json).ToArray()),
            ["truncated"] = described.Count > limit,
        };

        static int SeverityRank(string severity) => severity switch
        {
            "error" => 0,
            "warning" => 1,
            "information" => 2,
            _ => 3,
        };
    }

    // ───────────────────────────── frog_fix ─────────────────────────────

    private McpToolDefinition FixTool() => new(
        "frog_fix",
        "Preview or apply Froglet fixes",
        "Collects the mechanical fixes the diagnostics of a file or folder offer (the first fix of each " +
        "diagnostic), and returns them as edits with a unified diff per file. Nothing is written unless " +
        "'apply' is true; then the files are rewritten and checked again. Fixes whose edits overlap an earlier " +
        "one are skipped and listed. 'codes' limits the fixes to some diagnostic codes. Diagnostics without " +
        "a fix are left for you to correct by hand.",
        McpSchema.Object(new JsonObject
        {
            ["path"] = McpSchema.String("A .flet file or a folder. Default: the server's folder."),
            ["codes"] = McpSchema.StringArray("Only fix diagnostics with these codes, such as [\"FLET2701\"]."),
            ["apply"] = McpSchema.Boolean("Write the fixes to disk. Default false: preview only."),
        }),
        McpSchema.Result(new JsonObject
        {
            ["applied"] = McpSchema.Typed("boolean"),
            ["summary"] = McpSchema.Typed("string"),
            ["fixes"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["code"] = McpSchema.Typed("string"),
                ["title"] = McpSchema.Typed("string"),
                ["message"] = McpSchema.Typed("string"),
                ["file"] = McpSchema.Typed("string"),
                ["line"] = McpSchema.Typed("integer"),
                ["column"] = McpSchema.Typed("integer"),
                ["edits"] = McpSchema.Array(EditSchema()),
            }, "code", "title", "file", "line", "column", "edits")),
            ["skipped"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["code"] = McpSchema.Typed("string"),
                ["title"] = McpSchema.Typed("string"),
                ["reason"] = McpSchema.Typed("string"),
            }, "code", "reason")),
            ["files"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["file"] = McpSchema.Typed("string"),
                ["diff"] = McpSchema.Typed("string", "Unified diff of the file before and after."),
            }, "file", "diff")),
            ["withoutFix"] = McpSchema.Typed("integer", "Diagnostics that offer no fix."),
            ["remainingErrors"] = McpSchema.Typed("integer", "After applying: errors left."),
            ["remainingWarnings"] = McpSchema.Typed("integer", "After applying: warnings left."),
        }, "applied", "summary", "fixes", "skipped", "files", "withoutFix"),
        new McpToolAnnotations(ReadOnly: false, Destructive: false, Idempotent: true),
        Fix);

    private async Task<JsonObject> Fix(McpToolCall call)
    {
        McpArguments arguments = call.Arguments;
        bool apply = arguments.Boolean("apply");
        HashSet<string> codes = new(arguments.Strings("codes").Select(code => code.Trim().ToUpperInvariant()), StringComparer.Ordinal);
        using IDisposable turn = await workspace.EnterAsync(call.CancellationToken);

        (IReadOnlyList<PlacedDiagnostic> diagnostics, _, string target, _, Locations locations) =
            await Collect(call, arguments.String("path"), source: null);

        // Planned per file: the edits accepted so far, to refuse a fix that would overlap one of them.
        Dictionary<string, List<FletDiagnosticEdit>> accepted = new(StringComparer.Ordinal);
        JsonArray fixes = [];
        JsonArray skipped = [];
        int withoutFix = 0;

        foreach (PlacedDiagnostic placed in diagnostics
                     .OrderBy(placed => placed.FilePath, StringComparer.Ordinal)
                     .ThenBy(placed => placed.Diagnostic.Span.Start))
        {
            Diagnostic diagnostic = placed.Diagnostic;
            if (codes.Count > 0 && !codes.Contains(diagnostic.Code))
                continue;
            if (diagnostic.Fixes.Count == 0)
            {
                withoutFix++;
                continue;
            }

            FletDiagnosticFix fix = diagnostic.Fixes[0];
            List<(string File, FletDiagnosticEdit Edit)> edits = fix.Edits
                .Select(edit => (Locations.EditFile(placed.FilePath, edit), edit))
                .ToList();
            string? refusal = edits.Count == 0 ? "The fix has no edit." : null;
            foreach ((string file, FletDiagnosticEdit edit) in edits)
            {
                if (refusal is not null)
                    break;
                string? text = locations.TextOf(file)?.ToString();
                if (text is null)
                    refusal = $"'{file}' cannot be read.";
                else if (edit.Span.Start < 0 || edit.Span.Length < 0 || edit.Span.Start + edit.Span.Length > text.Length)
                    refusal = "An edit lies outside its file.";
                else if (accepted.TryGetValue(file, out List<FletDiagnosticEdit>? taken) && taken.Any(other => Overlaps(other, edit)))
                    refusal = "It overlaps a fix accepted before it; run frog_fix again after applying.";
            }
            if (refusal is not null)
            {
                skipped.Add(new JsonObject { ["code"] = diagnostic.Code, ["title"] = fix.Title, ["reason"] = refusal });
                continue;
            }

            foreach ((string file, FletDiagnosticEdit edit) in edits)
            {
                if (!accepted.TryGetValue(file, out List<FletDiagnosticEdit>? list))
                    accepted[file] = list = [];
                list.Add(edit with { FilePath = file });
            }
            JsonObject entry = new()
            {
                ["code"] = diagnostic.Code,
                ["title"] = fix.Title,
                ["message"] = diagnostic.Message,
                ["edits"] = new JsonArray(edits.Select(pair => (JsonNode)locations.DescribeEdit(pair.File, pair.Edit)).ToArray()),
            };
            JsonObject at = locations.Place(new JsonObject(), placed.FilePath, diagnostic.Span, withLineText: false);
            entry["file"] = at["file"]!.DeepClone();
            entry["line"] = at["line"]!.DeepClone();
            entry["column"] = at["column"]!.DeepClone();
            fixes.Add(entry);
        }

        JsonArray files = [];
        Dictionary<string, string> rewritten = new(StringComparer.Ordinal);
        foreach ((string file, List<FletDiagnosticEdit> edits) in accepted.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            string before = locations.TextOf(file)!.ToString();
            string after = ApplyEdits(before, edits);
            rewritten[file] = after;
            files.Add(new JsonObject { ["file"] = file, ["diff"] = UnifiedDiff.Create(file, before, after) });
        }

        JsonObject result = new()
        {
            ["applied"] = false,
            ["fixes"] = fixes,
            ["skipped"] = skipped,
            ["files"] = files,
            ["withoutFix"] = withoutFix,
        };

        if (apply && rewritten.Count > 0)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            foreach ((string file, string text) in rewritten)
                WriteAtomically(file, text);
            result["applied"] = true;

            (IReadOnlyList<PlacedDiagnostic> remaining, _, _, _, _) = await Collect(call, target, source: null);
            result["remainingErrors"] = remaining.Count(placed => placed.Diagnostic.Severity == FletDiagnosticSeverity.Error);
            result["remainingWarnings"] = remaining.Count(placed => placed.Diagnostic.Severity == FletDiagnosticSeverity.Warning);
        }

        string fixesText = Plural(fixes.Count, "fix", "fixes");
        result["summary"] = fixes.Count == 0
            ? (withoutFix == 0 ? "Nothing to fix." : $"No mechanical fix: {Plural(withoutFix, "diagnostic has", "diagnostics have")} none.")
            : apply
                ? $"Applied {fixesText} to {Plural(rewritten.Count, "file", "files")}."
                : $"{fixesText} ready for {Plural(rewritten.Count, "file", "files")}; call again with apply=true to write them.";
        return result;
    }

    private static bool Overlaps(FletDiagnosticEdit left, FletDiagnosticEdit right)
    {
        int leftEnd = left.Span.Start + left.Span.Length;
        int rightEnd = right.Span.Start + right.Span.Length;
        // Two insertions at the same point would race for the order; refuse them like an overlap.
        if (left.Span.Length == 0 && right.Span.Length == 0)
            return left.Span.Start == right.Span.Start;
        return left.Span.Start < rightEnd && right.Span.Start < leftEnd;
    }

    private static string ApplyEdits(string text, IEnumerable<FletDiagnosticEdit> edits)
    {
        StringBuilder builder = new(text);
        foreach (FletDiagnosticEdit edit in edits.OrderByDescending(edit => edit.Span.Start))
        {
            builder.Remove(edit.Span.Start, edit.Span.Length);
            builder.Insert(edit.Span.Start, edit.NewText);
        }
        return builder.ToString();
    }

    /// <summary>Writes beside the file then moves over it, keeping a byte-order mark the file had.</summary>
    private static void WriteAtomically(string file, string text)
    {
        byte[] original = File.Exists(file) ? File.ReadAllBytes(file) : [];
        bool bom = original.Length >= 3 && original[0] == 0xEF && original[1] == 0xBB && original[2] == 0xBF;
        string temporary = Path.Combine(Path.GetDirectoryName(file)!, "." + Path.GetFileName(file) + ".frog-fix.tmp");
        File.WriteAllText(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: bom));
        File.Move(temporary, file, overwrite: true);
    }
}
