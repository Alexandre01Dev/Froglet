using Froglet.Registry.Store;

namespace Froglet.Registry;

/// <summary>Everything that configures one frogpkg node. Every node of a deployment gets the same values.</summary>
public sealed class RegistryOptions
{
    /// <summary><c>sqlite:&lt;path&gt;</c> or a Postgres URL (DESIGN-FROGPKG.md §3 bis).</summary>
    public string Database { get; set; } = "sqlite:frogpkg-data/registry.db";

    /// <summary>A Postgres read replica for public pages, or null.</summary>
    public string? ReadReplica { get; set; }

    /// <summary><c>file:&lt;folder&gt;</c> or <c>s3://bucket?endpoint=…&amp;region=…</c>.</summary>
    public string Blobs { get; set; } = "file:frogpkg-data/blobs";

    /// <summary>Where the bucket is public (a CDN in front of it): archive downloads redirect there. Null serves them.</summary>
    public Uri? ArchiveBase { get; set; }

    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 8790;

    /// <summary>Listening anywhere but loopback needs this, on purpose (F13).</summary>
    public bool AllowRemote { get; set; }

    /// <summary>The address readers use (<c>https://frogpkg.example</c>), for links in llms.txt and the CSRF origin check.</summary>
    public Uri? PublicUrl { get; set; }

    /// <summary>The reverse proxy whose X-Forwarded-For is believed, or null to believe none.</summary>
    public string? TrustedProxy { get; set; }

    /// <summary>Whether anyone may create an account on the site (Q6: by invitation by default).</summary>
    public bool OpenRegistration { get; set; }

    /// <summary>frog-docs' theme folder, served under /static/theme/ (the theme is frog-docs', never copied here).</summary>
    public string? ThemeDirectory { get; set; }

    /// <summary>
    /// The published Froglet playground (<c>Web/Froglet.Playground.Wasm</c>'s publish/wwwroot), served under /run/ for
    /// runnable examples; null: examples stay static, with no Run button.
    /// </summary>
    public string? PlaygroundDirectory { get; set; }

    /// <summary>
    /// The origin runnable examples' frames are served from (<c>https://run.frogpkg.example</c>): another host than the
    /// registry's (Web.RunOrigins). Null: <c>http://run.localhost:{port}</c> on a local registry (no public URL); on a
    /// public one, examples stay static until it is set.
    /// </summary>
    public Uri? RunOrigin { get; set; }

    /// <summary>How often a SQLite store is copied to the blob store; null never.</summary>
    public TimeSpan? BackupEvery { get; set; }

    /// <summary>
    /// Whether the blob store also receives protocol v1's read side as static files (the index and the archives at
    /// their v1 paths), so a CDN in front of the bucket serves frog with every node down. Costs a second copy of each
    /// archive.
    /// </summary>
    public bool StaticMirror { get; set; } = true;

    /// <summary>
    /// Whether reading needs an account (<c>--private</c>): the index, archives, search and API need a token with the read
    /// or publish scope (a package outside its list answers 404, as if absent); the site and the docs need a signed-in
    /// account. <c>/healthz</c>, <c>/readyz</c>, <c>/.well-known/frogpkg.json</c>, the login page and the static assets
    /// stay open. Incompatible with <see cref="ArchiveBase"/>, <see cref="StaticMirror"/> and the playground, which hand
    /// the archives to whoever asks.
    /// </summary>
    public bool Private { get; set; }

    /// <summary>Refuses a private registry that would still publish its archives.</summary>
    public void ValidatePrivate()
    {
        if (!Private)
            return;
        if (ArchiveBase is not null)
            throw new InvalidOperationException("A private registry serves its archives itself: --private cannot go with --archive-base.");
        if (StaticMirror)
            throw new InvalidOperationException("A private registry keeps no public copy of its archives: give --no-mirror with --private.");
        if (PlaygroundDirectory is not null)
            throw new InvalidOperationException("Runnable examples load archives without a token: --private cannot go with --playground.");
        // On a private registry an account reads every package: if anyone could make one, anyone could read.
        if (OpenRegistration)
            throw new InvalidOperationException("On a private registry every account may read: --private cannot go with --open-registration.");
    }

    /// <summary>Whether this node runs background jobs (docs, the static mirror).</summary>
    public bool Worker { get; set; } = true;

    /// <summary>The node's name in job leases and logs.</summary>
    public string NodeName { get; set; } = Environment.MachineName + "-" + Environment.ProcessId;

    /// <summary>How long a new API token lives unless its creator says otherwise.</summary>
    public TimeSpan DefaultTokenLifetime { get; set; } = TimeSpan.FromDays(90);

    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(14);

    /// <summary>Names nobody may publish unless an administrator gives them (F10).</summary>
    public IReadOnlyList<string> ReservedNames { get; set; } =
        ["std", "http", "dom", "froglet", "frog", "frogpkg", "frogengine", "lilyframe", "lily", "admin", "api", "docs", "static"];

    /// <summary>
    /// Prefixes reserved the same way, for legacy names only (<c>frog_gpu</c>): with owners, <c>frogengine.gpu</c>
    /// belongs to <c>frogengine</c> by its name, and these retire once the old packages have moved (Docs/FROGPKG.md).
    /// </summary>
    public IReadOnlyList<string> ReservedPrefixes { get; set; } = ["lilyframe_", "frog_", "froglet_", "frogengine_"];

    /// <summary>
    /// Owners only an administrator may create (as an account or an organisation): the project's own names. The
    /// language's owners (<c>std</c>, <c>froglet</c>, <see cref="Froglet.ProjectSystem.FletPackageNaming.LanguageOwners"/>)
    /// are refused to everyone, administrators included.
    /// </summary>
    public IReadOnlyList<string> ReservedOwners { get; set; } =
        ["frog", "frogpkg", "frogengine", "lilyframe", "lily", "http", "dom", "admin", "api", "docs", "static", "run", "owners", "users"];

    /// <summary>
    /// Whether a new package may still take a legacy name without an owner (<c>paged_map</c>). Off: every new package is
    /// <c>owner.name</c>. Existing legacy packages keep publishing until they move (an alias), whatever this says.
    /// </summary>
    public bool LegacyNames { get; set; }

    /// <summary>Publish attempts per client address per minute (per node).</summary>
    public int PublishPerMinute { get; set; } = 10;

    /// <summary>Login attempts per client address per minute (per node), and per account per hour (all nodes).</summary>
    public int LoginPerMinute { get; set; } = 10;

    public int LoginPerAccountPerHour { get; set; } = 20;

    /// <summary>Opens the configured blob store.</summary>
    public IBlobStore OpenBlobs() =>
        Blobs.StartsWith("s3://", StringComparison.Ordinal)
            ? new S3BlobStore(S3Options.Parse(Blobs))
            : new FileBlobStore(Blobs.StartsWith("file:", StringComparison.Ordinal) ? Blobs[5..] : Blobs);
}
