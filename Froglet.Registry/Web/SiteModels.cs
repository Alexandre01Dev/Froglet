namespace Froglet.Registry.Web;

/// <summary>
/// The models the pages read, as JSON (<see cref="SiteUi.ToJson{T}"/>): the same shapes as <c>ui/model.flet</c>'s
/// records, member for member. Everything is formatted here (counts, dates, sizes) and every address built with
/// <see cref="Security.SafeUrl"/>; the components only lay it out. A member the record makes optional may be null.
/// </summary>
public static class SiteModels
{
    public sealed record Session(string Name, string Href, string Csrf);

    public sealed record Chrome(string Query, Session? Session);

    public sealed record Notice(string Text, bool Error);

    /// <summary>
    /// A package's card. <see cref="Owner"/> is who the package belongs to (empty when nobody does), drawn as a round
    /// avatar: its <see cref="Initial"/> on the colour <see cref="Tone"/> (green, blue, violet, amber or plain).
    /// </summary>
    /// <remarks><see cref="Bundled"/>: the package ships with Froglet (<see cref="Latest"/> is the Froglet release); the
    /// card shows a badge in place of downloads and age.</remarks>
    public sealed record Card(string Name, string Href, string Latest, string Description, string Downloads, string Ago,
        string Owner, string Initial, string Tone, bool Bundled = false, string Commands = "", bool Pack = false);

    /// <summary>
    /// The home page. <see cref="Bundled"/>: a few of the packages that ship with Froglet <see cref="Froglet"/>, and
    /// <see cref="BundledCount"/> of them in all (the link to <c>/bundled</c> says it).
    /// </summary>
    public sealed record HomeModel(Chrome Chrome, IReadOnlyList<Card> Recent, IReadOnlyList<Card> Popular, string Packages,
        string Versions, string Downloads, IReadOnlyList<Card> Bundled, string BundledCount, string Froglet);

    /// <summary>A list of bundled packages: every one (<c>/bundled</c>) or an owner's (<c>/users/std</c>).</summary>
    public sealed record BundledListModel(Chrome Chrome, string Title, string Lead, IReadOnlyList<Card> Packages);

    /// <summary>
    /// The side card of a bundled package: no install, size, hash, signature or downloads, since nothing is installed.
    /// <see cref="Platforms"/> is written out ("every platform" when the package names none).
    /// </summary>
    public sealed record BundledMeta(string Ships, string License, IReadOnlyList<Capability> Capabilities, string Platforms, string Tiers,
        IReadOnlyList<string> Modules, IReadOnlyList<string> Aliases, Link Owner, IReadOnlyList<Link> Keywords, string Docs);

    /// <summary>
    /// The page of a package that ships with Froglet (DESIGN-BUNDLED-PACKAGES.md §7.3): what it is, how a program
    /// gets it (<see cref="HowToUse"/>, and <see cref="IncludeLine"/> when there is a line to write; empty otherwise), its
    /// README (generated from its manifest when it ships none), its files (manifest, contracts, Froglet sources).
    /// </summary>
    public sealed record BundledModel(Chrome Chrome, string Name, string Froglet, string Kind, string Description,
        string HowToUse, string IncludeLine, IReadOnlyList<Tab> Tabs, string Tab, Md? Readme, IReadOnlyList<FileLink> Files,
        CodeView? Code, BundledMeta Meta);

    public sealed record SearchModel(Chrome Chrome, string Query, string Count, IReadOnlyList<Card> Hits);

    /// <summary>One suggestion under a search box (not a page's model: <see cref="Pages.Suggest"/>'s JSON).</summary>
    public sealed record Suggestion(string Name, string Version, string Description);

    /// <summary>What <c>/search/suggest</c> answers: the query it read and its first hits.</summary>
    public sealed record Suggestions(string Query, IReadOnlyList<Suggestion> Hits);

    public sealed record KeyRow(string KeyId, string Short, string Label, string Created, string? Revoked, string Csrf);

    public sealed record PublisherModel(Chrome Chrome, string Name, bool Verified, string Since, string VerifiedOn,
        IReadOnlyList<Card> Packages, IReadOnlyList<KeyRow> Keys);

    public sealed record Token(string K, string T);

    public sealed record Runnable(string State, string Package, string Version, bool ValuesOff, string Reason);

    /// <summary>A node of a Markdown document (<see cref="Security.SafeMarkdown.Model"/>); the null members are left out of the JSON.</summary>
    public sealed record Md(string K)
    {
        public string? Text { get; init; }
        public int? Level { get; init; }
        public string? Id { get; init; }
        public string? Href { get; init; }
        public string? Title { get; init; }
        public string? Rel { get; init; }
        public bool? Broken { get; init; }
        public bool? Ordered { get; init; }
        public int? Start { get; init; }
        public bool? Tight { get; init; }
        public bool? Task { get; init; }
        public bool? Checked { get; init; }
        public bool? Header { get; init; }
        public string? Align { get; init; }
        public string? Lang { get; init; }
        public IReadOnlyList<Token>? Tokens { get; init; }
        public Runnable? Runnable { get; init; }
        public List<Md>? Children { get; init; }
    }

