using System.IO.Compression;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Froglet.Syntax;
using Froglet.Text;
using Froglet.Workbench;

public static partial class Program
{
    public static void Main() { }

    [JSExport]
    public static string Process(string grammar, string sample, string extension, string filename, int cursor, bool export) =>
        new Draft(grammar, sample, extension, filename, cursor < 0 ? null : cursor).Process(export);
}

record Issue(string Pane, int Line, int Column, int Length, string Code, string Message);

record Draft(string Grammar, string Sample, string Extension, string Filename, int? Cursor = null)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private static string Encode(object value) => JsonSerializer.Serialize(value, Options);

    public string Process(bool export)
    {
        List<Issue> issues = [];
        string Invalid() => Encode(new { issues });
        if (Grammar is null || Sample is null || Extension is null || Filename is null ||
            !Regex.IsMatch(Extension, @"\A[a-z][a-z0-9_]{0,30}\z") ||
            !Regex.IsMatch(Filename, @"\A[a-zA-Z_][a-zA-Z0-9_]{0,47}\z") ||
            Extension is "fgram" or "pad" or "flet" or "fletx" || Regex.IsMatch(Filename, @"(?i)^(con|prn|aux|nul|com\d|lpt\d)$"))
        {
            issues.Add(new("settings", 1, 1, 1, "NAME", "Choose a simple sample name and a lowercase extension such as loot."));
            return Invalid();
        }

        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        LanguageDeclaration language;
        FgramSourceIndex index;
        try
        {
            language = FgramReader.Read(Grammar, Path.Combine(folder, "language.fgram"), folder, ["." + Extension], out index);
        }
        catch (FgramException error)
        {
            issues.AddRange(error.Problems.Select(p => new Issue("grammar", p.Line, p.Column, 1, "FLW1000", p.Message)));
            return Invalid();
        }
        if (!language.Module || language.RuntimePath is not null)
        {
            issues.Add(new("grammar", 1, 1, 1, "MODULE", "Use a module grammar without an external runtime in this studio."));
            return Invalid();
        }

        string file = $"{Filename}.{Extension}";
        var source = SourceText.From(Sample, Path.Combine(folder, file));
        var doc = WorkbenchEngine.Lower(language, source);
        void Add(string pane, SourceText text, TextSpan span, string code, string message)
        {
            var pos = text.GetPosition(span.Start);
            issues.Add(new(pane, pos.Line, pos.Column, Math.Max(1, span.Length), code, message));
        }
        foreach (var d in doc.Diagnostics.Take(100))
            Add("sample", source, d.Span, d.Code, d.Message);
        var generated = SourceText.From(doc.Froglet ?? "", "preview.flet");
        if (doc.IsClean)
        {
            foreach (var d in SyntaxTree.Parse(generated).Diagnostics.Take(100))
                Add("output", generated, d.Span, d.Code, d.Message);
        }
        if (export)
        {
            if (issues.Count > 0 || !doc.IsClean)
                return Invalid();
            return Archive(file);
        }

        var tokens = doc.Tokens.Where(t => t.Kind != WorkbenchTokenKind.EndOfFile).Take(500)
            .Select(t => new { t.Name, t.SemanticType, offset = t.Span.Start, text = t.Text[..Math.Min(t.Text.Length, 80)], pos = source.GetPosition(t.Span.Start) });
        var links = doc.Map?.Segments.Where(s => s.Verbatim && s.Generated.Length > 0).Take(500)
            .Select(s => new { from = source.GetPosition(s.Source.Start), to = generated.GetPosition(s.Generated.Start),
                text = generated.ToString().Substring(s.Generated.Start, Math.Min(50, s.Generated.Length)) });
        int cursor = Math.Clamp(Cursor ?? source.Length, 0, source.Length);
        var suggestions = WorkbenchEditor.Complete(doc, cursor).Take(100);
        var expected = WorkbenchEditor.ExpectedAt(doc, cursor).Select(t => t.Terminal).Distinct().Take(50);
        return Encode(new { language.Id, language.Start, rules = language.Rules.Keys, issues, tokens, links,
            doc.Froglet, suggestions, expected, cursor = source.GetPosition(cursor),
            designer = Designer.Describe(language, index, Grammar) });
    }

    private string Archive(string file)
    {
        return Zip(new()
        {
            ["project.pad"] = $"project playground {{\n    include std\n    languages {{ {Extension} = \"language.fgram\" }}\n}}\n",
            ["language.fgram"] = Grammar,
            [file] = Sample,
            ["README.md"] = $"# Language playground\n\nRun from this directory with the Froglet CLI.\n\n    frog lower {file} --map\n"
        });
    }

    internal static string Zip(Dictionary<string, string> files)
    {
        using MemoryStream data = new();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }
        return Encode(new { archive = Convert.ToBase64String(data.ToArray()) });
    }
}
