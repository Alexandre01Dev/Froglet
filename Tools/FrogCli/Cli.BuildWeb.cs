using System.Text;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Js.Web;
using Froglet.Packages;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── build --target web (browsers) ─────────────────────────────

    /// <summary>
    /// <c>frog build --target web [site | file.flet] [-o dir]</c>: a site whose pages name their logic with
    /// <c>&lt;script type="application/froglet" src="logic.flet"&gt;</c> made into plain HTML, CSS and JavaScript (each
    /// logic an ES module, the tag rewritten to load it through <c>froglet-page.js</c>); or one module compiled to
    /// <c>&lt;name&gt;.js</c>, its <c>export fun</c>s its exports. <c>name.web.flet</c> replaces <c>name.flet</c>.
    /// Docs/froglet/web.md is the contract.
    /// </summary>
    private int BuildWeb()
    {
        string input = Path.GetFullPath(_args.Positionals.FirstOrDefault() ?? Environment.CurrentDirectory);
        if (Directory.Exists(input))
        {
            string output = Path.GetFullPath(_args.Value("output") ?? Path.Combine(input, "..", Path.GetFileName(input) + "-web"));
            FletWebSiteResult site;
            try
            {
                site = FletWebSite.Build(input, output, FletWebCompiler.CreateHost(SourceModuleProviders()));
            }
            catch (ArgumentException exception)
            {
                throw new CliUsageException(exception.Message + " (-o <folder>)");
            }
            int errors = PrintDiagnostics(site.Diagnostics);
            if (!site.Success)
            {
                Fail(errors == 0 ? "The web build failed" : $"The web build failed: {FrogFormat.Count(errors, "error", "errors")}",
                    null, "frog explain <code> says why; Docs/froglet/web.md lists what the web build takes.");
                return FailureExitCode;
            }
            List<string> details = [];
            foreach (string file in site.Files.Where(file => file.EndsWith(".js", StringComparison.Ordinal)))
            {
                string path = Path.Combine(output, file);
                byte[] bytes = File.ReadAllBytes(path);
                details.Add($"{DisplayPath(path)}  {FrogFormat.Bytes(bytes.Length)} ({FrogFormat.Bytes(GzipSize(bytes))} gzipped)");
            }
            details.Add($"{FrogFormat.Count(site.Files.Count, "file", "files")} written to {DisplayPath(output)}");
            if (site.PageRuntime.Length > 0)
            {
                details.Add("page runtime parts: " +
                    (site.RuntimeParts.Count == 0 ? "none (text, attributes and logs only)" : string.Join(", ", site.RuntimeParts)));
            }
            Succeed("Built the site for the web", details);
            return 0;
        }

        if (!File.Exists(input))
            throw new FrogPackageException($"Nothing to build at '{DisplayPath(input)}': give a site folder or a .flet file.");
        if (!input.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) && !Froglet.Lexing.Lexer.IsMarkupFile(input))
            throw new CliUsageException($"'{DisplayPath(input)}' is not a Froglet file (.flet, .fletx) nor a site folder.");
        // --entry: the function called after the top-level code, as frog run --entry calls it on every other backend.
        // --dev: the evaluation console's agent and every function kept (Docs/froglet/web.md, "Dev eval"); never shipped.
        FletWebCompilationResult module = FletWebCompiler.CompileFile(input, FletWebCompiler.CreateHost(SourceModuleProviders()),
            _args.Value("entry"), dev: _args.Flag("dev"));
        int moduleErrors = PrintDiagnostics(module.Diagnostics);
        if (!module.IsSuccess)
        {
            Fail(moduleErrors == 0 ? "The web build failed" : $"The web build failed: {FrogFormat.Count(moduleErrors, "error", "errors")}",
                null, "frog explain <code> says why; Docs/froglet/web.md lists what the web build takes.");
            return FailureExitCode;
        }
        string folder = Path.GetFullPath(_args.Value("output") ?? Path.Combine(Path.GetDirectoryName(input)!, "build", "web"));
        Directory.CreateDirectory(folder);
        string name = Path.GetFileNameWithoutExtension(input);
        if (name.EndsWith(".web", StringComparison.Ordinal))
            name = name[..^4];
        string target = Path.Combine(folder, name + ".js");
        byte[] code = new UTF8Encoding(false).GetBytes(module.JavaScript!);
        File.WriteAllBytes(target, code);
        Succeed("Built the module for the web",
        [
            $"{DisplayPath(target)}  {FrogFormat.Bytes(code.Length)} ({FrogFormat.Bytes(GzipSize(code))} gzipped)",
            $"{FrogFormat.Count(module.Exports.Count, "function", "functions")} exported: {string.Join(", ", module.Exports)}",
            $"from {DisplayPath(module.SourcePath)}"
        ]);
        return 0;
    }

    private static long GzipSize(byte[] bytes)
    {
        using MemoryStream compressed = new();
        using (System.IO.Compression.GZipStream gzip = new(compressed, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
            gzip.Write(bytes);
        return compressed.Length;
    }
}
