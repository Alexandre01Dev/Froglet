using Froglet.Extensions;
using System.Text.RegularExpressions;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Projects;

/// <summary>Where a setting is shown: the wizard's steps, <c>frog config</c>'s groups and the window's tabs.</summary>
public enum FrogProjectSection
{
    /// <summary>Name, version, description, license, authors.</summary>
    General,

    /// <summary>What the project builds to: targets, platforms, entry file, edition.</summary>
    Build,

    /// <summary>What the project may never use: forbidden capabilities, modules, packages.</summary>
    Safety,

    /// <summary>The packages it depends on.</summary>
    Dependencies,

    /// <summary>Application settings: <c>app { … }</c> and one block per operating system.</summary>
    Application,

    /// <summary>Native libraries, fine grants, language packages, mod policy, registry.</summary>
    Advanced,

    /// <summary>
    /// A setting an installed extension contributes (<see cref="FrogExtensionManifest"/>), shown in that extension's own
    /// section and kept in its <c>ext.&lt;id&gt; { … }</c> block.
    /// </summary>
    Extension
}

/// <summary>The shape of a setting's value, which decides the question asked and the control drawn.</summary>
public enum FrogProjectValueKind
{
    /// <summary>One line of free text (<c>description = "…"</c>).</summary>
    Text,

    /// <summary>One word out of <see cref="FrogProjectSetting.Choices"/> (<c>edition = strict</c>).</summary>
    Choice,

    /// <summary>Any number of words out of <see cref="FrogProjectSetting.Choices"/> (<c>forbid net, process</c>).</summary>
    Choices,

    /// <summary>A list of free texts or words (<c>authors = ["A", "B"]</c>, <c>native m, kernel32</c>).</summary>
    List,

    /// <summary>Names mapped to texts (<c>dependencies { json = "^1.2.0" }</c>).</summary>
    Map
}

/// <summary>How a setting is written in <c>project.pad</c>; the writer turns a value into that form.</summary>
public enum FrogProjectStorage
{
    /// <summary>The name after <c>project</c>.</summary>
    Header,

    /// <summary><c>key = "text"</c>, or <c>key = word</c> for a choice, or <c>key = [..]</c> for a list.</summary>
    Property,

    /// <summary><c>key word, word</c>: a statement whose arguments are the value.</summary>
    Statement,

    /// <summary><c>key { name = "text" … }</c>: a block of properties, one per entry of the map.</summary>
    Block,

    /// <summary><c>owner { key = … }</c>: a property inside a settings block (<c>app</c>, a platform).</summary>
    OwnedProperty,

    /// <summary>Not in the manifest: folders of the project (language packages under <c>.froglet/languages</c>).</summary>
    Files
}

/// <summary>One choice of a <see cref="FrogProjectValueKind.Choice"/> or <see cref="FrogProjectValueKind.Choices"/> setting.</summary>
/// <param name="Value">The word written in the manifest.</param>
/// <param name="Label">What it is called in a question or a window.</param>
/// <param name="Help">One line on what it means.</param>
public sealed record FrogProjectChoice(string Value, string Label, string Help);