    public sealed record VersionLink(string Version, string Href, bool Yanked);

    public sealed record Pill(string Text, string Tone, string Icon = "", string Title = "");

    public sealed record Change(string Kind, string A, string B = "", string C = "");

    public sealed record Tab(string Key, string Label, string Icon, string Count, string Href, bool Current);

    public sealed record Signature(bool Signed, bool Valid, string Signer, string SignerHref, string KeyId, string KeyShort,
        bool KeyRevoked, bool KeyRegistered);

    public sealed record Capability(string Name, string Description);

    public sealed record Upstream(string Url, string Href, string Version);

    public sealed record Link(string Text, string Href);

    public sealed record Meta(string Install, Signature Signature, string Published, string Publisher, string PublisherHref,
        bool PublisherVerified, string Downloads, string License, IReadOnlyList<Capability> Capabilities,
        IReadOnlyList<Upstream> Upstreams, string Size, string Integrity, string IntegrityShort, string Docs, IReadOnlyList<Link> DocLinks,
        IReadOnlyList<Link> Owners, IReadOnlyList<Link> Keywords, Link? Repository, Link? Homepage, string Weekly,
        IReadOnlyList<Bar> Weeks, string Chart, string ToolInstall, IReadOnlyList<CommandRow> Commands, IReadOnlyList<SandboxRow> Sandbox,
        Link? Source);

    /// <summary>One week of the downloads chart: its height from 0 to 8 (of the busiest week shown) and what it counts.</summary>
    public sealed record Bar(string Level, string Title);

    /// <summary>A command a version provides (<c>frog tool install</c>, <c>frog x</c>): its name and what it does.</summary>
    public sealed record CommandRow(string Name, string Description);

    /// <summary>What a version's commands may reach in their sandbox: a key (net, fs, fs-read, env), its values, in words.</summary>
    public sealed record SandboxRow(string Key, string Values, string Meaning);

    public sealed record FileLink(string Path, string Size, string Href, bool Current);

    public sealed record CodeView(string State, string Path, string Lines, string Size, string Language, string Numbers, bool Coloured,
        IReadOnlyList<Token> Tokens, string Text, string Cut);

    public sealed record VersionRow(string Version, string Href, bool Current, bool Yanked, bool Signed, string Day,
        string Downloads);

    /// <summary>A dependency or a dependent; <see cref="Pack"/>: a dependent that is a pack bringing this package.</summary>
    public sealed record Dependency(string Name, string Href, string Range, string Version, bool Pack = false);

    /// <summary>
    /// A package a pack brings, in its Packages tab: the range the pack asks (empty for what the members bring in turn),
    /// the version that range takes today (empty when nothing resolves), who published it, and what to know before
    /// trusting it (signed or not, yanked, within the cooldown, a pack itself) and the capabilities it declares.
    /// </summary>
    public sealed record PackRow(string Name, string Href, string Range, string Version, string Publisher, IReadOnlyList<Pill> Pills,
        IReadOnlyList<Capability> Capabilities);

    /// <summary>
    /// The Packages tab of a pack's version (<see cref="RegistryService.PackOfAsync"/>): its members, what they bring in
    /// turn, and why they no longer resolve together (<see cref="Error"/>, empty when they do).
    /// </summary>
    public sealed record PackView(IReadOnlyList<PackRow> Members, IReadOnlyList<PackRow> Brings, string Error);

    public sealed record PackageModel(Chrome Chrome, string Name, string Shown, IReadOnlyList<VersionLink> Versions,
        IReadOnlyList<Pill> Pills, string Description, string Install, bool Yanked, IReadOnlyList<Tab> Tabs, string DocsHref,
        string SettingsHref, string Tab, string ChangesTitle, IReadOnlyList<Change> Changes, bool ShowChanges, Md? Readme,
        IReadOnlyList<FileLink> Files, CodeView? Code, IReadOnlyList<VersionRow> VersionRows,
        IReadOnlyList<Dependency> Dependencies, IReadOnlyList<Dependency> Dependents, Meta Meta, AiTab? Ai = null,
        PackView? Pack = null);

    /// <summary>A finding of the AI skill checks, as stored at publication: its code, refused or flagged, where, why.</summary>
    public sealed record AiFindingRow(string Code, string Severity, string Line, string Why, string Excerpt);

    /// <summary>One line of a skill's difference with the previous version: added, removed or context.</summary>
    public sealed record AiDiffRow(string Kind, string Text);

    /// <summary>One skill of a version in the AI tab; everything the publisher wrote is plain text.</summary>
    public sealed record AiSkillCard(string Name, string Origin, string Sha256, string ShaShort, string Description, string AppliesTo,
        string Reviewer, string Flagged, IReadOnlyList<AiFindingRow> Findings, bool Quarantined, string QuarantineReason,
        string Reports, string PreviousVersion, IReadOnlyList<AiDiffRow> Diff, string TextHref, string Enable);

