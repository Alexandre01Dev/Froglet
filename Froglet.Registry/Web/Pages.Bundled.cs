using System.Text;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;
using Froglet.Registry.Security;
using Microsoft.AspNetCore.Http;
using static Froglet.Registry.Web.SiteModels;

namespace Froglet.Registry.Web;

/// <summary>
/// The pages of the packages that ship with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md §7.3): their cards (a
/// <c>bundled</c> badge, the release that brings them), their page (how a program gets them in place of an install
/// command, their README, their files), every one of them (<c>/bundled</c>) and their owners' (<c>/users/std</c>).
/// </summary>
public sealed partial class Pages
{
    private static BundledPackages Bundled => BundledPackages.Shipped;

    /// <summary>How many bundled packages the home page shows before its link to all of them.</summary>
    public const int HomeBundledCount = 6;

    /// <summary>The cards of bundled packages: owned by std or froglet, at the Froglet release, no downloads.</summary>
    internal static List<Card> BundledCards(IEnumerable<FletBundledPackage> packages) =>
        packages.Select(package => new Card(package.Name, SafeUrl.Path("packages", package.Name), Bundled.FrogletVersion,
            package.Description, "", "", package.Owner, PackageOwner.Initial(package.Owner), PackageOwner.Tone(package.Owner),
            Bundled: true)).ToList();

    /// <summary><c>/bundled</c>: every package that ships with this Froglet release.</summary>
    public async Task<IResult> BundledList(HttpContext context)
    {
        BundledListModel model = new(await ChromeAsync(context), $"Ships with Froglet {Bundled.FrogletVersion}",
            "These packages come with Froglet itself: nothing to install, and their version is Froglet's. " +
            "A program uses them with an include line, as any library.", BundledCards(Bundled.All));
        return Show("Ships with Froglet", "BundledListPage", model);
    }

    /// <summary>The page of <c>std</c> or <c>froglet</c>: the toolchain's packages under that owner.</summary>
    private async Task<IResult> ToolchainOwner(HttpContext context, string owner)
    {
        BundledListModel model = new(await ChromeAsync(context), owner,
            $"Provided by the Froglet toolchain: the packages named {owner}.* ship with Froglet {Bundled.FrogletVersion}.",
            BundledCards(Bundled.OfOwner(owner)));
        return Show(owner, "BundledListPage", model);
    }

    /// <summary>
    /// The page of a bundled package. A version other than the release's is not found: a bundled package has only the
    /// version of the Froglet it ships with.
    /// </summary>
    private async Task<IResult> BundledPackage(HttpContext context, FletBundledPackage package, string? version)
    {
        if (version is not null && version != Bundled.FrogletVersion)
            return await NotFound(context, $"{package.Name} ships with Froglet {Bundled.FrogletVersion}; it has no version {version}.");
        string self = SafeUrl.Path("packages", package.Name);
        string tab = context.Request.Query["tab"].ToString() == "code" ? "code" : "readme";
        List<string> files = ShownFiles(package);
        List<Tab> tabs =
        [
            TabOf(self, "readme", tab, "book", "Readme", null),
            TabOf(self, "code", tab, "package", "Code", files.Count),
        ];
        (List<FileLink> links, CodeView? code) = tab == "code"
            ? BundledCode(self, package, files, context.Request.Query["file"].ToString())
            : ([], null);
        Md? readme = tab == "readme"
            ? SafeMarkdown.Model(Bundled.File(package, "README.md") ?? GeneratedReadme(package), new MarkdownLinks(null, null, null, null))
            : null;
        BundledMeta meta = new(
            $"Froglet {Bundled.FrogletVersion}",
            package.License,
            package.Capabilities.Select(capability => new Capability(capability, FletCapabilities.Describe(capability))).ToList(),
            package.Platforms.Count == 0 ? "every platform" : string.Join(", ", package.Platforms),
            FletBundledTiers.Describe(package),
            package.Modules, package.Aliases,
            new Link(package.Owner, SafeUrl.Path("users", package.Owner)),
            package.Keywords.Select(keyword => new Link(keyword, "/search?q=" + Uri.EscapeDataString(keyword))).ToList(),
            Docs.BundledDocs.Url(package.Name, Bundled.FrogletVersion));
        BundledModel model = new(await ChromeAsync(context), package.Name, Bundled.FrogletVersion,
            package.Kind.ToString().ToLowerInvariant(), package.Description, BundledPackages.HowToUse(package),
            BundledPackages.IncludeLine(package) ?? "", tabs, tab, readme, links, code, meta);
        return Show($"{package.Name} {Bundled.FrogletVersion}", "BundledPage", model);
    }

    /// <summary>The files the Code tab lists: the manifest first, then the rest by path.</summary>
    internal static List<string> ShownFiles(FletBundledPackage package) =>
        package.Files.OrderBy(path => path == FletProjectManifest.DefaultFileName ? 0 : 1)
            .ThenBy(path => path, StringComparer.Ordinal).ToList();

    /// <summary>The Code tab: the list of files and the one asked for (<paramref name="asked"/>, else the first).</summary>
    private static (List<FileLink> Links, CodeView? Code) BundledCode(string self, FletBundledPackage package,
        List<string> files, string asked)
    {
        if (files.Count == 0)
            return ([], null);
        string chosen = files.Contains(asked, StringComparer.Ordinal) ? asked : files[0];
        List<FileLink> links = files.Select(path => new FileLink(path,
            Format.Bytes(Encoding.UTF8.GetByteCount(Bundled.File(package, path) ?? "")),
            self + "?tab=code&file=" + Uri.EscapeDataString(path), path == chosen)).ToList();
        string content = Bundled.File(package, chosen) ?? "";
        int lines = content.Split('\n').Length - (content.EndsWith('\n') ? 1 : 0);
        Highlight.CodeLanguage? language = Highlight.CodeHighlighter.ForFile(chosen);
        bool coloured = language is not null && language.Engine != Highlight.CodeEngine.None;
        return (links, new CodeView("text", chosen, lines.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Format.Bytes(Encoding.UTF8.GetByteCount(content)), language?.DisplayName ?? "",
            string.Join('\n', Enumerable.Range(1, Math.Max(1, lines))),
            coloured, coloured ? Highlight.CodeHighlighter.Tokens(language!, content) : [], coloured ? "" : content, ""));
    }

    /// <summary>The README of a package that ships none yet: what its manifest says, in prose.</summary>
    internal static string GeneratedReadme(FletBundledPackage package)
    {
        StringBuilder text = new();
        // The description and "Ships with Froglet" are above the README already: it says what the page does not.
        text.Append("## Use it\n\n").Append(BundledPackages.HowToUse(package)).Append("\n\n");
        if (BundledPackages.IncludeLine(package) is { } include)
            text.Append("```froglet\n").Append(include).Append("\n```\n\n");
        if (package.Aliases.Count > 0)
            text.Append($"Older programs import it as {string.Join(", ", package.Aliases.Select(alias => "`" + alias + "`"))}; both paths name the same module.\n\n");
        text.Append(package.Capabilities.Count == 0
            ? "It asks for no capability: computation only.\n\n"
            : $"It asks for {string.Join(", ", package.Capabilities.Select(capability => "`" + capability + "`"))}: a project that includes it declares the same in its manifest.\n\n");
        if (package.Files.Any(path => path.EndsWith(".fleti", StringComparison.Ordinal) || path.EndsWith(".flet", StringComparison.Ordinal)))
            text.Append("Its contracts and sources are under Code.\n");
        return text.ToString();
    }
}
