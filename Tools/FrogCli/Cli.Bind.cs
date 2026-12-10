using Froglet.Packages;
using Froglet.Packages.Native.Bind;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── bind ─────────────────────────────

    /// <summary>
    /// <c>frog bind &lt;header…&gt; --lang c|c++ --lib &lt;name&gt; --out &lt;folder&gt;</c>: writes a package skeleton for a
    /// foreign library (Froglet.Packages.Native.Bind.FrogBind); <c>--check</c> verifies a committed one.
    /// </summary>
    private async Task<int> Bind()
    {
        BindCommandLine line = BindCommandLine.Parse(_args.BindArguments);
        string output = line.Output ?? (line.Check || !line.HasSettings ? "." : throw new CliUsageException(
            "frog bind needs --out <folder>: the package folder it writes (created if missing)."));
        string folder = Path.GetFullPath(output);
        // clang reads C headers as the MSVC target: it needs the Windows SDK's include folders, as when compiling.
        Froglet.Tiering.FletMsvcEnvironment.Ensure();
        FrogBind bind = new(folder, ClangTool.Find(line.Clang));
        try
        {
            if (line.Check)
            {
                if (line.HasSettings)
                    throw new CliUsageException("frog bind --check reads its settings from bind.rules: give only --out <folder>.");
                BindCheckReport report = await bind.CheckAsync(CancellationToken.None);
                if (report.Passed)
                {
                    Succeed("The binding is current", [_out.Dim($"{RelativePath(folder)}: the files match the headers, and abi_check compiles.")]);
                    return 0;
                }
                List<string> details = [];
                details.AddRange(report.Stale.Select(stale => $"{stale.Path} is out of date ({stale.Difference})"));
                details.AddRange(report.ManifestProblems);
                details.AddRange(report.AbiFailures);
                Fail("The binding no longer matches the library", string.Join("\n", details),
                    report.Stale.Count > 0
                        ? "Run frog bind --out " + output + " to regenerate it, then review the diff."
                        : "A header changed under the binding: regenerate it, and review what changed.");
                return FailureExitCode;
            }

            // The folder's bind.rules when no --rules names another: a setting on the command line replaces its own,
            // and the rest of its settings (lib, header) still hold.
            string? rulesPath = line.Rules ?? (File.Exists(Path.Combine(folder, FrogBindRules.FileName)) ? Path.Combine(folder, FrogBindRules.FileName) : null);
            string? rulesText = rulesPath is not null ? await File.ReadAllTextAsync(rulesPath) : null;
            FrogBindSettings? settings = line.HasSettings ? line.Settings(rulesText) : null;
            BindOutput result = await bind.GenerateAsync(rulesText, settings, CancellationToken.None);
            List<(string Path, string What)> written = await bind.WriteAsync(result, CancellationToken.None);
            BindPlan plan = result.Plan;
            List<string> lines =
            [
                $"{plan.Functions.Count} functions, {plan.Handles.Count} handles, {plan.Constants.Count} constants, " +
                $"{plan.Records.Count} records; {plan.Skipped.Count} skipped (listed in {settings?.Library ?? plan.Settings.Library}_raw.flet)",
                .. written.Select(file => _out.Dim($"{file.Path}: {file.What}")),
                .. plan.Notes,
            ];
            Succeed($"Bound {plan.Settings.Library} into {RelativePath(folder)}", lines);
            return 0;
        }
        catch (FrogBindRulesException exception)
        {
            Fail("bind.rules has errors", string.Join("\n", exception.Diagnostics), "Fix the rules, then run frog bind again.");
            return FailureExitCode;
        }
        catch (FrogBindException exception)
        {
            Fail("frog bind failed", exception.Message, exception.Hint);
            return FailureExitCode;
        }
    }

}

/// <summary>The command line of <c>frog bind</c>, which takes compiler-style options.</summary>
internal sealed class BindCommandLine
{
    public List<string> Headers { get; } = [];
    public string? Language { get; private set; }
    public string? Library { get; private set; }
    public string? Package { get; private set; }
    public List<string> Prefixes { get; } = [];
    public List<string> IncludeDirectories { get; } = [];
    public List<string> Defines { get; } = [];
    public string? Output { get; private set; }
    public string? Rules { get; private set; }
    public string? Clang { get; private set; }
    public bool Check { get; private set; }

