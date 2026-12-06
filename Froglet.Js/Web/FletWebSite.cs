using System.Text;
using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.Hosting;

namespace Froglet.Js.Web;

/// <summary>
/// <c>frog build --target web &lt;site&gt;</c>: a site whose pages name their logic with
/// <c>&lt;script type="application/froglet" src="logic.flet"&gt;</c> (as LilyFrame runs them natively) made into plain
/// files any browser runs: each logic compiled to an ES module beside the page, the tag rewritten to load it through
/// <c>froglet-page.js</c>, every other file copied as it is.
/// </summary>
public static partial class FletWebSite
{
    /// <summary>The page runtime's file name in the built site.</summary>
    public const string PageRuntimeName = "froglet-page.js";

    /// <summary>The page runtime with only <paramref name="parts"/> of its optional parts, as a build writes it.</summary>
    public static string PageRuntimeWith(IEnumerable<string> parts) =>
        Shake(JsRuntimeLibrary.Resource("Froglet.Js.Web.froglet-page.js"), parts);

    /// <summary>The parts of the page runtime the build may leave out, with the effects that need each one.</summary>
    private static readonly char[] FieldSeparators = ['\t', '\n'];

    private static readonly (string Part, string[] Effects)[] PARTS =
    [
        ("timer", ["timer", "cancel"]),
        ("send", ["send"])
    ];

    /// <summary>The page runtime as shipped, every part in, comments and indentation removed.</summary>
    public static string PageRuntime =>
        Shake(JsRuntimeLibrary.Resource("Froglet.Js.Web.froglet-page.js"), ["effects", "timer", "send", "route", .. CHANNELS]);

    /// <summary>The channels other than the console a page may name (data-channel), each a part of the runtime.</summary>
    private static readonly string[] CHANNELS = ["post", "fetch", "ws"];

    /// <summary>The part of the page runtime a page's data-channel needs, or null for the console's and none's.</summary>
    public static string? ChannelPart(string? channel) =>
        channel is null ? null
        : channel == "post" ? "post"
        : channel.StartsWith("fetch:", StringComparison.Ordinal) ? "fetch"
        : channel.StartsWith("ws:", StringComparison.Ordinal) || channel.StartsWith("wss:", StringComparison.Ordinal) ? "ws"
        : null;