/// <summary>
/// One setting of a project, as data: what it is called, what it means, the values it takes and where the manifest
/// keeps it. The wizard (<c>frog new</c>), <c>frog config</c> and the project window are all drawn from this list, so a
/// setting added here appears in the three, and all three write it through the same <see cref="FrogProjectSettings"/>.
/// </summary>
/// <param name="Id">The setting's id: its manifest key, dotted inside a block (<c>app.id</c>, <c>android.min-os</c>).</param>
/// <param name="Section">Where it is shown.</param>
/// <param name="Label">A short name for a question or a field.</param>
/// <param name="Help">One or two lines on what it does.</param>
/// <param name="Kind">The shape of its value.</param>
/// <param name="Storage">How the manifest writes it.</param>
/// <param name="Choices">The allowed words, for a choice; null otherwise.</param>
/// <param name="Pattern">The form each free word or text must have, or null for any text.</param>
/// <param name="Default">What applies when the manifest does not say, as text, or null.</param>
/// <param name="Advanced">Shown only under Advanced (wizard: <c>--advanced</c>; window: the Advanced tab).</param>
/// <param name="OpenChoices">A <see cref="FrogProjectValueKind.Choice"/> that also takes a word outside the list (a license).</param>
/// <param name="Bare">Written as a name or a number, not a string: <c>files = 4096</c>, <c>allow = [game.world]</c>.</param>
/// <param name="Extension">Contributing extension, when applicable.</param>
/// <param name="SectionLabel">Display name of its settings section.</param>
/// <param name="Pending">Why the setting is not written yet although its word is read (what it waits for), or null.</param>
public sealed record FrogProjectSetting(
    string Id,
    FrogProjectSection Section,
    string Label,
    string Help,
    FrogProjectValueKind Kind,
    FrogProjectStorage Storage,
    IReadOnlyList<FrogProjectChoice>? Choices = null,
    Regex? Pattern = null,
    string? Default = null,
    bool Advanced = false,
    bool OpenChoices = false,
    bool Bare = false,
    string? Pending = null,
    string? Extension = null,
    string? SectionLabel = null)
{
    /// <summary>The block a <see cref="FrogProjectStorage.OwnedProperty"/> lives in (<c>app</c> for <c>app.id</c>).</summary>
    public string? Owner => Storage == FrogProjectStorage.OwnedProperty ? Id[..OwnerLength] : null;

    /// <summary>The manifest key (<c>id</c> for <c>app.id</c>, the id itself otherwise).</summary>
    public string Key => Storage == FrogProjectStorage.OwnedProperty ? Id[(OwnerLength + 1)..] : Id;

    // An extension's block is itself dotted (ext.lilyframe.theme lives in ext.lilyframe { theme = … }).
    private int OwnerLength => Extension is null ? Id.IndexOf('.') : Id.LastIndexOf('.');

    /// <summary>Whether <paramref name="word"/> is one of the choices.</summary>
    public bool IsChoice(string word) => Choices?.Any(choice => choice.Value == word) == true;

    /// <summary>The manifest's top-level word this setting is written under (<c>app</c>, <c>forbid</c>, <c>targets</c>).</summary>
    public string TopKey => Storage switch
    {
        FrogProjectStorage.Header => "project",
        FrogProjectStorage.OwnedProperty => Owner!,
        _ when Id == "grant" => "capability",
        _ => Id.StartsWith("forbid.", StringComparison.Ordinal) ? "forbid" : Id
    };

    /// <summary>
    /// Whether this frog's compiler reads the setting. A setting another piece of work adds to the manifest reader
    /// (<c>mods</c>) is shown as unavailable until that reader is here: writing it would break the build. A
    /// <see cref="Pending"/> setting (the fine grants) is unavailable whatever the reader knows: its word exists, its
    /// meaning not yet.
    /// </summary>
    public bool IsAvailable => Pending is null && (Storage == FrogProjectStorage.Files || FletProjectManifest.IsKnownSetting(TopKey));
}

