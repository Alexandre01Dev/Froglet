using System.Text.RegularExpressions;
using Froglet.ProjectSystem;
using System.Text;
using Froglet.Extensions;

namespace Froglet.Packages.Native.Bind;

/// <summary>One file of a generated package, and whether frog bind owns it (rewritten every run) or the author does.</summary>
public sealed record BindFile(string Path, string Text, bool Regenerated);

/// <summary>What a run of frog bind produced: the files, the plan behind them, and notes for the author.</summary>
public sealed class BindOutput
{
    public required BindPlan Plan { get; init; }

    public required List<BindFile> Files { get; init; }

    public string? AbiCheckPath { get; init; }

    /// <summary>The project.pad entries of the libraries the binding loads (<see cref="BindWriter.NativeEntries"/>).</summary>
    public List<string> NativeEntries { get; init; } = [];
}

/// <summary>What <c>frog bind --check</c> found.</summary>
public sealed class BindCheckReport
{
    /// <summary>Files whose committed text differs from what frog bind writes now, with the first differing line.</summary>
    public List<(string Path, string Difference)> Stale { get; } = [];

    /// <summary>The compiler's complaints about abi_check or the shim, or empty when both compile.</summary>
    public List<string> AbiFailures { get; } = [];

    /// <summary>Requirements of the manifest that are missing (capabilities ffi, the native line).</summary>
    public List<string> ManifestProblems { get; } = [];

    public bool Passed => Stale.Count == 0 && AbiFailures.Count == 0 && ManifestProblems.Count == 0;
}

/// <summary>
/// <c>frog bind</c>: an offline generator that writes a Froglet package skeleton for a C or C++ library without
/// touching the library. Everything it writes is plain text the author commits and reviews; clang runs only here, on
/// the author's machine, never when the package is used.
/// </summary>
/// <remarks>
/// The output is deterministic — sorted, with no date, host or absolute path the settings did not name — so a run on
/// unchanged headers rewrites the same bytes, and <see cref="CheckAsync"/> can say the committed binding is current.
/// </remarks>
public sealed class FrogBind(string packageDirectory, ClangTool clang)
{
    public string PackageDirectory { get; } = Path.GetFullPath(packageDirectory);

    /// <summary>
    /// Reads the rules (<paramref name="rulesText"/>, or the package's bind.rules), applies <paramref name="overrides"/>
    /// (the command line's settings, when given), and computes every file of the binding without writing any.
    /// </summary>
    public async Task<BindOutput> GenerateAsync(string? rulesText, FrogBindSettings? overrides, CancellationToken cancellationToken)
    {
        string rulesPath = Path.Combine(PackageDirectory, FrogBindRules.FileName);
        rulesText ??= File.Exists(rulesPath) ? await File.ReadAllTextAsync(rulesPath, cancellationToken).ConfigureAwait(false) : "";
        FrogBindRules rules = FrogBindRules.Parse(rulesText);
        ThrowOnDiagnostics(rules);
        FrogBindSettings settings = overrides ?? rules.Settings;
        List<string> authorLines = overrides is null
            ? rules.AuthorLines
            : FrogBindRules.WithSettings(rules.AuthorLines.Count == 0 ? DefaultRulesHeader() : rules.AuthorLines, settings);
        Validate(settings);
        await ResolveSystemHeadersAsync(settings, cancellationToken).ConfigureAwait(false);

        BindPlan plan;
        if (settings.Language == FrogBindLanguage.Cpp)
        {
            CppModel cpp = await new CppHeaderReader(clang, settings, PackageDirectory).ReadAsync(rules, cancellationToken).ConfigureAwait(false);
            plan = new CppBindPlanner(settings, rules, cpp).Plan();
        }
        else
        {
            CHeaderModel model = await new CHeaderReader(clang, settings, PackageDirectory).ReadAsync(cancellationToken).ConfigureAwait(false);
            plan = new CBindPlanner(settings, rules, model).Plan();
        }
        ThrowOnDiagnostics(rules);

        BindWriter writer = new(settings, plan, PackageDirectory);
        List<BindFile> files = [.. writer.Files()];
        files.Add(new BindFile(FrogBindRules.FileName, FrogBindRules.Render(authorLines, plan.Decisions), true));
        return new BindOutput { Plan = plan, Files = files, AbiCheckPath = writer.AbiCheckName, NativeEntries = [.. writer.NativeEntries()] };
    }

