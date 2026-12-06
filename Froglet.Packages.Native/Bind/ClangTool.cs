using System.Text.Json;
using System.Text.RegularExpressions;

namespace Froglet.Packages.Native.Bind;

/// <summary>
/// clang, as frog bind runs it: on the author's machine only, offline, with an argument list (never a shell line).
/// Only the author running <c>frog bind</c> needs it; the package it writes is plain Froglet, C and C++.
/// </summary>
public sealed partial class ClangTool
{
    public const string Variable = "FROGLET_CLANG";

    private readonly string _c;
    private readonly string _cxx;

    private ClangTool(string c, string cxx)
    {
        _c = c;
        _cxx = cxx;
    }

    public string CPath => _c;

    public string CxxPath => _cxx;

    /// <summary>
    /// clang: <paramref name="explicitPath"/> (<c>--clang</c>), else <c>FROGLET_CLANG</c>, else <c>clang</c> on PATH.
    /// gcc cannot dump a JSON AST, so it is never a fallback.
    /// </summary>
    public static ClangTool Find(string? explicitPath)
    {
        string? named = !string.IsNullOrWhiteSpace(explicitPath) ? explicitPath
            : Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } configured ? configured : null;
        string? c = named is not null ? FrogNativeTools.ResolveExecutable(named) : FrogNativeTools.ResolveExecutable("clang");
        if (c is null)
        {
            throw new FrogBindException(
                named is null ? "frog bind reads headers with clang, and clang was not found on PATH."
                    : $"The clang named by {(explicitPath is null ? Variable : "--clang")} ('{named}') was not found.",
                "Install clang (only the author running frog bind needs it; the package's users do not), or name it with --clang <path>.");
        }
        string directory = Path.GetDirectoryName(c)!;
        string name = Path.GetFileNameWithoutExtension(c);
        string extension = Path.GetExtension(c);
        string sibling = Path.Combine(directory, name.Replace("clang", "clang++") + extension);
        return new ClangTool(c, File.Exists(sibling) ? sibling : c);
    }

    /// <summary>Runs clang in <paramref name="directory"/>; a failure is a <see cref="FrogBindException"/> quoting clang.</summary>
    public async Task<FrogProcessResult> RunAsync(bool cpp, IEnumerable<string> arguments, string directory,
        CancellationToken cancellationToken, bool allowFailure = false)
    {
        List<string> all = [.. arguments];
        FrogProcessResult result = await FrogProcess.RunAsync(cpp ? _cxx : _c, all, directory, TimeSpan.FromMinutes(5),
            new Dictionary<string, string> { ["LC_ALL"] = "C" }, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 && !allowFailure)
        {
            throw new FrogBindException(
                $"clang could not read the headers:\n{Indent(Truncate(result.Error.Trim(), 4000))}",
                "frog bind reads the headers exactly as a compiler would: give the include folders (-I) and definitions (-D) they need.");
        }
        return result;
    }

    /// <summary>The line numbers of a probe file clang reported an error on.</summary>
    public static HashSet<int> ErrorLines(string stderr, string probeName)
    {
        HashSet<int> lines = [];
        foreach (Match match in ErrorLinePattern().Matches(stderr))
        {
            if (Path.GetFileName(match.Groups["file"].Value) == probeName)
                lines.Add(int.Parse(match.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture));
        }
        return lines;
    }

    [GeneratedRegex(@"^(?<file>[^\s:][^:]*):(?<line>\d+):\d+: (?:fatal )?error:", RegexOptions.Multiline)]
    private static partial Regex ErrorLinePattern();

    private static string Indent(string text) => string.Join("\n", text.Split('\n').Select(line => "  " + line));

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length] + " …";

    /// <summary>
    /// Every top-level declaration of a JSON AST with the file it is in. clang writes a location's file only when it
    /// differs from the previous location printed, in document order, so the file in effect is tracked through every
    /// location of every node, nested ones included.
    /// </summary>
    public static IEnumerable<(JsonElement Node, string? File)> TopLevel(JsonElement translationUnit)
    {
        string? current = null;
        if (!translationUnit.TryGetProperty("inner", out JsonElement inner))
            yield break;
        foreach (JsonElement node in inner.EnumerateArray())
        {
            string? file = null;
            if (node.TryGetProperty("loc", out JsonElement loc))
            {
                Track(loc, ref current);
                file = current;
            }
            foreach (JsonProperty property in node.EnumerateObject())
            {
                if (property.Name != "loc")
                    Track(property.Value, ref current);
            }
            yield return (node, file ?? current);
        }
    }

    /// <summary>The file in effect after <paramref name="element"/>, in document order.</summary>
    public static void Track(JsonElement element, ref string? current)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (property.Name == "includedFrom")
                        continue;
                    if (property.Name == "file" && property.Value.ValueKind == JsonValueKind.String)
                        current = property.Value.GetString();
                    else
                        Track(property.Value, ref current);
                }
                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                    Track(item, ref current);
                break;
        }
    }
}

/// <summary>A failure of frog bind the author can act on: what went wrong, and what to do.</summary>
public sealed class FrogBindException(string message, string? hint = null) : Exception(message)
{
    public string? Hint { get; } = hint;
}