    /// <summary>
    /// The page runtime with only <paramref name="parts"/> of its optional parts ("timer", "send"), comments and
    /// indentation removed.
    /// </summary>
    public static string Shake(string source, IEnumerable<string> parts)
    {
        HashSet<string> keep = new(parts, StringComparer.Ordinal);
        StringBuilder output = new();
        // "//#if a b" keeps what follows when a or b is kept, up to its "//#end"; they nest.
        Stack<bool> kept = new();
        foreach (string raw in source.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = raw.TrimStart();
            if (line.StartsWith("//#if ", StringComparison.Ordinal))
            {
                kept.Push(line[6..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(keep.Contains));
                continue;
            }
            if (line.StartsWith("//#end", StringComparison.Ordinal))
            {
                if (kept.Count == 0)
                    throw new InvalidOperationException("The page runtime has an //#end without its //#if.");
                kept.Pop();
                continue;
            }
            if (kept.Contains(false) || line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                continue;
            output.Append(line).Append('\n');
        }
        return output.ToString();
    }

    /// <summary>The optional parts of the page runtime the logic's effects need, from its string constants.</summary>
    public static IEnumerable<string> PartsUsedBy(IEnumerable<string> stringConstants)
    {
        string[] constants = stringConstants.ToArray();
        foreach ((string part, string[] effects) in PARTS)
        {
            // An effect is named by a constant holding its name as a whole field: "timer\t…", "…\ntimer", "timer".
            if (constants.Any(constant => constant.Split(FieldSeparators).Intersect(effects, StringComparer.Ordinal).Any()))
            {
                yield return part;
            }
        }
    }

    [GeneratedRegex("""<script\b(?<attributes>[^>]*)>\s*</script\s*>""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptTag();

    [GeneratedRegex("""\b(?<name>[\w-]+)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s"'>]+))""", RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();

    /// <summary>Builds <paramref name="siteDirectory"/> into <paramref name="outputDirectory"/>.</summary>
    public static FletWebSiteResult Build(string siteDirectory, string outputDirectory, FletHost? host = null)
    {
        string site = Path.GetFullPath(siteDirectory);
        string output = Path.GetFullPath(outputDirectory);
        if (!Directory.Exists(site))
            throw new DirectoryNotFoundException($"No site at {site}.");
        if (output == site || IsInside(output, site))
            throw new ArgumentException("The built site must go to a folder outside the site.", nameof(outputDirectory));

        List<Diagnostic> diagnostics = [];
        List<string> written = [];
        Dictionary<string, FletWebCompilationResult> logic = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> parts = new(StringComparer.Ordinal);
        Dictionary<string, string> pages = new(StringComparer.Ordinal);
        bool failed = false;

        foreach (string file in Directory.EnumerateFiles(site, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(site, file);
            // A site's native build output and its Froglet sources do not ship.
            if (relative.StartsWith(".lily" + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                relative.EndsWith(".flet", StringComparison.OrdinalIgnoreCase))
                continue;
            string target = Path.Combine(output, relative);
            if (!relative.EndsWith(".html", StringComparison.OrdinalIgnoreCase) &&
                !relative.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
                written.Add(relative);
                continue;
            }

            string html = File.ReadAllText(file);
            string directory = Path.GetDirectoryName(file)!;
            string toRoot = Path.GetRelativePath(directory, site).Replace('\\', '/');
            string runtimePath = (toRoot == "." ? "" : toRoot + "/") + PageRuntimeName;
            int scripts = 0;
            string rewritten = ScriptTag().Replace(html, match =>
            {
                Dictionary<string, string> attributes = new(StringComparer.OrdinalIgnoreCase);
                foreach (Match attribute in Attribute().Matches(match.Groups["attributes"].Value))
                    attributes.TryAdd(attribute.Groups["name"].Value, attribute.Groups["value"].Value);
                if (!attributes.TryGetValue("type", out string? type) ||
                    !type.Trim().Equals("application/froglet", StringComparison.OrdinalIgnoreCase))
                    return match.Value;
                scripts++;
                if (!attributes.TryGetValue("src", out string? source) || !source.EndsWith(".flet", StringComparison.Ordinal) ||
                    source.Contains(':') || source.StartsWith('/'))
                {
                    diagnostics.Add(SiteError(file, "FLETJS011",
                        $"The page's Froglet script must name a .flet file beside the page (src=\"logic.flet\"), not '{source}'."));
                    failed = true;
                    return match.Value;
                }
                string flet = Path.GetFullPath(Path.Combine(directory, source));
                if (!logic.TryGetValue(flet, out FletWebCompilationResult? compiled))
                {
                    compiled = File.Exists(flet) || File.Exists(FletBuildTargets.ResolveSourceFile(flet, FletBuildTarget.Web))
                        ? FletWebCompiler.CompileFile(flet, host)
                        : null;
                    if (compiled is null)
                    {
                        diagnostics.Add(SiteError(file, "FLETJS011", $"The page's Froglet script {source} does not exist."));
                        failed = true;
                        return match.Value;
                    }
                    logic[flet] = compiled;
                    diagnostics.AddRange(compiled.Diagnostics);
                    if (!compiled.IsSuccess)
                    {
                        failed = true;
                        return match.Value;
                    }
                    if (compiled.UsesDom)
                    {
                        // A script: it sends through froglet.send when it calls send().
                        if (compiled.JavaScript!.Contains("$fl.send(", StringComparison.Ordinal))
                            parts.Add("send");
                    }
                    else
                    {
                        parts.Add("effects");
                        parts.UnionWith(PartsUsedBy(compiled.StringConstants));
                    }
                    string module = Path.ChangeExtension(Path.Combine(output, Path.GetRelativePath(site, flet)), ".js");
                    Directory.CreateDirectory(Path.GetDirectoryName(module)!);
                    File.WriteAllText(module, compiled.JavaScript, new UTF8Encoding(false));
                    written.Add(Path.GetRelativePath(output, module));
                }
                if (ChannelPart(attributes.GetValueOrDefault("data-channel")) is { } channel)
                    parts.Add(channel);
                // A route per channel (data-route-<channel>="post"…): each transport named is kept as data-channel's is.
                string[] routes = attributes.Keys.Where(IsRoute).Order(StringComparer.Ordinal).ToArray();
                foreach (string route in routes)
                {
                    if (ChannelPart(attributes[route]) is { } routed)
                        parts.Add(routed);
                }
                if (routes.Length > 0)
                    parts.Add("route");
                string logicPath = Path.ChangeExtension(source, ".js");
                StringBuilder tag = new();
                // The logic is fetched with the runtime, not after it (the runtime imports it once it has run).
                tag.Append("<link rel=\"modulepreload\" href=\"").Append(logicPath).Append("\">");
                tag.Append("<script type=\"module\" src=\"").Append(runtimePath).Append("\" data-froglet=\"").Append(logicPath).Append('"');
                foreach (string keep in new[] { "data-channel", "data-origin", "data-fetch-token" }.Concat(routes))
                {
                    if (attributes.TryGetValue(keep, out string? value))
                        tag.Append(' ').Append(keep).Append("=\"").Append(value.Replace("\"", "&quot;")).Append('"');
                }
                return tag.Append("></script>").ToString();
            });
            if (scripts > 1)
            {
                diagnostics.Add(SiteError(file, "FLETJS011", $"The page names {scripts} Froglet scripts; one page has one logic."));
                failed = true;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, rewritten, new UTF8Encoding(false));
            written.Add(relative);
            if (scripts > 0)
                pages[relative] = runtimePath;
        }

        string runtime = "";
        if (pages.Count > 0 && !failed)
        {
            runtime = Shake(JsRuntimeLibrary.Resource("Froglet.Js.Web.froglet-page.js"), parts);
            File.WriteAllText(Path.Combine(output, PageRuntimeName), runtime, new UTF8Encoding(false));
            written.Add(PageRuntimeName);
        }
        return new FletWebSiteResult(!failed, diagnostics, written, parts.Order(StringComparer.Ordinal).ToArray(), runtime,
            logic.Values.Where(result => result.IsSuccess).Select(result => result.JavaScript!).ToArray());
    }

    /// <summary>
    /// Whether a script attribute routes one channel (<c>data-route-&lt;channel&gt;</c>, the channel's name of letters,
    /// digits, <c>-</c>, <c>_</c> or <c>.</c>): the page runtime sends that channel's messages there.
    /// </summary>
    public static bool IsRoute(string attribute) =>
        attribute.StartsWith("data-route-", StringComparison.OrdinalIgnoreCase) && attribute.Length > 11 &&
        attribute.Skip(11).All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool IsInside(string path, string directory) =>
        path.StartsWith(directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static Diagnostic SiteError(string file, string code, string message) =>
        new(code, message, file, default, default);
}

/// <summary>What a site's web build wrote, or why it failed.</summary>
/// <param name="Success">Whether every page's logic compiled.</param>
/// <param name="Diagnostics">The compiler's and the build's diagnostics.</param>
/// <param name="Files">The files written, relative to the output folder.</param>
/// <param name="RuntimeParts">The optional parts of the page runtime kept ("send", "timer", "route" when a page routes a channel, and a channel's: "post", "fetch", "ws").</param>
/// <param name="PageRuntime">The page runtime written, or "" when no page has logic.</param>
/// <param name="Modules">The compiled logic modules.</param>
public sealed record FletWebSiteResult(
    bool Success,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> RuntimeParts,
    string PageRuntime,
    IReadOnlyList<string> Modules);
