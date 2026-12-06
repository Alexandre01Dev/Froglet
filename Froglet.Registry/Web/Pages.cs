using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using static Froglet.Registry.Web.SiteModels;

namespace Froglet.Registry.Web;

/// <summary>
/// The site, rendered on the server (DESIGN-FROGPKG.md F2): each page fills its model (<see cref="SiteModels"/>) and
/// <see cref="SiteUi"/> draws it with the components of <c>ui/</c> (.fletx and site.moss). Every string of a model is
/// written as text by the page, publisher Markdown becomes a tree of known kinds (<see cref="SafeMarkdown.Model"/>),
/// and every form is checked by <see cref="WebAuth.CheckFormAsync"/> before it is read.
/// </summary>
public sealed partial class Pages(RegistryService registry, WebAuth auth, Limits limits)
{
    private Repository Store => registry.Repository;

    private static SiteUi Ui => SiteUi.Default;

    private async Task<Chrome> ChromeAsync(HttpContext context, string query = "")
    {
        SessionInfo? session = await auth.CurrentAsync(context);
        return new Chrome(query, session is null ? null : new Session(session.User.Name, SafeUrl.Path("users", session.User.Name), session.Csrf));
    }

    private static IResult Show<T>(string title, string function, T model, int status = 200, RunPage? run = null) =>
        Results.Content(Ui.Document(title, function, model, run), "text/html; charset=utf-8", statusCode: status);

    public async Task<IResult> NotFound(HttpContext context, string what) =>
        Show("Not found", "NotFoundPage", new MessageModel(await ChromeAsync(context), "Not found", what), 404);

    public async Task<IResult> Error(HttpContext context, int status, string message) =>
        Show("Refused", "ErrorPage", new MessageModel(await ChromeAsync(context), "Refused", message), status);

    private string Ip(HttpContext context) => WebAuth.ClientAddress(context, registry.Options.TrustedProxy);

    private static Notice? NoticeOf(string? text, bool error) => text is null ? null : new Notice(text, error);

    // ───────────────────────────── home and search ─────────────────────────────

