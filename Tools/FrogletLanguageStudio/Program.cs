using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Syntax;
using Froglet.Text;
using Froglet.Workbench;
using Microsoft.Extensions.FileProviders;

int port = 51739;
int flag = Array.IndexOf(args, "--port");
if (flag >= 0 && (!int.TryParse(args.ElementAtOrDefault(flag + 1), out port) || port is < 0 or > 65535))
    throw new ArgumentException("Expected --port 0..65535");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.UseUrls($"http://127.0.0.1:{port}").ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 2 * 1024 * 1024);
var app = builder.Build();
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (request.Host.Host != "127.0.0.1" || request.Host.Port != context.Connection.LocalPort ||
        (request.Headers.Origin.Count != 0 && request.Headers.Origin != $"http://{request.Host}"))
    {
        context.Response.StatusCode = 403;
        return;
    }
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'self'; img-src 'self' data:";
    context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "wwwroot")),
    ServeUnknownFileTypes = true, DefaultContentType = "text/plain"
});
app.MapPost("/preview", (Draft draft) => draft.Process(false));
app.MapPost("/export", (Draft draft) => draft.Process(true));
await app.StartAsync();
string url = app.Urls.Single();
Console.WriteLine($"Ribbit Language Studio   {url}");
if (!args.Contains("--no-browser"))
    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
await app.WaitForShutdownAsync();

record Issue(string Pane, int Line, int Column, int Length, string Code, string Message);

record Draft(string Grammar, string Sample, string Extension, string Filename, int? Cursor = null)
{
    public IResult Process(bool export)
    {
        List<Issue> issues = [];
        IResult Invalid() => export ? Results.BadRequest(new { issues }) : Results.Ok(new { issues });
        if (Grammar is null || Sample is null || Extension is null || Filename is null ||
            !Regex.IsMatch(Extension, @"\A[a-z][a-z0-9_]{0,30}\z") ||
            !Regex.IsMatch(Filename, @"\A[a-zA-Z_][a-zA-Z0-9_]{0,47}\z") ||
            Extension is "fgram" or "pad" or "flet" || Regex.IsMatch(Filename, @"(?i)^(con|prn|aux|nul|com\d|lpt\d)$"))
        {
            issues.Add(new("settings", 1, 1, 1, "NAME", "Choose a simple sample name and a lowercase extension such as loot."));
            return Invalid();
        }

        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        LanguageDeclaration language;
        try
        {
            language = FgramReader.Read(Grammar, Path.Combine(folder, "language.fgram"), folder, ["." + Extension]);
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
        return Results.Ok(new { language.Id, language.Start, rules = language.Rules.Keys, issues, tokens, links,
            doc.Froglet, suggestions, expected, cursor = source.GetPosition(cursor) });
    }

    private IResult Archive(string file)
    {
        using MemoryStream data = new();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Write(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            Write("project.pad", $"project playground {{\n    include std\n    languages {{ {Extension} = \"language.fgram\" }}\n}}\n");
            Write("language.fgram", Grammar);
            Write(file, Sample);
            Write("README.md", $"# Language playground\n\nRun from this directory with the Froglet CLI.\n\n    frog lower {file} --map\n");
        }
        return Results.File(data.ToArray(), "application/zip", $"{Filename}-{Extension}.zip");
    }
}