    /// <summary>Writes the files: the regenerated ones always, the author's (manifest, facade) only when missing.</summary>
    public async Task<List<(string Path, string What)>> WriteAsync(BindOutput output, CancellationToken cancellationToken)
    {
        List<(string, string)> written = [];
        foreach (BindFile file in output.Files)
        {
            string path = Path.Combine(PackageDirectory, file.Path);
            // The author's manifest may still carry its former name (froglet.fletproj): it is theirs all the same.
            bool exists = File.Exists(path) || file.Path == BindWriter.ManifestName && FletProjectManifest.ExistsIn(PackageDirectory);
            if (!file.Regenerated && exists)
            {
                if (file.Path != BindWriter.ManifestName)
                {
                    written.Add((file.Path, "kept (yours)"));
                    continue;
                }
                // The manifest is the author's, but a library the binding now loads must be in it: say which.
                BindCheckReport manifest = new();
                CheckManifest(output, manifest);
                string name = Path.GetFileName(FletProjectManifest.FindIn(PackageDirectory)!);
                written.Add((name, manifest.ManifestProblems.Count == 0 ? "kept (yours)"
                    // Each problem starts with the manifest's name, which the line already gives.
                    : "kept (yours); " + string.Join("; ", manifest.ManifestProblems.Select(problem => "it" + problem[name.Length..]))));
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (exists && await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false) == file.Text)
            {
                written.Add((file.Path, "unchanged"));
                continue;
            }
            await File.WriteAllTextAsync(path, file.Text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            written.Add((file.Path, exists ? "updated" : "written"));
        }
        // A shim no longer needed is removed, so a stale one never builds.
        foreach (string stale in (string[])["shim/shim.c", "shim/shim.cpp"])
        {
            string path = Path.Combine(PackageDirectory, stale);
            if (File.Exists(path) && output.Files.All(file => file.Path != stale) && IsGenerated(path))
            {
                File.Delete(path);
                written.Add((stale, "removed"));
            }
        }
        return written;
    }

    private static bool IsGenerated(string path) =>
        File.ReadLines(path).Take(3).Any(line => line.Contains("frog bind", StringComparison.Ordinal));

    /// <summary>
    /// Regenerates the binding in memory and compares it with the files on disk, then compiles abi_check (and the shim)
    /// against the real headers. Either failing means the committed binding no longer matches the library.
    /// </summary>
    public async Task<BindCheckReport> CheckAsync(CancellationToken cancellationToken)
    {
        BindCheckReport report = new();
        string rulesPath = Path.Combine(PackageDirectory, FrogBindRules.FileName);
        if (!File.Exists(rulesPath))
            throw new FrogBindException($"{Display(rulesPath)} does not exist: this folder was not made by frog bind.",
                "Run frog bind <header> --lang c --lib <name> --out <folder> first.");
        BindOutput output = await GenerateAsync(null, null, cancellationToken).ConfigureAwait(false);
        foreach (BindFile file in output.Files.Where(file => file.Regenerated))
        {
            string path = Path.Combine(PackageDirectory, file.Path);
            if (!File.Exists(path))
            {
                report.Stale.Add((file.Path, "missing"));
                continue;
            }
            string committed = (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Replace("\r\n", "\n");
            if (committed != file.Text)
                report.Stale.Add((file.Path, FirstDifference(committed, file.Text)));
        }
        CheckManifest(output, report);
        await CompileChecksAsync(output, report, cancellationToken).ConfigureAwait(false);
        return report;
    }

    private void CheckManifest(BindOutput output, BindCheckReport report)
    {
        string? path = FletProjectManifest.FindIn(PackageDirectory);
        if (path is null)
        {
            report.ManifestProblems.Add($"{BindWriter.ManifestName} is missing");
            return;
        }
        string name = Path.GetFileName(path);
        string text = File.ReadAllText(path).Replace("\r\n", "\n");
        // A manifest still in the line format is read as frog migrate would write it.
        if (!FletManifestSyntax.IsBlock(text) && FletManifestMigration.Migrate(text, path).Text is { } migrated)
            text = migrated;
        string[] lines = text.Split('\n').Select(line => Regex.Replace(line.Split("//")[0].Trim(), @"\s+", " ")).ToArray();
        if (!lines.Any(line => Regex.IsMatch(line, @"^capabilities\b.*\bffi\b")))
            report.ManifestProblems.Add($"{name} does not declare 'capabilities ffi'");
        string compact = Compact(string.Concat(lines));
        foreach (string entry in output.NativeEntries)
        {
            // A plain 'native lib' is met by any entry for that library, a line or a block (native lib { linux-x64 = … }).
            bool present = entry.Contains('{')
                ? compact.Contains(Compact(entry), StringComparison.Ordinal)
                : lines.Any(line => line == entry.Trim() || line.StartsWith(entry.Trim() + " ", StringComparison.Ordinal) ||
                                    line.StartsWith(entry.Trim() + "{", StringComparison.Ordinal));
            if (!present)
                report.ManifestProblems.Add($"{name} lacks the library frog bind writes as: {Regex.Replace(entry.Trim(), @"\s+", " ")}");
        }
    }

    /// <summary>The text without blanks or commas, so that layout does not count.</summary>
    private static string Compact(string text) => Regex.Replace(text, @"[\s,]+", "");

    private async Task CompileChecksAsync(BindOutput output, BindCheckReport report, CancellationToken cancellationToken)
    {
        FrogBindSettings settings = output.Plan.Settings;
        bool cpp = settings.Language == FrogBindLanguage.Cpp;
        string include = Directory.CreateTempSubdirectory("frog-bind-check").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(include, FrogNativeBuilder.BoundaryHeaderName), FrogNativeBuilder.BoundaryHeader,
                cancellationToken).ConfigureAwait(false);
            List<string> common = ["-fsyntax-only", "-Wall", "-Wextra", "-Werror", "-I", include, "-I", PackageDirectory];
            foreach (string directory in settings.IncludeDirectories)
                common.Add("-I" + Path.GetFullPath(directory, PackageDirectory));
            foreach (string define in settings.Defines)
                common.Add("-D" + define);
            List<string> language = cpp ? ["-x", "c++", CppHeaderReader.Standard] : ["-x", "c", "-std=c11"];
            if (output.AbiCheckPath is { } abi)
            {
                string path = Path.Combine(PackageDirectory, abi);
                FrogProcessResult result = await clang.RunAsync(cpp, [.. language, .. common, path], PackageDirectory, cancellationToken,
                    allowFailure: true).ConfigureAwait(false);
                if (result.ExitCode != 0)
                    report.AbiFailures.Add($"{abi} does not compile against the headers:\n{result.Error.Trim()}");
            }
            if (output.Files.FirstOrDefault(file => file.Path.StartsWith("shim/", StringComparison.Ordinal)) is { } shim)
            {
                string path = Path.Combine(PackageDirectory, shim.Path);
                // As frog install builds it: the native line's definitions and the shim's own folder, nothing else.
                List<string> shimArguments = [.. language, "-fsyntax-only", "-Wall", "-Wextra", "-Werror", "-I", include,
                    "-I", Path.GetDirectoryName(path)!, .. settings.Defines.Select(define => "-D" + define), path];
                FrogProcessResult result = await clang.RunAsync(cpp, shimArguments,
                    PackageDirectory, cancellationToken, allowFailure: true).ConfigureAwait(false);
                if (result.ExitCode != 0)
                    report.AbiFailures.Add($"{shim.Path} does not compile with -Wall -Wextra -Werror:\n{result.Error.Trim()}");
            }
        }
        finally
        {
            try
            {
                Directory.Delete(include, recursive: true);
            }
            catch (IOException)
            {
                // Left behind: not a failure.
            }
        }
    }