    /// <summary>The AI tab: the version's skills and how to report one.</summary>
    public sealed record AiTab(IReadOnlyList<AiSkillCard> Skills, string ReportHref, string ReportBody);

    public sealed record FormModel(Chrome Chrome, Notice? Notice, string Csrf, bool OpenRegistration);

    public sealed record TokenRow(string Label, IReadOnlyList<string> Scopes, string Packages, string Expires, string LastUsed,
        bool Active, string Id);

    public sealed record AccountModel(Chrome Chrome, string Name, Notice? Notice, string NewToken, string Csrf,
        IReadOnlyList<TokenRow> Tokens, IReadOnlyList<KeyRow> Keys);

    public sealed record OwnerRow(string Name, string Href);

    public sealed record YankRow(string Version, bool Yanked, string Action);

    public sealed record SettingsModel(Chrome Chrome, string Name, string PackageHref, Notice? Notice, string Csrf,
        IReadOnlyList<OwnerRow> Owners, string RemoveAction, string AddAction, IReadOnlyList<YankRow> Versions);

    public sealed record MessageModel(Chrome Chrome, string Title, string Text);

    // ───────── a version's docs ─────────

    /// <summary>A link of the docs' navigation; <see cref="Code"/> shows its text as code (a module's name).</summary>
    public sealed record NavItem(string Text, string Href, bool Current, bool Code);

    /// <summary>The navigation of a version's docs: its search, its guide pages, its API, its examples, the AI files.</summary>
    public sealed record DocNav(string Search, IReadOnlyList<NavItem> Guide, IReadOnlyList<NavItem> Api, IReadOnlyList<NavItem> More,
        IReadOnlyList<Link> Agents)
    {
        /// <summary>The same navigation with the link to <paramref name="url"/> marked as the page being read.</summary>
        public DocNav Marking(string? url) => this with
        {
            Guide = Guide.Select(item => item with { Current = item.Href == url }).ToList(),
            Api = Api.Select(item => item with { Current = item.Href == url }).ToList(),
            More = More.Select(item => item with { Current = item.Href == url }).ToList(),
        };
    }

    /// <summary>An entry of "On this page": a heading (depth 2 or 3) or a top-level symbol, by its id.</summary>
    public sealed record TocEntry(int Depth, string Id, string Text);

    public sealed record ModuleRow(string Name, string Href, string Summary);

    /// <summary>A parameter of a symbol; <see cref="HasType"/> false when the documentation gives none.</summary>
    public sealed record DocParam(string Name, bool HasType, IReadOnlyList<Token> Type, Md? Doc);

    /// <summary>A symbol of the API reference and its members (<see cref="Level"/> 2 at the top, its heading's level).</summary>
    public sealed record DocSymbol(string Anchor, string Kind, string Name, string QualifiedName, int Level, bool HasSignature,
        IReadOnlyList<Token> Signature, Md? Doc, IReadOnlyList<DocParam> Params, bool HasReturns, IReadOnlyList<Token> Returns,
        string Source, IReadOnlyList<DocSymbol> Children);

    public sealed record DocExample(string Id, string Title, string Href, string Path, IReadOnlyList<Token> Code);

    public sealed record SearchHit(string Kind, string Title, string Href, string Text);

    /// <summary>
    /// The content of a docs page, by <see cref="Kind"/>: <c>page</c> (a guide page, <see cref="Doc"/>), <c>api</c> (the
    /// modules), <c>module</c> (a module's documentation and symbols), <c>examples</c>, <c>search</c> (its results) or
    /// <c>versions</c> (every version). <see cref="Url"/> is the page's own address, marked in the navigation. Stored by
    /// <see cref="Docs.DocBuilder"/> as JSON beside the version's files; the members a kind does not use stay empty.
    /// </summary>
    public sealed record DocBody(string Kind, string Url)
    {
        public Md? Doc { get; init; }
        public string Name { get; init; } = "";
        public string Version { get; init; } = "";
        public IReadOnlyList<ModuleRow> Modules { get; init; } = [];
        public IReadOnlyList<DocSymbol> Symbols { get; init; } = [];
        public IReadOnlyList<DocExample> Examples { get; init; } = [];
        public string Query { get; init; } = "";
        public string Count { get; init; } = "";
        public IReadOnlyList<SearchHit> Hits { get; init; } = [];
        public IReadOnlyList<Link> Versions { get; init; } = [];
    }

    /// <summary>A docs page: the version's navigation (none on the page of every version), the content, "On this page".</summary>
    public sealed record DocsModel(Chrome Chrome, string Name, string Version, string PackageHref, string VersionsHref, DocNav? Nav,
        DocBody Body, IReadOnlyList<TocEntry> Toc);
}