/// <summary>
/// Every setting of a project that the wizard, <c>frog config</c> and the project window know, in the order they are
/// shown. The manifest's own checks stay where they are (<see cref="FletProjectManifest"/>, the platform reader, the
/// forbid reader): a value this schema accepts is still checked again when the written manifest is read back.
/// </summary>
public static class FrogProjectSchema
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    /// <summary>A SemVer version: <c>1.2.0</c>, <c>0.1.0-beta.1</c>.</summary>
    public static readonly Regex Version = new(@"^(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})(-[0-9A-Za-z.-]{1,64})?(\+[0-9A-Za-z.-]{1,64})?$", Options);

    /// <summary>Froglet's language version: <c>0.1</c>.</summary>
    public static readonly Regex LanguageVersion = new(@"^[0-9]{1,3}\.[0-9]{1,3}$", Options);

    /// <summary>An SPDX license id or expression: <c>MIT</c>, <c>Apache-2.0 OR MIT</c>, <c>LicenseRef-Proprietary</c>.</summary>
    public static readonly Regex License = new(@"^[A-Za-z0-9][A-Za-z0-9.+-]*( (AND|OR|WITH) [A-Za-z0-9][A-Za-z0-9.+-]*)*$", Options);

    /// <summary>An http(s) address.</summary>
    public static readonly Regex Url = new(@"^https?://[^\s""]+$", Options);

    /// <summary>
    /// A relative path inside the project, with <c>/</c>: <c>main.flet</c>, <c>src/app.fletx</c>. No segment starts with
    /// a dot (so neither <c>..</c> nor <c>./</c>), no backslash, colon, quote or blank.
    /// </summary>
    public static readonly Regex RelativePath =
        new(@"^[^/:""\s\\.][^/:""\s\\]*(/[^/:""\s\\.][^/:""\s\\]*)*$", Options);

    /// <summary>A module name: <c>std</c>, <c>std.process</c>.</summary>
    public static readonly Regex ModuleName = new(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)*$", Options);

    /// <summary>A native library's name as <c>extern</c> names it: <c>m</c>, <c>kernel32</c>, <c>sqlite3</c>.</summary>
    public static readonly Regex NativeName = new(@"^[A-Za-z_][A-Za-z0-9_.+-]{0,63}$", Options);

    /// <summary>One line of free text, without a line break or a control character.</summary>
    public static readonly Regex OneLine = new(@"^[^\u0000-\u001F\u007F]+$", Options);

    /// <summary>A language package id (<c>frog new language toy</c>).</summary>
    public static readonly Regex LanguageId = new(@"^[a-z][a-z0-9-]{0,31}$", Options);

    /// <summary>The kinds of project <c>frog new</c> makes, a language package included.</summary>
    public static IReadOnlyList<FrogProjectChoice> Kinds { get; } =
    [
        new("app", "Application", FrogTemplates.Summary(FrogTemplateKind.App)),
        new("lib", "Library", FrogTemplates.Summary(FrogTemplateKind.Lib)),
        new("game", "Game", FrogTemplates.Summary(FrogTemplateKind.Game)),
        new("site", "Web site", FrogTemplates.Summary(FrogTemplateKind.Web)),
        new("pack", "Pack", FrogTemplates.Summary(FrogTemplateKind.Pack)),
        new("language", "Language package", "a language for editors (.froglet/languages/<id>), served by froglet-lsp")
    ];

    /// <summary>Where the project's code runs (frog run --vm/--il/--native, frog build --target web).</summary>
    public static IReadOnlyList<FrogProjectChoice> Targets { get; } =
    [
        new("vm", "VM", "the bytecode virtual machine: starts at once, the debugger's target"),
        new("il", "IL", "typed .NET IL: fast, for long-running programs"),
        new("native", "Native", "C compiled by the system's compiler: a program or a library with no runtime to install"),
        new("web", "Web", "JavaScript for browsers (frog build --target web)"),
        new("jvm", "JVM", "Java class files, called from Java (frog build --java --engine jvm, FROGLET_SPEC.md §15.4.16)")
    ];

    /// <summary>The project-wide capabilities a <c>forbid</c> may take away (FletCapabilities).</summary>
    public static IReadOnlyList<FrogProjectChoice> ForbiddenCapabilities { get; } =
        FletCapabilities.All.Select(name => new FrogProjectChoice(name, name, FletCapabilities.Describe(name))).ToList();

    /// <summary>The licenses offered first; any SPDX id is accepted.</summary>
    public static IReadOnlyList<FrogProjectChoice> Licenses { get; } =
    [
        new("MIT", "MIT", "permissive, short: keep the notice"),
        new("Apache-2.0", "Apache 2.0", "permissive, with a patent grant"),
        new("BSD-3-Clause", "BSD 3-Clause", "permissive, no use of your name"),
        new("MPL-2.0", "MPL 2.0", "changes to your files stay open, the rest may be closed"),
        new("LGPL-3.0-only", "LGPL 3.0", "the library stays open, programs using it may be closed"),
        new("GPL-3.0-only", "GPL 3.0", "everything built on it stays open"),
        new("LicenseRef-Proprietary", "Proprietary", "all rights reserved: not for the public registry")
    ];

    /// <summary>The platform names of FROGLET_SPEC.md §15.4.1, groups first.</summary>
    public static IReadOnlyList<FrogProjectChoice> Platforms { get; } =
    [
        new("desktop", "Desktop", "windows, macos and linux"),
        new("mobile", "Mobile", "android and ios"),
        new("windows", "Windows", ""),
        new("macos", "macOS", ""),
        new("linux", "Linux", ""),
        new("android", "Android", ""),
        new("ios", "iOS", ""),
        new("web", "Web", "browsers")
    ];

    /// <summary>How a mod is run on one side, chosen by the game's developer (DECISIONS.md, 05/12: safe modding).</summary>
    public static IReadOnlyList<FrogProjectChoice> ModRunners { get; } =
    [
        new("vm", "VM", "the verified bytecode on Froglet's VM: everywhere"),
        new("wasm", "WASM", "compiled to WebAssembly: fast on the player's side"),
        new("native", "Native C", "compiled locally by the C compiler: for servers the players host")
    ];

    /// <summary>What a side does when its runner is not there.</summary>
    public static IReadOnlyList<FrogProjectChoice> ModFallbacks { get; } =
    [
        new("vm", "VM", "run the mod on the VM instead"),
        new("none", "None", "refuse to load it")
    ];

    /// <summary>How much a mod's signature counts.</summary>
    public static IReadOnlyList<FrogProjectChoice> ModSignatures { get; } =
    [
        new("off", "Off", "signatures are not checked"),
        new("optional", "Optional", "a signature is checked when there is one"),
        new("required", "Required", "a mod without a valid signature from a trusted key is refused")
    ];

    /// <summary>A size with its unit: 64MiB.</summary>
    public static readonly Regex Size = new(@"^[1-9][0-9]{0,5}(KiB|MiB|GiB)$", Options);

    /// <summary>A whole number above zero, at most ten digits.</summary>
    public static readonly Regex Count = new(@"^[1-9][0-9]{0,9}$", Options);

    /// <summary>A duration: 500ms, 30s, 2min.</summary>
    public static readonly Regex Duration = new(@"^[1-9][0-9]{0,5}(ms|s|min)$", Options);

    /// <summary>A signer's key: ed25519 and its 40 hexadecimal digits.</summary>
    public static readonly Regex TrustedKey = new(@"^ed25519:[0-9a-f]{40}$", Options);

    /// <summary>The capabilities a fine grant limits.</summary>
    public static IReadOnlyList<string> GrantCapabilities { get; } = ["net", "fs", "fs-read", "env"];

    /// <summary>Every setting, in the order they are shown.</summary>
    public static IReadOnlyList<FrogProjectSetting> All { get; } = Build();

    private static readonly Dictionary<string, FrogProjectSetting> ById =
        All.ToDictionary(setting => setting.Id, StringComparer.Ordinal);

    private static IReadOnlyList<FrogProjectSetting> _contributed = [];
    private static Dictionary<string, FrogProjectSetting> _contributedById = new(StringComparer.Ordinal);

    /// <summary>
    /// The settings the enabled extensions contribute (<c>FrogExtensions.Settings</c>), after <see cref="All"/>:
    /// set once by frog when it starts, empty without extensions.
    /// </summary>
    public static IReadOnlyList<FrogProjectSetting> Contributed
    {
        get => _contributed;
        set
        {
            _contributedById = value.Where(setting => !ById.ContainsKey(setting.Id))
                .GroupBy(setting => setting.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            _contributed = value.Where(setting => _contributedById.GetValueOrDefault(setting.Id) == setting).ToList();
        }
    }

    /// <summary>The core settings, then the contributed ones.</summary>
    public static IEnumerable<FrogProjectSetting> Every => All.Concat(_contributed);

    /// <summary>The setting <paramref name="id"/>, core or contributed, or null.</summary>
    public static FrogProjectSetting? Find(string id) => ById.GetValueOrDefault(id) ?? _contributedById.GetValueOrDefault(id);

    /// <summary>The settings of one section, in order.</summary>
    public static IEnumerable<FrogProjectSetting> In(FrogProjectSection section) =>
        Every.Where(setting => setting.Section == section);

    private static List<FrogProjectSetting> Build()
    {
        List<FrogProjectSetting> all =
        [
            new("name", FrogProjectSection.General, "Name",
                "The package name, owner.name (ada.weather): each part lower-case letters, digits and _, starting with a letter. " +
                "A single part (weather) is a name from before owners: still read, but a registry gives no new package one.",
                FrogProjectValueKind.Text, FrogProjectStorage.Header),
            new("version", FrogProjectSection.General, "Version", "The project's version, SemVer (1.2.0).",
                FrogProjectValueKind.Text, FrogProjectStorage.Property, Pattern: Version, Default: "0.1.0"),
            new("description", FrogProjectSection.General, "Description", "One sentence on what it is.",
                FrogProjectValueKind.Text, FrogProjectStorage.Property, Pattern: OneLine),
            new("license", FrogProjectSection.General, "License",
                "An SPDX id; a published package must have one.",
                FrogProjectValueKind.Choice, FrogProjectStorage.Property, Licenses, License, OpenChoices: true),
            new("authors", FrogProjectSection.General, "Authors", "Who wrote it, one per entry.",
                FrogProjectValueKind.List, FrogProjectStorage.Property, Pattern: OneLine),
            new("repository", FrogProjectSection.General, "Repository", "Where its source lives (an http(s) address).",
                FrogProjectValueKind.Text, FrogProjectStorage.Property, Pattern: Url),
            new("homepage", FrogProjectSection.General, "Homepage", "Its web page, if not the repository (an http(s) address).",
                FrogProjectValueKind.Text, FrogProjectStorage.Property, Pattern: Url),
            new("keywords", FrogProjectSection.General, "Keywords", "Words frog search finds it by.",
                FrogProjectValueKind.List, FrogProjectStorage.Property, Pattern: new Regex("^[a-z0-9-]{1,32}$", Options)),

            new("targets", FrogProjectSection.Build, "Targets",
                "Where the code runs; the first is what frog run uses without --vm, --il or --native.",
                FrogProjectValueKind.Choices, FrogProjectStorage.Statement, Targets, Default: "vm"),
            new("platforms", FrogProjectSection.Build, "Platforms",
                "The systems it ships on (FROGLET_SPEC.md §15.4.2); without it, the machine it is compiled on.",
                FrogProjectValueKind.Choices, FrogProjectStorage.Statement, Platforms),
            new("startup", FrogProjectSection.Build, "Entry file", "The file frog run starts.",
                FrogProjectValueKind.Text, FrogProjectStorage.Property, Pattern: RelativePath),
            new("include", FrogProjectSection.Build, "Auto-includes", "Native modules available in every file without an include.",
                FrogProjectValueKind.List, FrogProjectStorage.Statement, Pattern: ModuleName, Default: "std"),
            new("edition", FrogProjectSection.Build, "Edition", "The language's rule set.",
                FrogProjectValueKind.Choice, FrogProjectStorage.Property,
                [new("gradual", "Gradual", "gradual typing, the default"), new("strict", "Strict", "reserved for the strict rule set")],
                Default: "gradual", Advanced: true),
            new("froglet", FrogProjectSection.Build, "Language version", "The Froglet version the code is written for.",
                FrogProjectValueKind.Text, FrogProjectStorage.Property, Pattern: LanguageVersion,
                Default: FletLanguageVersion.Current.ToString(2), Advanced: true),

            new("forbid", FrogProjectSection.Safety, "Forbidden capabilities",
                "What neither the project nor any dependency may use. Checked at frog add, before downloading, and by the compiler.",
                FrogProjectValueKind.Choices, FrogProjectStorage.Statement, ForbiddenCapabilities),
            new("forbid.module", FrogProjectSection.Safety, "Forbidden modules",
                "Host modules no code may reach (forbid module std.process), and the modules under them.",
                FrogProjectValueKind.List, FrogProjectStorage.Statement, Pattern: ModuleName, Advanced: true),
            new("forbid.package", FrogProjectSection.Safety, "Forbidden packages",
                "Packages refused as a direct or a transitive dependency.",
                FrogProjectValueKind.List, FrogProjectStorage.Statement,
                Pattern: new Regex("^[a-z][a-z0-9_]{0,63}$", Options), Advanced: true),
            new("capabilities", FrogProjectSection.Safety, "Used capabilities",
                "What a library says it uses, so that a project forbidding it refuses it at frog add.",
                FrogProjectValueKind.Choices, FrogProjectStorage.Statement, ForbiddenCapabilities, Advanced: true),
            new("grant", FrogProjectSection.Safety, "Fine grants (experimental)",
                "What net, fs, fs-read or env is limited to, one capability statement each (FROGLET_SPEC.md §15.4.8), checked when the program runs: " +
                "net \"api.example.org:443\", fs \"saves\", env HOME, \"FROG_*\"; a name alone grants all (every endpoint, the manifest's folder, every variable).",
                FrogProjectValueKind.List, FrogProjectStorage.Statement, Pattern: OneLine, Advanced: true),

            new("dependencies", FrogProjectSection.Dependencies, "Dependencies",
                "Packages from frogpkg and their version ranges (^1.2.0), or a Git source (git+https://…@v1.0.0).",
                FrogProjectValueKind.Map, FrogProjectStorage.Block, Pattern: OneLine),

            new("native", FrogProjectSection.Advanced, "Native libraries (FFI)",
                "The C libraries extern declarations may call (native m, kernel32). Native code can do anything the program can.",
                FrogProjectValueKind.List, FrogProjectStorage.Statement, Pattern: NativeName, Advanced: true),
            new("extensions", FrogProjectSection.Advanced, "Language extensions",
                "JSON language-extension packages the compiler loads (ext/units).",
                FrogProjectValueKind.List, FrogProjectStorage.Property, Pattern: RelativePath, Advanced: true),
            new("languages", FrogProjectSection.Advanced, "Language packages",
                "Languages this project defines for editors (.froglet/languages/<id>), served by froglet-lsp: adding one runs frog new language.",
                FrogProjectValueKind.List, FrogProjectStorage.Files, Pattern: LanguageId, Advanced: true),
            // The game's mod policy (session froglet-caps-mods): one block of flat keys, mods { … }.
            new("mods.game", FrogProjectSection.Advanced, "Mods: game",
                "The game the mods players load (.fletmod) are written for.",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: new Regex("^[a-z][a-z0-9_]{0,63}$", Options),
                Advanced: true, Bare: true),
            new("mods.api", FrogProjectSection.Advanced, "Mods: API version",
                "The version of the game's mod API (1.4.0): a mod written for another major version is refused.",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Version, Advanced: true),
            new("mods.allow", FrogProjectSection.Advanced, "Mods: modules allowed",
                "The game's modules a mod may include (game.world, game.ui); std alone without it.",
                FrogProjectValueKind.List, FrogProjectStorage.OwnedProperty, Pattern: ModuleName, Advanced: true, Bare: true),
            new("mods.signatures", FrogProjectSection.Advanced, "Mods: signatures",
                "How much a mod's signature counts.",
                FrogProjectValueKind.Choice, FrogProjectStorage.OwnedProperty, ModSignatures, Default: "optional", Advanced: true),
            new("mods.trust", FrogProjectSection.Advanced, "Mods: trusted keys",
                "The signers whose mods are trusted (ed25519:<40 hex digits>).",
                FrogProjectValueKind.List, FrogProjectStorage.OwnedProperty, Pattern: TrustedKey, Advanced: true),
            new("mods.server", FrogProjectSection.Advanced, "Mods: server runner",
                "How the server runs mods.",
                FrogProjectValueKind.Choice, FrogProjectStorage.OwnedProperty, ModRunners, Default: "vm", Advanced: true),
            new("mods.client", FrogProjectSection.Advanced, "Mods: client runner",
                "How the player's game runs mods.",
                FrogProjectValueKind.Choice, FrogProjectStorage.OwnedProperty, ModRunners, Default: "vm", Advanced: true),
            new("mods.fallback", FrogProjectSection.Advanced, "Mods: fallback",
                "What a side does when its runner is not there.",
                FrogProjectValueKind.Choice, FrogProjectStorage.OwnedProperty, ModFallbacks, Default: "vm", Advanced: true),
            new("mods.archive", FrogProjectSection.Advanced, "Mods: archive size",
                "The largest .fletmod archive (64MiB).",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Size, Advanced: true),
            new("mods.unpacked", FrogProjectSection.Advanced, "Mods: unpacked size",
                "The most a mod may take once unpacked (256MiB).",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Size, Advanced: true),
            new("mods.files", FrogProjectSection.Advanced, "Mods: files",
                "The most files a mod may hold.",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Count, Advanced: true, Bare: true),
            new("mods.code", FrogProjectSection.Advanced, "Mods: code size",
                "The most code a mod may carry (16MiB).",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Size, Advanced: true),
            new("mods.instructions", FrogProjectSection.Advanced, "Mods: instructions",
                "The most VM instructions a mod may run in one call.",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Count, Advanced: true, Bare: true),
            new("mods.time", FrogProjectSection.Advanced, "Mods: time",
                "The longest a mod may run in one call (30s).",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Duration, Advanced: true),
            new("mods.memory", FrogProjectSection.Advanced, "Mods: memory",
                "The most memory a mod may hold (1GiB).",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Size, Advanced: true),
            new("mods.batch", FrogProjectSection.Advanced, "Mods: batch",
                "The most events handed to a mod at once.",
                FrogProjectValueKind.Text, FrogProjectStorage.OwnedProperty, Pattern: Count, Advanced: true, Bare: true),
            new("registry", FrogProjectSection.Advanced, "Registry",
                "The frogpkg registry this project installs from (http(s) address); else FROG_REGISTRY or the default.",
                FrogProjectValueKind.Text, FrogProjectStorage.Property, Pattern: Url, Advanced: true)
        ];

        // The application settings, from the platform schema itself: app { … } and one block per system.
        foreach (FletSettingKey key in FletAppSettingsSchema.All)
        {
            bool list = key.MaximumWords > 1;
            FrogProjectValueKind kind = key.Choices is null
                ? (list || key.Repeatable ? FrogProjectValueKind.List : FrogProjectValueKind.Text)
                : (list ? FrogProjectValueKind.Choices : FrogProjectValueKind.Choice);
            all.Add(new FrogProjectSetting(
                $"{key.Owner}.{key.Key}", FrogProjectSection.Application, $"{key.Owner} {key.Key}",
                $"FROGLET_SPEC.md §15.4.9, {key.Owner} {key.Key}.",
                kind, FrogProjectStorage.OwnedProperty,
                key.Choices?.Select(word => new FrogProjectChoice(word, word, "")).ToList(),
                key.Pattern, key.Default, Advanced: key.Owner != "app"));
        }
        return all;
    }
}