    private static string FirstDifference(string committed, string generated)
    {
        string[] a = committed.Split('\n');
        string[] b = generated.Split('\n');
        for (int index = 0; index < Math.Max(a.Length, b.Length); index++)
        {
            string left = index < a.Length ? a[index] : "(end of file)";
            string right = index < b.Length ? b[index] : "(end of file)";
            if (left != right)
                return $"line {index + 1}: committed '{Clip(left)}', the headers now give '{Clip(right)}'";
        }
        return "line endings differ";
    }

    private static string Clip(string text) => text.Length <= 110 ? text : text[..107] + "...";

    private string Display(string path) => System.IO.Path.GetRelativePath(Environment.CurrentDirectory, path);

    private static void ThrowOnDiagnostics(FrogBindRules rules)
    {
        if (rules.Diagnostics.Count == 0)
            return;
        throw new FrogBindRulesException(rules.Diagnostics.OrderBy(d => d.Line).ThenBy(d => d.Column).ToList());
    }

    /// <summary>Asks clang where each <c>&lt;name.h&gt;</c> header is, with the binding's include folders and defines.</summary>
    private async Task ResolveSystemHeadersAsync(FrogBindSettings settings, CancellationToken cancellationToken)
    {
        List<string> system = settings.Headers.Where(FrogBindSettings.IsSystemHeader).ToList();
        if (system.Count == 0)
            return;
        bool cpp = settings.Language == FrogBindLanguage.Cpp;
        string work = Directory.CreateTempSubdirectory("frog-bind-headers").FullName;
        try
        {
            foreach (string header in system)
            {
                string probe = Path.Combine(work, cpp ? "find.cpp" : "find.c");
                await File.WriteAllTextAsync(probe, $"#include {header}\n", cancellationToken).ConfigureAwait(false);
                List<string> arguments = [.. cpp ? new[] { "-x", "c++", CppHeaderReader.Standard } : ["-x", "c", "-std=c11"], "-fsyntax-only", "-H"];
                arguments.AddRange(settings.IncludeDirectories.Select(directory => "-I" + Path.GetFullPath(directory, PackageDirectory)));
                arguments.AddRange(settings.Defines.Select(define => "-D" + define));
                arguments.Add(probe);
                FrogProcessResult result = await clang.RunAsync(cpp, arguments, work, cancellationToken, allowFailure: true).ConfigureAwait(false);
                // -H prints every included file, one dot per level: the first top-level one is the header itself.
                string? found = result.Error.Split('\n').FirstOrDefault(line => line.StartsWith(". ", StringComparison.Ordinal))?[2..].Trim();
                if (result.ExitCode != 0 || found is null)
                {
                    throw new FrogBindException($"clang does not find {header} on its include path.",
                        "Install the library's development headers, or name their folder with -I <folder> (an 'includedir' line).");
                }
                settings.SystemHeaderPaths[header] = Path.GetFullPath(found);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A temporary folder left behind is not a failure.
            }
        }
    }