    public bool HasSettings => Headers.Count > 0 || Language is not null || Library is not null || Package is not null || Prefixes.Count > 0 ||
                               IncludeDirectories.Count > 0 || Defines.Count > 0;

    public static BindCommandLine Parse(IReadOnlyList<string> args)
    {
        BindCommandLine line = new();
        for (int index = 0; index < args.Count; index++)
        {
            string argument = args[index];
            string Next()
            {
                if (index + 1 >= args.Count || args[index + 1].Length == 0)
                    throw new CliUsageException($"option {argument} needs a value.");
                return args[++index];
            }
            switch (argument)
            {
                case "--lang": line.Language = Next(); break;
                case "--lib": line.Library = Next(); break;
                case "--package": line.Package = Next(); break;
                case "--prefix": line.Prefixes.Add(Next()); break;
                case "--out" or "-o": line.Output = Next(); break;
                case "--rules": line.Rules = Next(); break;
                case "--clang": line.Clang = Next(); break;
                case "--check": line.Check = true; break;
                case "--plain" or "--no-color": break;
                case "-I": line.IncludeDirectories.Add(Next()); break;
                case "-D": line.Defines.Add(Next()); break;
                default:
                    if (argument.StartsWith("-I", StringComparison.Ordinal) && argument.Length > 2)
                        line.IncludeDirectories.Add(argument[2..]);
                    else if (argument.StartsWith("-D", StringComparison.Ordinal) && argument.Length > 2)
                        line.Defines.Add(argument[2..]);
                    else if (argument.StartsWith('-'))
                        throw new CliUsageException($"unknown option '{argument}' for frog bind.");
                    else
                        line.Headers.Add(argument);
                    break;
            }
        }
        return line;
    }

    /// <summary>The settings: those of the rules file, replaced by every one the command line gives.</summary>
    public FrogBindSettings Settings(string? rulesText)
    {
        FrogBindSettings from = rulesText is null ? new FrogBindSettings() : FrogBindRules.Parse(rulesText).Settings;
        FrogBindSettings settings = new()
        {
            Language = Language is null ? from.Language
                : Language.ToLowerInvariant() is "rust" or "rs" ? throw new CliUsageException(FrogBindRules.RustRefusal + ".")
                : FrogBindSettings.TryParseLanguage(Language, out FrogBindLanguage language) ? language
                : throw new CliUsageException($"unknown language '{Language}': --lang c or c++."),
            Library = Library ?? from.Library,
            Package = Package is null ? from.Package
                : FrogBindRules.PackageNamePattern().IsMatch(Package) ? Package
                : throw new CliUsageException($"'{Package}' is not a package name: words of letters, digits and underscores joined by '.' or '-' (owner.name).")
        };
        // A header named on the command line is written relative to the package folder, as bind.rules keeps it.
        string folder = Path.GetFullPath(Output ?? ".");
        settings.Headers.AddRange(Headers.Count > 0 ? Headers.Select(header => Relative(header, folder)) : from.Headers);
        settings.Prefixes.AddRange(Prefixes.Count > 0 ? Prefixes : from.Prefixes);
        settings.IncludeDirectories.AddRange(IncludeDirectories.Count > 0 ? IncludeDirectories.Select(directory => Relative(directory, folder)) : from.IncludeDirectories);
        settings.Defines.AddRange(Defines.Count > 0 ? Defines : from.Defines);
        return settings;
    }

    /// <summary>
    /// A path relative to the package folder, as bind.rules keeps it, so the rules name no folder of this machine; an
    /// absolute path only on another drive, where no relative path exists. A system header stays <c>&lt;name.h&gt;</c>.
    /// </summary>
    private static string Relative(string path, string folder)
    {
        if (FrogBindSettings.IsSystemHeader(path))
            return path;
        string full = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(folder, full).Replace('\\', '/');
        return Path.IsPathRooted(relative) ? full.Replace('\\', '/') : relative;
    }
}