    public async Task<IResult> Home(HttpContext context)
    {
        CancellationToken c = context.RequestAborted;
        List<PackageSummary> recent = await Store.RecentAsync(9, c);
        List<PackageSummary> popular = await Store.PopularAsync(9, c);
        long packages = await Store.PackageCountAsync(c);
        long versions = await Store.VersionCountAsync(c);
        long downloads = await Store.DownloadTotalAsync(c);
        HomeModel model = new(await ChromeAsync(context), await CardsAsync(recent, c), await CardsAsync(popular, c), Format.Count(packages), Format.Count(versions),
            Format.Count(downloads), BundledCards(Bundled.All.OrderBy(package => package.Kind != FletBundledPackageKind.Library).ThenBy(package => package.Owner != "std").Take(HomeBundledCount)),
            Bundled.All.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), Bundled.FrogletVersion);
        return Show("Froglet packages", "HomePage", model);
    }

    /// <summary>The cards of <paramref name="packages"/>, each with its owner (<see cref="PackageOwner.Of"/>) and their avatar.</summary>
    private async Task<List<Card>> CardsAsync(IReadOnlyList<PackageSummary> packages, CancellationToken c)
    {
        Dictionary<string, string> firstOwners = await Store.FirstOwnersAsync(packages.Select(package => package.Name).ToList(), c);
        return packages.Select(package =>
        {
            string owner = PackageOwner.Of(package.Name, firstOwners.GetValueOrDefault(package.Name));
            return new Card(package.Name, SafeUrl.Path("packages", package.Name), package.Latest ?? "",
                package.Description ?? "No description.", Format.Count(package.Downloads), Format.Ago(package.UpdatedAt),
                owner, PackageOwner.Initial(owner), PackageOwner.Tone(owner), Commands: package.Commands ?? "",
                Pack: package.Kind == RegistryService.FrogletPack);
        }).ToList();
    }

    public async Task<IResult> Search(HttpContext context)
    {
        string query = context.Request.Query["q"].ToString();
        if (query.Length > 200)
            query = query[..200];
        // The packages that ship with Froglet first, as /api/v2/search lists them, then the registry's.
        List<Card> cards = BundledCards(Bundled.Search(query));
        cards.AddRange(await CardsAsync(await Store.SearchAsync(query, 50, context.RequestAborted), context.RequestAborted));
        SearchModel model = new(await ChromeAsync(context, query), query, FrogFormat.Count(cards.Count, "package", "packages"), cards);
        return Show("Search " + query, "SearchPage", model);
    }

    /// <summary>How many suggestions a search box shows under it.</summary>
    public const int SuggestLimit = 8;

    /// <summary>
    /// The search boxes' suggestions (app.js), as JSON: the first packages the search page would list for the same
    /// text, in the same order, with what their cards show of them. The query comes back as it was read (cut to 200
    /// characters), so that the script keeps only the answer to what the box holds now. An empty query has none.
    /// </summary>
    public async Task<IResult> Suggest(HttpContext context)
    {
        string query = context.Request.Query["q"].ToString();
        if (query.Length > 200)
            query = query[..200];
        List<Suggestion> hits = [];
        if (query.Trim().Length > 0)
        {
            foreach (FletBundledPackage package in Bundled.Search(query).Take(SuggestLimit))
                hits.Add(new Suggestion(package.Name, Bundled.FrogletVersion, package.Description));
            foreach (PackageSummary hit in await Store.SearchAsync(query, SuggestLimit, context.RequestAborted))
                if (hit.Latest is not null && hits.Count < SuggestLimit)
                    hits.Add(new Suggestion(hit.Name, hit.Latest, hit.Description ?? ""));
        }
        return Results.Text(SiteUi.ToJson(new Suggestions(query, hits)), "application/json; charset=utf-8");
    }

    // ───────────────────────────── package page ─────────────────────────────

    private static readonly string[] TabKeys = ["readme", "code", "versions", "dependencies", "dependents", "ai"];

    public async Task<IResult> Package(HttpContext context, string name, string? version)
    {
        CancellationToken c = context.RequestAborted;
        if (Bundled.Find(name) is { } bundled)
            return await BundledPackage(context, bundled, version);
        if (BundledPackages.IsToolchainName(name))
            return await NotFound(context, $"No package '{name}' ships with Froglet {Bundled.FrogletVersion}, and no one else may publish under that name.");
        if (!FletPackageMetadata.IsValidName(name) || (version is not null && !FletPackageMetadata.TryParseVersion(version, out _)))
            return await NotFound(context, "No such package.");
        PackageSummary? package = await Store.PackageAsync(name, c);
        List<VersionRecord> versions = await Store.VersionsAsync(name, c: c);
        if (package is null || versions.Count == 0)
            return await NotFound(context, $"There is no package '{name}'.");
        FrogPackageIndex index = new(name, versions.Select(v => v.Entry).ToArray());
        string shown = version ?? index.Latest!.Version;
        VersionRecord? record = versions.FirstOrDefault(v => v.Version == shown);
        if (record is null)
            return await NotFound(context, $"{name} has no version {version}.");
        string tab = context.Request.Query["tab"].ToString() is var asked && TabKeys.Contains(asked) ? asked : "readme";
        int position = versions.IndexOf(record);
        VersionRecord? previous = position > 0 ? versions[position - 1] : null;
        List<string> owners = await Store.OwnersAsync(name, c: c);
        List<Dependent> dependents = await Store.DependentsAsync(name, 50, c);
        Chrome chrome = await ChromeAsync(context);
        bool isOwner = chrome.Session is { } session && owners.Contains(session.Name, StringComparer.Ordinal);
        FrogPublishedVersion entry = record.Entry;
        Meta meta = await MetaAsync(record, package, owners, c);
        RunnableClosure closure = await registry.RunnableAsync(name, shown, c);
        string self = version is null ? SafeUrl.Path("packages", name) : SafeUrl.Path("packages", name, shown);

        // The version's files, read from its published archive (the bytes frog install checks).
        IReadOnlyList<(string Path, long Size)> files = await FilesAsync(entry, c);
        // The README's images: files of this archive, served by PackageAsset (Docs/FROGDOC-MARKDOWN.md).
        string assets = SafeUrl.Path("packages", name, shown) + "/assets/";
        MarkdownLinks readmeLinks = new(null, null, url => ReadmeImage(url, files, assets), assets)
        {
            Runnable = new RunnableExample(name, shown, closure.Runnable, closure.Reason),
            Facts = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["version"] = shown,
                ["license"] = entry.License ?? "none",
                ["downloads"] = Format.Count(package.Downloads),
            },
        };
        (List<FileLink> fileLinks, CodeView? code) = tab == "code"
            ? await CodeAsync(self, entry, files, context.Request.Query["file"].ToString(), c)
            : ([], null);
        Md? readme = tab != "readme" || record.Readme is null
            ? null
            : SafeMarkdown.Model(record.Readme, readmeLinks) ?? new Md("doc") { Children = [] };
        (string changesTitle, List<Change> changes, bool showChanges) = Changes(record, previous);

        List<Tab> tabs =
        [
            TabOf(self, "readme", tab, "book", "Readme", null),
            TabOf(self, "code", tab, "package", "Code", files.Count),
            TabOf(self, "versions", tab, "tag", "Versions", versions.Count),
            // A pack's dependencies are its members: the packages it brings.
            TabOf(self, "dependencies", tab, "package", entry.IsPack ? "Packages" : "Dependencies", entry.Dependencies.Count),
            TabOf(self, "dependents", tab, "link", "Dependents", dependents.Count),
        ];
        // The AI tab only for a version that carries skills (or when asked by its address).
        int skills = entry.Ai?.Count ?? 0;
        if (skills > 0 || tab == "ai")
            tabs.Add(TabOf(self, "ai", tab, "shield", "AI skills", skills));
        PackageModel model = new(
            chrome, name, shown,
            versions.AsEnumerable().Reverse().Take(50).Select(v => new VersionLink(v.Version, SafeUrl.Path("packages", name, v.Version) + Kept(tab, context.Request.Query["file"].ToString()), v.Yanked)).ToList(),
            Status(record, index), entry.Description ?? "", "frog add " + name + (version is null ? "" : "@" + shown), record.Yanked, tabs,
            SafeUrl.Path("docs", name, shown) + "/", isOwner ? SafeUrl.Path("packages", name, "settings") : "", tab,
            changesTitle, changes, showChanges && tab == "readme", readme, fileLinks, code,
            tab == "versions" ? VersionRows(name, versions, shown) : [],
            tab == "dependencies"
                ? entry.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new Dependency(pair.Key, SafeUrl.Path("packages", pair.Key), pair.Value, "")).ToList()
                : [],
            tab == "dependents"
                ? dependents.Select(d => new Dependency(d.Package, SafeUrl.Path("packages", d.Package, d.Version), d.Range, d.Version,
                    d.Kind == RegistryService.FrogletPack)).ToList()
                : [],
            meta,
            tab == "ai" ? await AiTabAsync(name, shown, c) : null,
            tab == "dependencies" && entry.IsPack && await registry.PackOfAsync(name, shown, c) is { } contents ? PackViewOf(contents) : null);
        RunPage? run = readme is not null && HasRunnable(readme) && registry.Run is { } host && RunOrigins.For(context, registry.Options) is { } frames
            ? new RunPage(host, frames + host.Base)
            : null;
        return Show($"{name} {shown}", "PackagePage", model, run: run);
    }

    /// <summary>Whether a document has an example the reader can run (the page then names the playground).</summary>
    private static bool HasRunnable(Md node) =>
        node.Runnable is { State: "runnable" } || (node.Children?.Any(HasRunnable) ?? false);

    private static Tab TabOf(string self, string key, string current, string icon, string label, int? count) =>
        new(key, label, icon, count is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
            self + (key == "readme" ? "" : "?tab=" + key), key == current);

    // ───────────────────────────── AI tab ─────────────────────────────

    /// <summary>
    /// The AI tab: each skill of the version as the registry reviewed it at publication (Docs/FROGPKG.md, AI skills).
    /// Everything the publisher wrote stays text; the difference with the previous version comes as typed lines.
    /// </summary>
    private async Task<AiTab> AiTabAsync(string name, string version, CancellationToken c)
    {
        IReadOnlyList<AiSkillView> views = await registry.AiSkillsAsync(name, version, c);
        string api = SafeUrl.Path("api", "v2", "packages", name, version, "ai");
        return new AiTab(views.Select(view =>
        {
            List<AiFindingRow> findings = [];
            if (view.Review.ValueKind == JsonValueKind.Object && view.Review.TryGetProperty("findings", out JsonElement found) &&
                found.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement finding in found.EnumerateArray())
                {
                    findings.Add(new AiFindingRow(Text(finding, "code"), Text(finding, "severity"),
                        finding.TryGetProperty("line", out JsonElement line) && line.TryGetInt32(out int number)
                            ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            : "?",
                        Text(finding, "why"), Text(finding, "excerpt")));
                }
            }
            string reviewer = view.Review.ValueKind == JsonValueKind.Object
                ? $"{Text(view.Review, "reviewer")}/{Text(view.Review, "version")}"
                : "";
            return new AiSkillCard(view.Name, view.Origin, view.Sha256, Truncate.Middle(view.Sha256), view.Description,
                string.Join(", ", view.AppliesTo), reviewer,
                findings.Count(finding => finding.Severity == "flagged").ToString(System.Globalization.CultureInfo.InvariantCulture), findings,
                view.Quarantined, view.QuarantineReason ?? "", view.Reports.ToString(System.Globalization.CultureInfo.InvariantCulture),
                view.PreviousVersion ?? "", (view.Diff ?? []).Select(line => new AiDiffRow(line.Kind, line.Text)).ToList(),
                SafeUrl.Path("api", "v2", "packages", name, version, "ai", view.Name),
                $"frog ai enable {name}/{view.Name}");
        }).ToList(), api + "/<skill>/report", "{\"reason\": \"…\"}");
    }

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    // ───────────────────────────── code tab ─────────────────────────────

    /// <summary>A file shown in the Code tab is cut past this size (a link to the archive says where the rest is).</summary>
    internal const int MaxShownFileBytes = 256 * 1024;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flet", ".fleti", ".fletproj", FletProjectManifest.FileExtension, ".md", ".txt", ".json", ".toml", ".yml", ".yaml", ".lock", ".c", ".h", ".rs", ".cs", ".js", ".css", ".html", ".svg",
    };

    /// <summary>
    /// What the version menu keeps of the page: the tab (but the Readme, the default) and, in the Code tab, the file,
    /// shown in the other version when it has it (else its first file).
    /// </summary>
    internal static string Kept(string tab, string file) =>
        tab == "readme" ? "" : "?tab=" + tab + (tab == "code" && file.Length is > 0 and <= 500 ? "&file=" + Uri.EscapeDataString(file) : "");

    /// <summary>The largest image of an archive a README shows (Docs/FROGDOC-MARKDOWN.md, « Images the package ships »).</summary>
    internal const int MaxReadmeImageBytes = 1024 * 1024;

    /// <summary>
    /// The archive path an image of a README names, when it names one the page may show: relative to the archive's
    /// root (<c>./</c> allowed), no empty, <c>.</c> or <c>..</c> segment, no scheme, query, fragment or backslash, an
    /// image kind by its name (<see cref="FrogDocPackage.ImageTypes"/>: never SVG). Else null.
    /// </summary>
    internal static string? AssetPath(string url)
    {
        string path = url.Trim();
        if (path.StartsWith("./", StringComparison.Ordinal))
            path = path[2..];
        if (path.Length is 0 or > 300 || path.IndexOfAny(['\\', ':', '?', '#', '%']) >= 0 || path.Any(char.IsControl) ||
            path.Split('/').Any(segment => segment is "" or "." or ".."))
            return null;
        return FrogDocPackage.ImageTypes.ContainsKey(Path.GetExtension(path)) ? path : null;
    }

    /// <summary>The registry's URL for an image a README names, when the version's archive holds it within the size limit.</summary>
    internal static string? ReadmeImage(string url, IReadOnlyList<(string Path, long Size)> files, string prefix) =>
        AssetPath(url) is { } path && files.Any(file => file.Path == path && file.Size <= MaxReadmeImageBytes)
            ? prefix + string.Join('/', path.Split('/').Select(Uri.EscapeDataString))
            : null;

    /// <summary>The content type an image's first bytes say it is (PNG, JPEG, GIF, WebP), or null.</summary>
    internal static string? SniffImage(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return "image/png";
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
            return "image/jpeg";
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
            return "image/gif";
        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
            return "image/webp";
        return null;
    }

    /// <summary>
    /// <c>GET /packages/{name}/{version}/assets/{path}</c>: an image of a version's archive, for its README. Only an
    /// image kind by its name and by its first bytes, at most <see cref="MaxReadmeImageBytes"/>; served inert
    /// (nosniff, <c>default-src 'none'; sandbox</c>) and cached for good, as the version never changes.
    /// </summary>
    public async Task<IResult> PackageAsset(HttpContext context, string name, string version, string? path)
    {
        CancellationToken c = context.RequestAborted;
        if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _) ||
            AssetPath(path ?? "") is not { } asset || asset != path)
            return Results.NotFound();
        if (await Store.VersionAsync(name, version, c) is not { Entry.Integrity: { } integrity } ||
            await registry.Blobs.GetAsync(RegistryService.ArchiveKey(integrity), c) is not { } archive)
            return Results.NotFound();
        byte[]? bytes;
        try
        {
            bytes = FrogArchive.ReadBinaryEntries(archive, entry => entry == asset, MaxReadmeImageBytes, MaxReadmeImageBytes)
                .GetValueOrDefault(asset);
        }
        catch (Exception exception) when (exception is FrogPackageException or InvalidDataException)
        {
            return Results.NotFound();
        }
        if (bytes is null || SniffImage(bytes) is not { } type || type != FrogDocPackage.ImageTypes[Path.GetExtension(asset)])
            return Results.NotFound();
        SecurityHeaders.UseInertPolicy(context);
        context.Response.Headers.CacheControl = BlobKeys.CacheControl(registry.Options.Private ? BlobCache.Private : BlobCache.Immutable);
        return Results.Bytes(bytes, type);
    }

    /// <summary>The files of a version's archive and their sizes, or none when the archive cannot be read.</summary>
    private async Task<IReadOnlyList<(string Path, long Size)>> FilesAsync(FrogPublishedVersion entry, CancellationToken c)
    {
        if (entry.Integrity is null || await registry.Blobs.GetAsync(RegistryService.ArchiveKey(entry.Integrity), c) is not { } archive)
            return [];
        try
        {
            using System.IO.Compression.ZipArchive zip = new(new MemoryStream(archive), System.IO.Compression.ZipArchiveMode.Read);
            HashSet<string> valid = new(FrogArchive.ListEntries(archive), StringComparer.Ordinal);
            return zip.Entries.Where(item => valid.Contains(item.FullName)).Select(item => (item.FullName, item.Length))
                .OrderBy(item => item.FullName.Count(ch => ch == '/')).ThenBy(item => item.FullName, StringComparer.Ordinal).ToArray();
        }
        catch (Exception exception) when (exception is FrogPackageException or InvalidDataException)
        {
            return [];
        }
    }

    /// <summary>
    /// The Code tab: the version's files, and one of them shown with line numbers, coloured when the site knows its
    /// language (Froglet by the compiler's lexer, the others by their TextMate grammar: <see cref="Highlight.CodeHighlighter"/>).
    /// The file asked for must be one of the archive's entries, by its exact name.
    /// </summary>
    private async Task<(List<FileLink> Files, CodeView? Code)> CodeAsync(string self, FrogPublishedVersion entry,
        IReadOnlyList<(string Path, long Size)> files, string asked, CancellationToken c)
    {
        if (files.Count == 0)
            return ([], null);
        string chosen = files.Any(file => file.Path == asked) ? asked
            : files.Select(file => file.Path).FirstOrDefault(path => path.EndsWith(".flet", StringComparison.Ordinal) && !path.Contains('/'))
              ?? files[0].Path;
        List<FileLink> links = files.Select(file => new FileLink(file.Path, Format.Bytes(file.Size),
            self + "?tab=code&file=" + Uri.EscapeDataString(file.Path), file.Path == chosen)).ToList();
        long size = files.First(file => file.Path == chosen).Size;
        Highlight.CodeLanguage? language = Highlight.CodeHighlighter.ForFile(chosen);
        if (language is null && !TextExtensions.Contains(Path.GetExtension(chosen)) && Path.GetFileName(chosen) is not ("LICENSE" or "README" or "NOTICE"))
            return (links, new CodeView("binary", chosen, "", "", "", "", false, [], "", ""));
        byte[] archive = (await registry.Blobs.GetAsync(RegistryService.ArchiveKey(entry.Integrity!), c))!;
        IReadOnlyDictionary<string, string> text = FrogArchive.ReadTextEntries(archive, path => path == chosen,
            _ => Math.Max(size, 1), Math.Max(size, 1));
        string content = text.TryGetValue(chosen, out string? read) ? read : "";
        bool cut = content.Length > MaxShownFileBytes;
        if (cut)
            content = content[..MaxShownFileBytes];
        int lines = content.Split('\n').Length - (content.EndsWith('\n') ? 1 : 0);
        bool coloured = language is not null && language.Engine != Highlight.CodeEngine.None;
        string numbers = string.Join('\n', Enumerable.Range(1, Math.Max(1, lines)));
        return (links, new CodeView("text", chosen, lines.ToString(System.Globalization.CultureInfo.InvariantCulture), Format.Bytes(size),
            language?.DisplayName ?? "", numbers, coloured, coloured ? Highlight.CodeHighlighter.Tokens(language, content) : [],
            coloured ? "" : content, cut ? Format.Bytes(MaxShownFileBytes) : ""));
    }

    /// <summary>
    /// The Packages tab of a pack (Docs/FROGPKG.md, "Packs"): each member with its range and the version it takes today,
    /// then what they bring in turn, each with what a reader checks before trusting it.
    /// </summary>
    internal static PackView PackViewOf(PackContents contents)
    {
        PackRow Row(string name, string range, PackPackage? taken)
        {
            List<Pill> pills = [];
            if (taken is null)
            {
                pills.Add(new Pill("nothing fits", "bad", "alert", "No published version in this range resolves with the other packages"));
                return new PackRow(name, SafeUrl.Path("packages", name), range, "", "", pills, []);
            }
            if (taken.Kind == FrogPublishedVersion.PackKind)
                pills.Add(new Pill("pack", "pre", "package", "A pack: it brings packages of its own"));
            pills.Add(taken.Signer is null
                ? new Pill("unsigned", "warn", Title: "Nothing proves who made this version")
                : new Pill("signed", "ok", "shield", "Signed by " + taken.Signer));
            if (taken.Yanked)
                pills.Add(new Pill("yanked", "bad", Title: "Its publisher withdrew it"));
            if (taken.Young)
                pills.Add(new Pill("new: 24 h cooldown", "warn", "clock", "Published within the cooldown: frog add asks before taking it"));
            return new PackRow(name, SafeUrl.Path("packages", name, taken.Version), range, taken.Version, taken.Publisher ?? "", pills,
                taken.Capabilities.Select(cap => new Capability(cap, FletCapabilities.Describe(cap))).ToList());
        }

        return new PackView(
            contents.Members.Select(member => Row(member.Name, member.Range, member.Resolved)).ToList(),
            contents.Brings?.Select(package => Row(package.Name, "", package)).ToList() ?? [],
            contents.Error ?? "");
    }

    private static List<Pill> Status(VersionRecord record, FrogPackageIndex index)
    {
        List<Pill> badges = [];
        if (record.Entry.IsPack)
            badges.Add(new Pill("pack", "pre", "package", "Brings other packages and has no code of its own"));
        if (record.Entry.Signature is not null)
            badges.Add(new Pill("signed", "ok", "shield"));
        if (record.Yanked)
            badges.Add(new Pill("yanked", "bad", Title: "Ranges no longer pick it; locks that hold it still install it"));
        if (record.Entry.PublishedAt is { } at && DateTimeOffset.UtcNow - at < FrogCooldown.Default)
        {
            DateTimeOffset until = at + FrogCooldown.Default;
            badges.Add(new Pill("new: 24 h cooldown", "warn", "clock",
                $"frog takes it through a range from {until.UtcDateTime:yyyy-MM-dd HH:mm} UTC, or now with --allow-new or its exact version"));
        }
        if (index.Latest?.Version == record.Version && !record.Yanked)
            badges.Add(new Pill("latest", "ok"));
        if (record.Version.Contains('-'))
            badges.Add(new Pill("pre-release", "pre"));
        if (IsNative(record.Entry))
            badges.Add(new Pill("native code", "warn", "alert",
                "Ships or builds native code (ffi): it runs with your rights, outside Froglet's checks"));
        return badges;
    }

    /// <summary>What a reader must see before trusting a new version: capabilities gained, dependencies changed.</summary>
    private static (string Title, List<Change> Lines, bool Show) Changes(VersionRecord record, VersionRecord? previous)
    {
        IReadOnlyList<string> now = record.Entry.DeclaredCapabilities;
        IReadOnlyList<string> before = previous?.Entry.DeclaredCapabilities ?? [];
        List<Change> lines = [];
        foreach (string gained in now.Except(before))
            lines.Add(new Change("capability-gained", gained, FletCapabilities.Describe(gained)));
        foreach (string dropped in before.Except(now))
            lines.Add(new Change("capability-dropped", dropped));
        IReadOnlyDictionary<string, string> deps = record.Entry.Dependencies;
        IReadOnlyDictionary<string, string> oldDeps = previous?.Entry.Dependencies ?? new Dictionary<string, string>();
        foreach ((string dependency, string range) in deps.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!oldDeps.TryGetValue(dependency, out string? oldRange))
                lines.Add(new Change("dependency-new", dependency, range));
            else if (oldRange != range)
                lines.Add(new Change("dependency-changed", dependency, oldRange, range));
        }
        foreach (string removed in oldDeps.Keys.Except(deps.Keys).Order(StringComparer.Ordinal))
            lines.Add(new Change("dependency-removed", removed));
        if (previous is not null && previous.Publisher != record.Publisher && previous.Publisher is not null)
            lines.Add(new Change("publisher", record.Publisher ?? "?", previous.Publisher));
        IReadOnlyList<FrogPublishedCommand> commands = record.Entry.Commands ?? [];
        IReadOnlyList<FrogPublishedCommand> oldCommands = previous?.Entry.Commands ?? [];
        foreach (FrogPublishedCommand command in commands.Where(command => oldCommands.All(old => old.Name != command.Name)))
            lines.Add(new Change("command-new", command.Name, command.Description ?? ""));
        foreach (FrogPublishedCommand command in oldCommands.Where(old => commands.All(now => now.Name != old.Name)))
            lines.Add(new Change("command-removed", command.Name));
        foreach (string grant in SandboxOf(previous?.Entry).Added(SandboxOf(record.Entry)))
            lines.Add(new Change("sandbox-gained", grant));
        if (previous?.Entry.Signature?.KeyId is { } oldKey && record.Entry.Signature?.KeyId != oldKey)
            lines.Add(new Change("key", Truncate.Middle(oldKey), record.Entry.Signature?.KeyId is { } key ? Truncate.Middle(key) : "unsigned"));
        string title = previous is null ? "First version" : $"Since {previous.Version}";
        return (title, lines, !(lines.Count == 0 && previous is not null));
    }

    private async Task<Meta> MetaAsync(VersionRecord record, PackageSummary package, IReadOnlyList<string> owners, CancellationToken c)
    {
        FrogPublishedVersion entry = record.Entry;
        Signature signature = new(false, false, "", "", "", "", false, false);
        if (entry.Signature is { } signed)
        {
            bool valid = FrogSignatures.Verify(signed, record.Package, record.Version, entry.Integrity);
            SigningKey? key = await Store.KeyAsync(signed.KeyId, c);
            User? signer = key is null ? null : await Store.UserByIdAsync(key.UserId, c);
            signature = new Signature(true, valid, signer?.Name ?? "", signer is null ? "" : SafeUrl.Path("users", signer.Name), signed.KeyId,
                Truncate.Middle(signed.KeyId), key?.RevokedAt is not null, key is not null);
        }
        User? publisher = record.Publisher is null ? null : await Store.UserAsync(record.Publisher, c);
        int today = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 86_400);
        long[] weeks = await Store.WeeklyDownloadsAsync(record.Package, ChartWeeks, today, c);
        List<Link> docLinks = record.DocStatus is "pending" or "failed"
            ? []
            :
            [
                new Link("read", SafeUrl.Path("docs", record.Package, record.Version) + "/"),
                new Link("llms.txt", SafeUrl.Path("docs", record.Package, record.Version, "llms.txt")),
                new Link("api.json", SafeUrl.Path("docs", record.Package, record.Version, "api.json")),
            ];
        return new Meta(
            "frog add " + record.Package, signature, Format.Day(record.PublishedAt),
            publisher?.Name ?? record.Publisher ?? "—", publisher is null ? "" : SafeUrl.Path("users", publisher.Name), publisher?.IsVerified ?? false,
            $"{Format.Count(package.Downloads)} in all · {Format.Count(record.Downloads)} for {record.Version}",
            entry.License ?? "—",
            entry.DeclaredCapabilities.Select(cap => new Capability(cap, FletCapabilities.Describe(cap))).ToList(),
            (entry.Upstream ?? []).Select(upstream => new Upstream(upstream.Url, SafeUrl.External(upstream.Url) ?? "", upstream.Version)).ToList(),
            $"{FrogFormat.Bytes(entry.Size)} · Froglet {entry.Froglet ?? "any"}",
            entry.Integrity, Truncate.Middle(entry.Integrity),
            record.DocStatus is "pending" or "failed" ? record.DocStatus : "ready", docLinks,
            owners.Select(owner => new Link(owner, SafeUrl.Path("users", owner))).ToList(),
            (entry.Keywords ?? []).Select(k => new Link(k, "/search?q=" + Uri.EscapeDataString(k))).ToList(),
            LinkOf(entry.Repository), LinkOf(entry.Homepage), Format.Count(weeks[^1]), Bars(weeks, today),
            $"Downloads of the last {ChartWeeks} weeks",
            entry.Commands is { Count: > 0 } ? "frog tool install " + record.Package : "",
            (entry.Commands ?? []).Select(command => new CommandRow(command.Name, command.Description ?? "")).ToList(),
            SandboxRows(SandboxOf(entry)), SourceOf(entry.Repository, entry.Source));
    }

    /// <summary>
    /// The side card's Source: the tag and short commit the version was published from (the publisher's word), a
    /// link to that commit (else that tag) on the repository when it is on a forge whose addresses are known.
    /// </summary>
    internal static Link? SourceOf(string? repository, FrogPublishedSource? source)
    {
        if (source is null || (source.Commit is null && source.Tag is null))
            return null;
        string text = string.Join(" · ", new[] { source.Tag, source.Commit?[..12] }.OfType<string>());
        return new Link(text, TreeUrl(repository, source) ?? "");
    }

    /// <summary>
    /// The address of a commit (or a tag) on a repository of GitHub, GitLab or Codeberg; null elsewhere, where the
    /// form of the address is not known.
    /// </summary>
    internal static string? TreeUrl(string? repository, FrogPublishedSource source)
    {
        if (SafeUrl.External(repository) is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            return null;
        string path = uri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith(".git", StringComparison.Ordinal))
            path = path[..^4];
        if (path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length < 2 || path.Contains("/-/", StringComparison.Ordinal))
            return null;
        string origin = uri.GetLeftPart(UriPartial.Authority);
        string? commit = source.Commit is { } hash && FrogSources.IsCommit(hash) ? hash : null;
        string? tag = source.Tag is { } name && FrogSources.IsTag(name) ? string.Join('/', name.Split('/').Select(Uri.EscapeDataString)) : null;
        string? reference = commit ?? tag;
        if (reference is null)
            return null;
        return uri.Host.ToLowerInvariant() switch
        {
            "github.com" => $"{origin}{path}/tree/{reference}",
            "gitlab.com" => $"{origin}{path}/-/tree/{reference}",
            "codeberg.org" => commit is not null ? $"{origin}{path}/src/commit/{commit}" : $"{origin}{path}/src/tag/{tag}",
            _ => null,
        };
    }

    /// <summary>How many weeks the side card's downloads chart shows.</summary>
    internal const int ChartWeeks = 12;

    /// <summary>
    /// The downloads chart: each week's height from 0 to 8 of the busiest week shown (a week with any download is at
    /// least 1), and its count in words. Heights are variants of the style, never a number written into the page.
    /// </summary>
    internal static List<Bar> Bars(IReadOnlyList<long> weeks, int today)
    {
        long busiest = weeks.Count == 0 ? 0 : weeks.Max();
        List<Bar> bars = [];
        for (int i = 0; i < weeks.Count; i++)
        {
            long count = weeks[i];
            int level = busiest == 0 || count <= 0 ? 0 : (int)Math.Max(1, Math.Ceiling(count * 8.0 / busiest));
            DateTime end = DateTime.UnixEpoch.AddDays(today - (weeks.Count - 1 - i) * 7);
            bars.Add(new Bar(level.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"{Format.Count(count)} {(count == 1 ? "download" : "downloads")} in the week to {end:yyyy-MM-dd}"));
        }
        return bars;
    }

    /// <summary>A link the publisher wrote (repository, homepage): followable when it is http(s), else shown as text.</summary>
    private static Link? LinkOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        string text = url.Trim();
        if (text.Length > 200)
            text = text[..200] + "…";
        if (SafeUrl.External(url) is not { } href)
            return new Link(text, "");
        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        return new Link((scheme >= 0 ? text[(scheme + 3)..] : text).TrimEnd('/'), href);
    }

    /// <summary>Whether a version brings native code: it declares ffi, or ships native libraries.</summary>
    private static bool IsNative(FrogPublishedVersion entry) =>
        entry.DeclaredCapabilities.Contains(FletCapabilities.Ffi) || entry.NativePlatforms is { Count: > 0 };

    /// <summary>A version's sandbox as the index lists it, or nothing granted.</summary>
    private static FletCommandSandbox SandboxOf(FrogPublishedVersion? entry)
    {
        if (entry?.Sandbox is not { } sandbox)
            return FletCommandSandbox.Empty;
        IReadOnlyList<string> Get(string key) => sandbox.TryGetValue(key, out IReadOnlyList<string>? values) ? values : [];
        return new FletCommandSandbox(Get("net"), Get("fs"), Get("fs-read"), Get("env"));
    }

    private static List<SandboxRow> SandboxRows(FletCommandSandbox sandbox) =>
        FletCommandSandbox.Keys.Where(key => sandbox.Get(key).Count > 0).Select(key =>
        {
            string values = string.Join(", ", sandbox.Get(key));
            string meaning = key switch
            {
                "net" => "may connect to " + values,
                "fs" => "may read and write in " + values,
                "fs-read" => "may read in " + values,
                _ => "may read the variables " + values,
            };
            return new SandboxRow(key, values, meaning);
        }).ToList();

    private static List<VersionRow> VersionRows(string name, IReadOnlyList<VersionRecord> versions, string shown) =>
        versions.AsEnumerable().Reverse().Take(200).Select(v => new VersionRow(v.Version, SafeUrl.Path("packages", name, v.Version),
            v.Version == shown, v.Yanked, v.Entry.Signature is not null, Format.Day(v.PublishedAt), Format.Count(v.Downloads))).ToList();

    // ───────────────────────────── publisher page ─────────────────────────────

    public async Task<IResult> Publisher(HttpContext context, string name)
    {
        CancellationToken c = context.RequestAborted;
        if (FletPackageNaming.IsLanguageOwner(name))
            return await ToolchainOwner(context, name);
        if (!FrogRegistryTokens.IsValidOwner(name) || await Store.UserAsync(name, c) is not { Disabled: false } user)
            return await NotFound(context, $"There is no publisher '{name}'.");
        List<PackageSummary> packages = await Store.PackagesOfAsync(user.Id, c);
        List<SigningKey> keys = await Store.KeysAsync(user.Id, c);
        PublisherModel model = new(await ChromeAsync(context), user.Name, user.IsVerified, Format.Day(user.CreatedAt),
            user.IsVerified ? Format.Day(user.VerifiedAt!.Value) : "", await CardsAsync(packages, c), KeyRows(keys, ""));
        return Show(user.Name, "PublisherPage", model);
    }

    private static List<KeyRow> KeyRows(IEnumerable<SigningKey> keys, string csrf) =>
        keys.Select(key => new KeyRow(key.KeyId, Truncate.Middle(key.KeyId), key.Label ?? "", Format.Day(key.CreatedAt),
            key.RevokedAt is { } revoked ? Format.Day(revoked) : null, csrf)).ToList();

    // ───────────────────────────── sign in, register, sign out ─────────────────────────────

    public async Task<IResult> LoginForm(HttpContext context, string? message = null, int status = 200)
    {
        string token = await auth.FormTokenAsync(context);
        FormModel model = new(await ChromeAsync(context), NoticeOf(message, error: true), token, registry.Options.OpenRegistration);
        return Show("Sign in", "LoginPage", model, status);
    }

    public async Task<IResult> Login(HttpContext context)
    {
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return await Error(context, 403, "This form expired or came from another site. Reload the page and try again.");
        string ip = Ip(context);
        string name = form["name"].ToString().Trim().ToLowerInvariant();
        string password = form["password"].ToString();
        if (!limits.Login.TryAcquire(ip, out _) ||
            !await Store.CountAttemptAsync("login:" + name, registry.Options.LoginPerAccountPerHour, TimeSpan.FromHours(1), context.RequestAborted))
        {
            await Store.AuditAsync(null, "login-throttled", name, null, ip, context.RequestAborted);
            return await LoginForm(context, "Too many attempts. Wait a while before trying again.", 429);
        }
        User? user = FrogRegistryTokens.IsValidOwner(name) ? await Store.UserAsync(name, context.RequestAborted) : null;
        // The same work whether the account exists or not, so timing says nothing about which names exist.
        bool valid = Passwords.Verify(password, user?.PasswordHash ?? Passwords.Decoy.Value) && user is { Disabled: false };
        if (!valid)
        {
            await Store.AuditAsync(null, "login-failed", name, null, ip, context.RequestAborted);
            return await LoginForm(context, "Wrong account or password.", 401);
        }
        await auth.SignInAsync(context, user!);
        await Store.AuditAsync(user!.Name, "login", user.Name, null, ip, context.RequestAborted);
        return Results.Redirect("/account", permanent: false);
    }

    public async Task<IResult> Logout(HttpContext context)
    {
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return await Error(context, 403, "This form expired or came from another site.");
        await auth.SignOutAsync(context);
        return Results.Redirect("/", permanent: false);
    }

    public async Task<IResult> RegisterForm(HttpContext context, string? message = null, int status = 200)
    {
        if (!registry.Options.OpenRegistration)
            return Show("Register", "RegisterClosedPage", new MessageModel(await ChromeAsync(context), "Register", ""), 404);
        string token = await auth.FormTokenAsync(context);
        FormModel model = new(await ChromeAsync(context), NoticeOf(message, error: true), token, registry.Options.OpenRegistration);
        return Show("Register", "RegisterPage", model, status);
    }

    public async Task<IResult> Register(HttpContext context)
    {
        if (!registry.Options.OpenRegistration)
            return await NotFound(context, "Registration is closed.");
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return await Error(context, 403, "This form expired or came from another site.");
        if (!limits.AccountWrites.TryAcquire(Ip(context), out _))
            return await RegisterForm(context, "Too many attempts. Wait a minute.", 429);
        string name = form["name"].ToString().Trim();
        string password = form["password"].ToString();
        if (!FrogRegistryTokens.IsValidOwner(name) || registry.Options.ReservedNames.Contains(name, StringComparer.Ordinal))
            return await RegisterForm(context, "Use lowercase letters, digits, '_', '-' and '.', starting with a letter (not a reserved name).", 400);
        if (Passwords.Weakness(password, name) is { } weakness)
            return await RegisterForm(context, weakness, 400);
        if (await Store.UserAsync(name, context.RequestAborted) is not null)
            return await RegisterForm(context, "That name is taken.", 409);
        // An account owns packages named after it: reserved owners and look-alikes of existing owners are refused.
        if (await registry.OwnerRefusalAsync(name, byAdmin: false, context.RequestAborted) is { } refusal)
            return await RegisterForm(context, refusal, 409);
        long id = await Store.CreateUserAsync(name, Passwords.Hash(password), isAdmin: false, context.RequestAborted);
        await Store.AuditAsync(name, "register", name, null, Ip(context), context.RequestAborted);
        await auth.SignInAsync(context, (await Store.UserByIdAsync(id, context.RequestAborted))!);
        return Results.Redirect("/account", permanent: false);
    }

    // ───────────────────────────── account ─────────────────────────────

    private async Task<SessionInfo?> RequireSession(HttpContext context) => await auth.CurrentAsync(context);

    /// <summary>The account page; <paramref name="newToken"/> is a token just created, shown once.</summary>
    public async Task<IResult> Account(HttpContext context, string? message = null, bool error = false, string? newToken = null, int status = 200)
    {
        if (await RequireSession(context) is not { } session)
            return Results.Redirect("/login", permanent: false);
        CancellationToken c = context.RequestAborted;
        User user = session.User;
        List<ApiToken> tokens = await Store.TokensAsync(user.Id, c);
        List<SigningKey> keys = await Store.KeysAsync(user.Id, c);
        long now = RegistryDb.Now();
        List<TokenRow> rows = tokens.Select(token => new TokenRow(token.Label, Secrets.FormatScopes(token.Scopes).Split(','),
            token.Packages is null ? "all of yours" : string.Join(", ", token.Packages),
            token.ExpiresAt is { } e ? Format.Day(e) : "never", token.LastUsedAt is { } u ? Format.Ago(u) : "never",
            token.IsActive(now), token.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        AccountModel model = new(await ChromeAsync(context), user.Name, NoticeOf(message, error), newToken ?? "", session.Csrf, rows,
            KeyRows(keys, session.Csrf));
        return Show("Account", "AccountPage", model, status);
    }

    /// <summary>Reads a signed-in form, or says why not: the shared preamble of every account action.</summary>
    private async Task<(SessionInfo? Session, IFormCollection? Form, IResult? Refusal)> AccountForm(HttpContext context)
    {
        if (await RequireSession(context) is not { } session)
            return (null, null, Results.Redirect("/login", permanent: false));
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return (session, null, await Error(context, 403, "This form expired or came from another site. Reload the page and try again."));
        if (!limits.AccountWrites.TryAcquire(session.User.Name, out _))
            return (session, null, await Error(context, 429, "Too many changes in a minute. Wait a little."));
        return (session, form, null);
    }

    public async Task<IResult> CreateToken(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        TokenScopes scopes;
        try
        {
            scopes = Secrets.ParseScopes(string.Join(',', form!["scope"].ToArray()));
        }
        catch (FormatException exception)
        {
            return await Account(context, exception.Message, error: true, status: 400);
        }
        string[] packages = form["packages"].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int days = int.TryParse(form["days"], out int parsed) ? parsed : 90;
        try
        {
            (string token, _) = await registry.CreateTokenAsync(session!.User, form["label"].ToString(), scopes,
                packages.Length == 0 ? null : packages, TimeSpan.FromDays(days), Ip(context), context.RequestAborted);
            return await Account(context, "Token created. Copy it now: it will not be shown again.", newToken: token);
        }
        catch (RegistryException exception)
        {
            return await Account(context, exception.Message, error: true, status: exception.Status);
        }
    }

    public async Task<IResult> RevokeToken(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        if (!long.TryParse(form!["id"], out long id) || await Store.RevokeTokenAsync(session!.User.Id, id, context.RequestAborted) == 0)
            return await Account(context, "No such active token.", error: true, status: 404);
        await Store.AuditAsync(session.User.Name, "token-revoke", session.User.Name, id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Ip(context), context.RequestAborted);
        return await Account(context, "Token revoked.");
    }

    public async Task<IResult> AddKey(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        try
        {
            string keyId = await registry.AddKeyAsync(session!.User, form!["key"].ToString(), NullIfEmpty(form["label"].ToString()), Ip(context),
                context.RequestAborted);
            return await Account(context, $"Key {keyId} added. Your publishes must now be signed.");
        }
        catch (RegistryException exception)
        {
            return await Account(context, exception.Message, error: true, status: exception.Status);
        }
    }

    public async Task<IResult> RevokeKey(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        string keyId = form!["key"].ToString();
        if (await Store.RevokeKeyAsync(session!.User.Id, keyId, context.RequestAborted) == 0)
            return await Account(context, "No such active key.", error: true, status: 404);
        await Store.AuditAsync(session.User.Name, "key-revoke", session.User.Name, keyId, Ip(context), context.RequestAborted);
        return await Account(context, $"Key {keyId} revoked.");
    }

    public async Task<IResult> ChangePassword(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        User user = session!.User;
        if (!Passwords.Verify(form!["current"].ToString(), user.PasswordHash))
            return await Account(context, "The current password is wrong.", error: true, status: 403);
        if (Passwords.Weakness(form["password"].ToString(), user.Name) is { } weakness)
            return await Account(context, weakness, error: true, status: 400);
        await Store.SetPasswordAsync(user.Id, Passwords.Hash(form["password"].ToString()), context.RequestAborted);
        await Store.AuditAsync(user.Name, "password", user.Name, null, Ip(context), context.RequestAborted);
        // Every session ended with the change, this one included: sign in again.
        await auth.SignOutAsync(context);
        return Results.Redirect("/login", permanent: false);
    }

    // ───────────────────────────── package settings ─────────────────────────────

    public async Task<IResult> Settings(HttpContext context, string name, string? message = null, bool error = false, int status = 200)
    {
        if (await RequireSession(context) is not { } session)
            return Results.Redirect("/login", permanent: false);
        CancellationToken c = context.RequestAborted;
        if (!FletPackageMetadata.IsValidName(name))
            return await NotFound(context, "No such package.");
        List<string> owners = await Store.OwnersAsync(name, primary: true, c);
        if (!owners.Contains(session.User.Name, StringComparer.Ordinal))
            return await Error(context, 403, $"Only the owners of '{name}' manage it.");
        List<VersionRecord> versions = await Store.VersionsAsync(name, primary: true, c);
        SettingsModel model = new(await ChromeAsync(context), name, SafeUrl.Path("packages", name), NoticeOf(message, error), session.Csrf,
            owners.Select(owner => new OwnerRow(owner, SafeUrl.Path("users", owner))).ToList(),
            SafeUrl.Path("packages", name, "settings", "owners", "remove"), SafeUrl.Path("packages", name, "settings", "owners", "add"),
            versions.AsEnumerable().Reverse()
                .Select(v => new YankRow(v.Version, v.Yanked, SafeUrl.Path("packages", name, "settings", v.Yanked ? "unyank" : "yank"))).ToList());
        return Show(name + " settings", "SettingsPage", model, status);
    }

    public async Task<IResult> SettingsAction(HttpContext context, string name, string action)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        CancellationToken c = context.RequestAborted;
        Caller caller = new(session!.User, null);
        try
        {
            switch (action)
            {
                case "yank" or "unyank":
                    string version = form!["version"].ToString();
                    await registry.YankAsync(caller, name, version, action == "yank", Ip(context), c);
                    return await Settings(context, name, $"{name} {version} {(action == "yank" ? "yanked" : "restored")}.");
                case "owners/add":
                    await registry.RequireOwnerAsync(session.User, name, c);
                    if (await Store.UserAsync(form!["user"].ToString().Trim(), c) is not { } added)
                        return await Settings(context, name, "No such account.", error: true, status: 404);
                    await Store.AddOwnerAsync(name, added.Id, session.User.Id, Ip(context), c);
                    return await Settings(context, name, $"{added.Name} now owns {name}.");
                case "owners/remove":
                    await registry.RequireOwnerAsync(session.User, name, c);
                    if (await Store.UserAsync(form!["user"].ToString(), c) is not { } removed ||
                        !await Store.RemoveOwnerAsync(name, removed.Id, session.User.Id, Ip(context), c))
                        return await Settings(context, name, "That owner cannot be removed (a package keeps at least one).", error: true, status: 400);
                    return await Settings(context, name, $"{removed.Name} no longer owns {name}.");
                default:
                    return await NotFound(context, "No such action.");
            }
        }
        catch (RegistryException exception)
        {
            return await Error(context, exception.Status, exception.Message);
        }
    }

    // ───────────────────────────── docs ─────────────────────────────

    /// <summary>
    /// A docs page of a version in three columns, as Starlight and docs.rs: the version's navigation, the content (at
    /// most 75 characters wide), and "On this page" built from the content's own headings and symbols.
    /// </summary>
    public async Task<IResult> DocsPage(HttpContext context, string name, string version, string title, DocNav? navigation, DocBody body)
    {
        DocsModel model = new(await ChromeAsync(context), name, version, SafeUrl.Path("packages", name, version),
            SafeUrl.Path("docs", name, "versions.html"), navigation, body, OnThisPage(body));
        RunPage? run = HasRunnable(body) && registry.Run is { } host && RunOrigins.For(context, registry.Options) is { } frames
            ? new RunPage(host, frames + host.Base)
            : null;
        return Show($"{title} · {name} {version} docs", "DocsPage", model, run: run);
    }

    private static bool HasRunnable(DocBody body) =>
        (body.Doc is { } doc && HasRunnable(doc)) || body.Symbols.Any(HasRunnable);

    private static bool HasRunnable(DocSymbol symbol) =>
        (symbol.Doc is { } doc && HasRunnable(doc)) || symbol.Params.Any(parameter => parameter.Doc is { } text && HasRunnable(text)) ||
        symbol.Children.Any(HasRunnable);

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9_.-]{1,120}$")]
    private static partial System.Text.RegularExpressions.Regex HeadingId();

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9_.-]{1,200}$")]
    private static partial System.Text.RegularExpressions.Regex SymbolId();

    /// <summary>
    /// "On this page": the h2 and h3 of the content that carry an id (Markdig's identifiers), in the order they are
    /// read, then the top-level symbols of an API page; at most 80. Ids are checked again.
    /// </summary>
    internal static List<TocEntry> OnThisPage(DocBody body)
    {
        List<TocEntry> entries = [];
        void Headings(Md? node)
        {
            if (node is null)
                return;
            if (node.K == "heading" && node.Level is 2 or 3 && node.Id is { } id && HeadingId().IsMatch(id))
                entries.Add(new TocEntry(node.Level.Value, id, TextOf(node).Trim()));
            foreach (Md child in node.Children ?? [])
                Headings(child);
        }
        void SymbolHeadings(DocSymbol symbol)
        {
            Headings(symbol.Doc);
            foreach (DocParam parameter in symbol.Params)
                Headings(parameter.Doc);
            foreach (DocSymbol child in symbol.Children)
                SymbolHeadings(child);
        }
        Headings(body.Doc);
        foreach (DocSymbol symbol in body.Symbols)
            SymbolHeadings(symbol);
        foreach (DocExample example in body.Examples)
        {
            if (HeadingId().IsMatch(example.Id))
                entries.Add(new TocEntry(2, example.Id, example.Title.Trim()));
        }
        foreach (DocSymbol symbol in body.Symbols)
        {
            if (symbol.Level == 2 && SymbolId().IsMatch(symbol.Anchor))
                entries.Add(new TocEntry(2, symbol.Anchor, symbol.Name));
        }
        return entries.Take(80).ToList();
    }

    /// <summary>The text of a node as a reader sees it.</summary>
    private static string TextOf(Md node) =>
        (node.K is "text" or "code-inline" ? node.Text ?? "" : "") + string.Concat((node.Children ?? []).Select(TextOf));

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