    private static void Validate(FrogBindSettings settings)
    {
        if (settings.Library.Length == 0)
            throw new FrogBindException("No library name: frog bind needs --lib <name> (or a 'lib' line in bind.rules).",
                "The name is what extern \"<name>\" loads: the file libNAME.so, NAME.dll or libNAME.dylib.");
        if (!FrogBindRules.CIdentifier().IsMatch(settings.Library))
            throw new FrogBindException($"'{settings.Library}' is not a library name: letters, digits and underscores.");
        if (settings.Headers.Count == 0)
            throw new FrogBindException("No header to read: give one or more headers (frog bind sqlite3.h --lang c --lib sqlite3 --out sqlite).");
    }

    private static List<string> DefaultRulesHeader() =>
    [
        "# bind.rules — what frog bind reads to write this package, and the author's overrides of its defaults.",
        "# Run 'frog bind --out .' after a change; 'frog bind --check --out .' fails when the files are out of date.",
        "# Rules: handle <C type> <Name> close <fn> | free <fn> <release> | borrowed <fn> | owned <fn> | skip <name>",
        "#        rename <C name> <name> | param <fn> <parameter> <Froglet type> | implementation <MACRO>",
        "#        macro NAME(<name>: <C type>, ...): <C type> | instantiate <template<args>> as <name> | overload <signature> <suffix>"
    ];

    /// <summary>The package's manifest line version, for <see cref="BindWriter"/>.</summary>
    internal static string LanguageVersion => FletLanguageVersion.Current.ToString(2);
}

/// <summary>A rules file that frog bind refused, with every precise diagnostic.</summary>
public sealed class FrogBindRulesException(IReadOnlyList<BindDiagnostic> diagnostics)
    : Exception(string.Join("\n", diagnostics))
{
    public IReadOnlyList<BindDiagnostic> Diagnostics { get; } = diagnostics;
}
