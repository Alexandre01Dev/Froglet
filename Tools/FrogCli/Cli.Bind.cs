using Froglet.Packages;
using Froglet.Packages.Native.Bind;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── bind ─────────────────────────────

    /// <summary>
    /// <c>frog bind &lt;header…&gt; --lang c|c++|rust --lib &lt;name&gt; --out &lt;folder&gt;</c>: writes a package skeleton for a
    /// foreign library (Froglet.Packages.Native.Bind.FrogBind); <c>--check</c> verifies a committed one.
    /// </summary>
    private async Task<int> Bind()
    {
        BindCommandLine line = BindCommandLine.Parse(_args.BindArguments);
        string output = line.Output ?? (line.Check || !line.HasSettings ? "." : throw new CliUsageException(
            "frog bind needs --out <folder>: the package folder it writes (created if missing)."));
        string folder = Path.GetFullPath(output);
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

            string? rulesText = line.Rules is { } rules ? await File.ReadAllTextAsync(rules) : null;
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
    public List<string> Prefixes { get; } = [];
    public List<string> IncludeDirectories { get; } = [];
    public List<string> Defines { get; } = [];
    public string? Output { get; private set; }
    public string? Rules { get; private set; }
    public string? Clang { get; private set; }
    public string? Crate { get; private set; }
    public string? CratePath { get; private set; }
    public string? CrateVersion { get; private set; }
    public bool Check { get; private set; }

    public bool HasSettings => Headers.Count > 0 || Language is not null || Library is not null || Prefixes.Count > 0 ||
                               IncludeDirectories.Count > 0 || Defines.Count > 0 || Crate is not null;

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
                case "--prefix": line.Prefixes.Add(Next()); break;
                case "--out" or "-o": line.Output = Next(); break;
                case "--rules": line.Rules = Next(); break;
                case "--clang": line.Clang = Next(); break;
                case "--crate": line.Crate = Next(); break;
                case "--crate-path": line.CratePath = Next(); break;
                case "--crate-version": line.CrateVersion = Next(); break;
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
                : FrogBindSettings.TryParseLanguage(Language, out FrogBindLanguage language) ? language
                : throw new CliUsageException($"unknown language '{Language}': --lang c, c++ or rust."),
            Library = Library ?? from.Library,
            Crate = Crate ?? from.Crate,
            CratePath = CratePath ?? (Crate is null ? from.CratePath : null),
            CrateVersion = CrateVersion ?? (Crate is null ? from.CrateVersion : null)
        };
        // A header named on the command line is written relative to the package folder, as bind.rules keeps it.
        string folder = Path.GetFullPath(Output ?? ".");
        settings.Headers.AddRange(Headers.Count > 0 ? Headers.Select(header => Relative(header, folder)) : from.Headers);
        settings.Prefixes.AddRange(Prefixes.Count > 0 ? Prefixes : from.Prefixes);
        settings.IncludeDirectories.AddRange(IncludeDirectories.Count > 0 ? IncludeDirectories.Select(directory => Relative(directory, folder)) : from.IncludeDirectories);
        settings.Defines.AddRange(Defines.Count > 0 ? Defines : from.Defines);
        if (settings.CratePath is { } path && CratePath is not null)
            settings.CratePath = Relative(path, folder);
        return settings;
    }

    /// <summary>A path inside the package folder relative to it; anything else absolute (a system header stays /usr/include/…).</summary>
    private static string Relative(string path, string folder)
    {
        if (FrogBindSettings.IsSystemHeader(path))
            return path;
        string full = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(folder, full).Replace('\\', '/');
        return relative.StartsWith("../../", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? full.Replace('\\', '/') : relative;
    }
}
