using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.ProjectSystem.Bundled;
using Froglet.Registry.Docs;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Froglet.Registry.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Froglet.Registry;

/// <summary>
/// Builds a frogpkg node: Kestrel with tight limits, the store migrated, the routes of protocol v1 (unchanged), v2,
/// the site and the docs. A node holds no state another node needs: start as many as the traffic asks for.
/// </summary>
public static partial class RegistryApp
{
    public const long MaxFormBytes = 64 * 1024;

    public static async Task<WebApplication> CreateAsync(RegistryOptions options, Action<ILoggingBuilder>? logging = null,
        IBlobStore? blobs = null)
    {
        IPAddress address = ListenAddress(options);
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = [],
        });
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = MaxFormBytes;
            kestrel.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
            kestrel.Limits.MaxRequestLineSize = 8 * 1024;
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(20);
            kestrel.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(60);
            kestrel.Limits.MaxConcurrentConnections = 10_000;
            kestrel.Listen(address, options.Port);
        });
        builder.Services.Configure<FormOptions>(form =>
        {
            form.ValueCountLimit = 64;
            form.ValueLengthLimit = (int)MaxFormBytes;
            form.KeyLengthLimit = 64;
            form.MultipartBodyLengthLimit = MaxFormBytes;
        });
        builder.Logging.ClearProviders();
        if (logging is null)
            builder.Logging.AddSimpleConsole(console => console.SingleLine = true).SetMinimumLevel(LogLevel.Warning);
        else
            logging(builder.Logging);

        RunOrigins.Validate(options);
        options.ValidatePrivate();
        RegistryDb db = RegistryDb.Open(options.Database, options.ReadReplica);
        blobs ??= options.OpenBlobs();
        Repository repository = new(db);
        RegistryService registry = new(options, repository, blobs);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton(repository);
        builder.Services.AddSingleton(blobs);
        builder.Services.AddSingleton(registry);
        builder.Services.AddSingleton<DocBuilder>();
        builder.Services.AddSingleton<WebAuth>();
        builder.Services.AddSingleton<Limits>();
        builder.Services.AddSingleton<Pages>();
        builder.Services.AddSingleton<Worker>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<Worker>());

        WebApplication app = builder.Build();
        await db.MigrateAsync().ConfigureAwait(false);

        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                SecurityHeaders.Apply(context, options);
                return Task.CompletedTask;
            });
            // The run host (RunOrigins) answers only what the frames need: nothing of the site, the account or publishing.
            if (RunOrigins.IsRunHost(context, options) && !RunOrigins.ServedOnRunHost(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            try
            {
                await next(context).ConfigureAwait(false);
            }
            catch (RegistryException exception) when (!context.Response.HasStarted)
            {
                if (exception.Status == StatusCodes.Status503ServiceUnavailable)
                    app.Logger.LogWarning("Registry service unavailable. Request {TraceId} at {Utc}", context.TraceIdentifier, DateTimeOffset.UtcNow);
                await Refuse(context, exception.Status, exception.Message).ConfigureAwait(false);
            }
            catch (BadHttpRequestException exception) when (!context.Response.HasStarted)
            {
                await Refuse(context, exception.StatusCode, exception.StatusCode == 413 ? "Request too large." : "Bad request.")
                    .ConfigureAwait(false);
            }
            catch (InvalidDataException) when (!context.Response.HasStarted)
            {
                await Refuse(context, 400, "Malformed form.").ConfigureAwait(false);
            }
            catch (Exception exception) when (IsApi(context) && !context.Response.HasStarted
                && !context.RequestAborted.IsCancellationRequested && exception is not OperationCanceledException)
            {
                await UnexpectedApiFailure(context, app.Logger, exception).ConfigureAwait(false);
            }
        });

        if (options.Private)
            app.Use(PrivateGate(app, registry));
        MapProtocol(app, registry);
        MapRun(app, registry);
        MapSite(app, registry);
        MapDocs(app, registry);
        return app;
    }

    private const string PrivateCallerKey = "frogpkg.private-caller";

    /// <summary>
    /// The door of a private registry (<see cref="RegistryOptions.Private"/>): every read of the API needs a token with
    /// the read or publish scope, and a package outside its list answers 404 as if it did not exist (a 403 would confirm
    /// the name); every page needs a signed-in account. Writes keep their own checks.
    /// </summary>
    private static Func<HttpContext, RequestDelegate, Task> PrivateGate(WebApplication app, RegistryService registry)
    {
        WebAuth auth = app.Services.GetRequiredService<WebAuth>();
        return async (context, next) =>
        {
            PathString path = context.Request.Path;
            if (OpenWhenPrivate(path))
            {
                await next(context).ConfigureAwait(false);
                return;
            }
            if (!IsApi(context))
            {
                if (await auth.CurrentAsync(context).ConfigureAwait(false) is null)
                {
                    context.Response.Redirect("/login");
                    return;
                }
                await next(context).ConfigureAwait(false);
                return;
            }
            Caller? caller = await registry.AuthenticateAsync(context.Request.Headers.Authorization, context.RequestAborted)
                .ConfigureAwait(false);
            if (caller is null)
            {
                await ApiError(context, 401, "This registry is private: reading it needs a token. Run: frog login <registry-url>")
                    .ConfigureAwait(false);
                return;
            }
            if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            {
                if (!caller.MayReadAny)
                {
                    await ApiError(context, 403, "This token may not read here: it needs the read or publish scope.").ConfigureAwait(false);
                    return;
                }
                string? package = PackageOf(path);
                if (package is not null && !caller.MayRead(package))
                {
                    await ApiError(context, 404, $"Package '{package}' does not exist in this registry.").ConfigureAwait(false);
                    return;
                }
                if (package is null && caller.Token?.Packages is not null && !IsSearch(path) && path != "/api/v2")
                {
                    await ApiError(context, 403, "This token reads only the packages it lists.").ConfigureAwait(false);
                    return;
                }
            }
            context.Items[PrivateCallerKey] = caller;
            await next(context).ConfigureAwait(false);
        };
    }

    /// <summary>What a private registry still answers to anyone: health, its description, signing in, static assets.</summary>
    internal static bool OpenWhenPrivate(PathString path) =>
        path == "/healthz" || path == "/readyz" || path == "/.well-known/frogpkg.json" ||
        path == "/login" || path == "/logout" || path == "/register" || path.StartsWithSegments("/static");

    private static bool IsSearch(PathString path) => path == "/v1/search" || path == "/api/v2/search";

    /// <summary>The package an API path is about (<c>/v1/packages/{name}…</c>, <c>/api/v2/packages/{name}…</c>), or null.</summary>
    internal static string? PackageOf(PathString path)
    {
        string text = path.Value ?? "";
        string? rest = text.StartsWith("/v1/packages/", StringComparison.OrdinalIgnoreCase) ? text["/v1/packages/".Length..]
            : text.StartsWith("/api/v2/packages/", StringComparison.OrdinalIgnoreCase) ? text["/api/v2/packages/".Length..]
            : null;
        if (rest is null)
            return null;
        int slash = rest.IndexOf('/');
        // As routing sees it: the path is decoded once already, so a second decoding would check another name than the one served.
        return slash < 0 ? rest : rest[..slash];
    }

    /// <summary>On a private registry, whether the caller the gate let in may see <paramref name="package"/> (search hits).</summary>
    private static bool Visible(HttpContext context, string package) =>
        context.Items[PrivateCallerKey] is not Caller caller || caller.MayRead(package);

    /// <summary>The address to bind: loopback unless the operator said otherwise, on purpose (F13).</summary>
    internal static IPAddress ListenAddress(RegistryOptions options)
    {
        IPAddress address = options.Host == "localhost" ? IPAddress.Loopback : IPAddress.Parse(options.Host);
        if (!IPAddress.IsLoopback(address) && !options.AllowRemote)
            throw new InvalidOperationException(
                $"frogpkg listens on loopback only unless --allow-remote is given (asked for {options.Host}). Put it behind a reverse proxy.");
        return address;
    }

    /// <summary>The base URL of a started node (port 0 picks one).</summary>
    public static Uri Address(WebApplication app)
    {
        string url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new Uri(url.Replace("[::]", "localhost", StringComparison.Ordinal).TrimEnd('/') + "/");
    }

    /// <summary>
    /// A page handler as a request delegate that writes its result. Needed because a method or lambda taking only an
    /// HttpContext and returning Task&lt;IResult&gt; binds to RequestDelegate, which would drop the result unwritten.
    /// </summary>
    private static RequestDelegate Run(Func<HttpContext, Task<IResult>> handler) =>
        async context => await (await handler(context).ConfigureAwait(false)).ExecuteAsync(context).ConfigureAwait(false);

    private static IResult Asset(HttpContext context, string name)
    {
        if (Assets.Get(name) is not { } asset)
            return Results.NotFound();
        context.Response.Headers.CacheControl = context.Request.Query.ContainsKey("v")
            ? BlobKeys.CacheControl(BlobCache.Immutable)
            : "public, max-age=300";
        return Results.Bytes(asset.Bytes, asset.Type);
    }

    private static bool IsApi(HttpContext context) =>
        context.Request.Path.StartsWithSegments("/v1") || context.Request.Path.StartsWithSegments("/api");

    // A caller can reconcile the version index and give the operator a reference without sharing
    // request data. Exception messages may contain parts of the submitted archive.
    internal static Task UnexpectedApiFailure(HttpContext context, ILogger logger, Exception exception)
    {
        string reference = context.TraceIdentifier;
        logger.LogError("Registry API failure {FailureType}. Request {TraceId} at {Utc}",
            exception.GetType().Name, reference, DateTimeOffset.UtcNow);
        context.Response.Clear();
        return Refuse(context, StatusCodes.Status500InternalServerError,
            $"Registry error. Reference {reference}. Check the version index before retrying a publication.");
    }

    private static async Task Refuse(HttpContext context, int status, string message)
    {
        if (IsApi(context))
        {
            await Json(context, status, FrogJson.Serialize(new FrogRegistryError(message))).ConfigureAwait(false);
            return;
        }
        IResult page = await context.RequestServices.GetRequiredService<Pages>().Error(context, status, message).ConfigureAwait(false);
        await page.ExecuteAsync(context).ConfigureAwait(false);
    }

    private static async Task Json(HttpContext context, int status, byte[] json)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength = json.Length;
        if (status == 401)
            context.Response.Headers.WWWAuthenticate = "Bearer realm=\"frogpkg\"";
        await context.Response.Body.WriteAsync(json, context.RequestAborted).ConfigureAwait(false);
    }

    private static Task ApiError(HttpContext context, int status, string message) =>
        Json(context, status, FrogJson.Serialize(new FrogRegistryError(message)));

    /// <summary>A bundled package as a v2 search hit: a v1 hit's members, and <c>bundled</c>.</summary>
    private static JsonObject BundledHit(FletBundledPackage package) => new()
    {
        ["name"] = package.Name,
        ["version"] = BundledPackages.Shipped.FrogletVersion,
        ["description"] = package.Description,
        ["keywords"] = new JsonArray(package.Keywords.Select(keyword => (JsonNode?)keyword).ToArray()),
        ["versionCount"] = 1,
        ["capabilities"] = new JsonArray(package.Capabilities.Select(capability => (JsonNode?)capability).ToArray()),
        ["bundled"] = true,
    };

    private static string Ip(HttpContext context, RegistryService registry) =>
        WebAuth.ClientAddress(context, registry.Options.TrustedProxy);

    // ───────────────────────────── protocol v1 and v2 ─────────────────────────────

    // What /.well-known/frogpkg.json announces.
    private static readonly string[] Protocols = ["v1", "v2"];
    private static readonly string[] Features = ["signatures-ed25519", "yank", "scoped-tokens", "docs", "llms.txt", "static-mirror"];

    private static void MapProtocol(WebApplication app, RegistryService registry)
    {
        Limits limits = app.Services.GetRequiredService<Limits>();

        app.MapGet("/.well-known/frogpkg.json", (HttpContext context) => Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["name"] = "frogpkg",
            ["protocols"] = Protocols,
            ["v1"] = "/v1/",
            ["v2"] = "/api/v2/",
            ["features"] = Features,
            ["signatureHeader"] = FrogSignatures.Header,
            ["cooldownHours"] = 24,
            ["archiveBase"] = registry.Options.ArchiveBase?.AbsoluteUri,
            ["kinds"] = RegistryService.Kinds,
            ["private"] = registry.Options.Private,
        })));

        app.MapGet("/healthz", () => Results.Text("ok"));
        app.MapGet("/readyz", Run(async context =>
        {
            long schema = await registry.Repository.Db.SchemaVersionAsync(context.RequestAborted);
            bool blobs = await registry.Blobs.PingAsync(context.RequestAborted);
            return blobs ? Results.Text($"ok schema {schema}") : Results.Text("blob store unreachable", statusCode: 503);
        }));

        // v1: what frog speaks today (Docs/PACKAGES.md), byte for byte.
        app.MapGet("/v1/packages/{name}", async (HttpContext context, string name) =>
        {
            // What ships with Froglet is never installed: frog explains, an older frog fails as for any unknown name.
            if (BundledPackages.IsToolchainName(name))
            {
                await Json(context, 404, BundledPackages.Shipped.V1Refusal(name));
                return;
            }
            if (!FletPackageMetadata.IsValidName(name))
            {
                await ApiError(context, 404, $"Package '{name}' does not exist in this registry.");
                return;
            }
            if (await registry.IndexJsonAsync(name, context.RequestAborted) is not { } index)
            {
                await ApiError(context, 404, $"Package '{name}' does not exist in this registry.");
                return;
            }
            context.Response.Headers.ETag = index.ETag;
            context.Response.Headers.CacheControl = BlobKeys.CacheControl(registry.Options.Private ? BlobCache.Private : BlobCache.Short);
            if (!registry.Options.Private)
                context.Response.Headers.AccessControlAllowOrigin = "*"; // public data, read anonymously (runnable examples)
            if (context.Request.Headers.IfNoneMatch == index.ETag)
            {
                context.Response.StatusCode = 304;
                return;
            }
            await Json(context, 200, index.Json);
        });

        app.MapGet("/v1/packages/{name}/{file}", async (HttpContext context, string name, string file) =>
        {
            if (BundledPackages.IsToolchainName(name))
            {
                await Json(context, 404, BundledPackages.Shipped.V1Refusal(name));
                return;
            }
            string version = file.EndsWith(".zip", StringComparison.Ordinal) ? file[..^4] : "";
            if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _))
            {
                await ApiError(context, 400, "Invalid name or version.");
                return;
            }
            VersionRecord? record = await registry.Repository.VersionAsync(name, version, context.RequestAborted);
            if (record is null)
            {
                await ApiError(context, 404, $"{name} {version} does not exist in this registry.");
                return;
            }
            registry.CountDownload(name, version);
            if (registry.Options.ArchiveBase is { } cdn)
            {
                context.Response.Redirect(new Uri(cdn, BlobKeys.Archive(name, version)).AbsoluteUri, permanent: false);
                return;
            }
            byte[]? archive = await registry.Blobs.GetAsync(RegistryService.ArchiveKey(record.Entry.Integrity), context.RequestAborted);
            if (archive is null)
            {
                await ApiError(context, 503, "The archive is temporarily unavailable.");
                return;
            }
            context.Response.ContentType = "application/zip";
            context.Response.Headers.CacheControl = BlobKeys.CacheControl(registry.Options.Private ? BlobCache.Private : BlobCache.Immutable);
            if (!registry.Options.Private)
                context.Response.Headers.AccessControlAllowOrigin = "*";
            context.Response.Headers.ETag = "\"" + record.Entry.Integrity[7..] + "\"";
            context.Response.ContentLength = archive.Length;
            await context.Response.Body.WriteAsync(archive, context.RequestAborted);
        });

        async Task<FrogSearchHit[]> SearchHits(HttpContext context, string query)
        {
            List<PackageSummary> hits = await registry.Repository.SearchAsync(query, 50, context.RequestAborted);
            List<FrogSearchHit> result = [];
            foreach (PackageSummary hit in hits.Where(hit => hit.Latest is not null && Visible(context, hit.Name)))
            {
                result.Add(new FrogSearchHit(hit.Name, hit.Latest!, hit.Description,
                    hit.Keywords?.Split(' ', StringSplitOptions.RemoveEmptyEntries), 0,
                    Kind: hit.Kind == RegistryService.FrogletPack ? FrogPublishedVersion.PackKind : null));
            }
            return result.ToArray();
        }
        static string QueryOf(HttpContext context)
        {
            string query = context.Request.Query["q"].ToString();
            return query.Length > 200 ? query[..200] : query;
        }

        // v1 lists what frog can install, so never a bundled package.
        app.MapGet("/v1/search", async (HttpContext context) =>
            await Json(context, 200, FrogJson.Serialize(await SearchHits(context, QueryOf(context)))));

        // v2 shows the bundled packages that match first, marked "bundled", then the registry's.
        app.MapGet("/api/v2/search", async (HttpContext context) =>
        {
            string query = QueryOf(context);
            JsonArray result = [];
            foreach (FletBundledPackage package in BundledPackages.Shipped.Search(query))
                result.Add(BundledHit(package));
            foreach (JsonNode? hit in JsonNode.Parse(FrogJson.Serialize(await SearchHits(context, query)))!.AsArray())
                result.Add(hit?.DeepClone());
            await Json(context, 200, Encoding.UTF8.GetBytes(result.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        });

        // The packages that ship with this build's Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md §7.2).
        app.MapGet("/api/v2/bundled", (HttpContext context) => Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["froglet"] = BundledPackages.Shipped.FrogletVersion,
            ["packages"] = BundledPackages.Shipped.All.Select(BundledPackages.Shipped.Entry).ToArray(),
        })));

        async Task Publish(HttpContext context)
        {
            string ip = Ip(context, registry);
            // Counted before the token is looked at, so tokens cannot be guessed at speed.
            if (!limits.Publish.TryAcquire(ip, out TimeSpan wait))
            {
                context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                await ApiError(context, 429, $"Too many publish attempts from {ip}: at most {limits.Publish.Limit} a minute.");
                return;
            }
            Caller? caller = await registry.AuthenticateAsync(context.Request.Headers.Authorization, context.RequestAborted);
            if (caller is null)
            {
                await registry.Repository.AuditAsync(null, "publish-unauthenticated", null, null, ip, context.RequestAborted);
                await ApiError(context, 401, "Missing or invalid publish token.");
                return;
            }
            if (!await registry.Repository.CountAttemptAsync("publish:" + caller.User.Name, 120, TimeSpan.FromHours(1), context.RequestAborted))
            {
                await ApiError(context, 429, "Too many publishes from this account in an hour.");
                return;
            }
            if (context.Request.ContentLength > FrogArchive.MaxArchiveBytes)
            {
                await ApiError(context, 413, "Archive too large.");
                return;
            }
            context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = FrogArchive.MaxArchiveBytes;
            byte[] body = await ReadBounded(context.Request.Body, FrogArchive.MaxArchiveBytes, context.RequestAborted);
            FrogPublishedVersion published = await registry.PublishAsync(caller, body, context.Request.Headers[FrogSignatures.Header], ip,
                context.RequestAborted, context.Request.Headers[FrogSources.Header]);
            await Json(context, 201, FrogJson.Serialize(published));
        }
        app.MapPut("/v1/packages", Publish);
        app.MapPut("/api/v2/packages", Publish);

        // v2: what frogpkg adds; JSON in, JSON out, tokens with scopes.
        app.MapGet("/api/v2", (HttpContext context) => Json(context, 200, Encoding.UTF8.GetBytes(ApiDescription)));

        app.MapGet("/api/v2/packages/{name}", async (HttpContext context, string name) =>
        {
            if (BundledPackages.Shipped.Find(name) is { } shipped)
            {
                await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(BundledPackages.Shipped.Entry(shipped)));
                return;
            }
            if (!FletPackageMetadata.IsValidName(name) || await registry.Repository.PackageAsync(name, context.RequestAborted) is not { } package)
            {
                await ApiError(context, 404, $"Package '{name}' does not exist in this registry.");
                return;
            }
            List<VersionRecord> versions = await registry.Repository.VersionsAsync(name, c: context.RequestAborted);
            List<string> owners = await registry.Repository.OwnersAsync(name, c: context.RequestAborted);
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
            {
                ["name"] = package.Name,
                ["kind"] = package.Kind,
                ["latest"] = package.Latest,
                ["description"] = package.Description,
                ["owners"] = owners,
                // The owner a name carries (owner.name), the new name an old one moved to, and the old names of this one.
                ["owner"] = FletPackageNaming.OwnerOf(package.Name),
                ["movedTo"] = (await registry.Repository.AliasAsync(name, context.RequestAborted))?.Target,
                ["aliases"] = await registry.Repository.AliasesOfAsync(name, context.RequestAborted),
                ["downloads"] = package.Downloads,
                ["docs"] = package.Latest is null ? null : $"/docs/{name}/{package.Latest}/",
                // For a pack: what its latest version brings today, resolved as frog add would (cooldown included).
                ["pack"] = package.Kind == RegistryService.FrogletPack && package.Latest is not null
                    ? await registry.PackContentsAsync(name, package.Latest, context.RequestAborted)
                    : null,
                ["versions"] = versions.Select(v => new Dictionary<string, object?>
                {
                    ["version"] = v.Version,
                    ["publishedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(v.PublishedAt),
                    ["publisher"] = v.Publisher,
                    ["yanked"] = v.Yanked,
                    ["integrity"] = v.Entry.Integrity,
                    ["signer"] = v.Entry.Signature?.KeyId,
                    ["capabilities"] = v.Entry.DeclaredCapabilities,
                    // Where its source and web page are, as its manifest said (shown, never fetched).
                    ["repository"] = v.Entry.Repository,
                    ["homepage"] = v.Entry.Homepage,
                    // The commit and tag it was published from, as the publisher's frog read them.
                    ["source"] = v.Entry.Source is { } source ? new Dictionary<string, object?> { ["commit"] = source.Commit, ["tag"] = source.Tag } : null,
                    // A pack's members as its manifest asks for them (Docs/DESIGN-PACKS.md §5).
                    ["members"] = v.Entry.IsPack
                        ? v.Entry.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                            .Select(pair => new Dictionary<string, object?> { ["name"] = pair.Key, ["range"] = pair.Value }).ToArray()
                        : null,
                    ["docs"] = v.DocStatus,
                    ["downloads"] = v.Downloads,
                }).ToArray(),
            }));
        });

        // What a runnable example of this version loads, checked against these integrities in the reader's browser.
        app.MapGet("/api/v2/packages/{name}/{version}/runnable", async (HttpContext context, string name, string version) =>
        {
            context.Response.Headers.AccessControlAllowOrigin = "*";
            if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _) ||
                await registry.Repository.VersionAsync(name, version, context.RequestAborted) is null)
            {
                await ApiError(context, 404, $"{name} {version} does not exist in this registry.");
                return;
            }
            RunnableClosure closure = await registry.RunnableAsync(name, version, context.RequestAborted);
            // The closure changes only when a dependency publishes or yanks: a second page of the package (or a reload)
            // takes it from the cache, as the index's other short-lived answers.
            context.Response.Headers.CacheControl = BlobKeys.CacheControl(BlobCache.Short);
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new
            {
                runnable = closure.Runnable,
                reason = closure.Reason,
                packages = closure.Packages.Select(package => new { name = package.Name, version = package.Version, integrity = package.Integrity, url = package.Url }),
            }));
        });

        app.MapGet("/api/v2/packages/{name}/dependents", async (HttpContext context, string name) =>
        {
            List<Dependent> dependents = FletPackageMetadata.IsValidName(name)
                ? await registry.Repository.DependentsAsync(name, 200, context.RequestAborted)
                : [];
            // Each dependent's kind, so a member's page can list the packs that bring it apart from the libraries.
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(dependents.Where(d => Visible(context, d.Package)).Select(d => new { package = d.Package, version = d.Version, range = d.Range, kind = d.Kind })));
        });

        async Task Yank(HttpContext context, string name, string version, bool yanked)
        {
            string ip = Ip(context, registry);
            if (!limits.ApiWrites.TryAcquire(ip, out _))
            {
                await ApiError(context, 429, "Too many requests.");
                return;
            }
            Caller? caller = await registry.AuthenticateAsync(context.Request.Headers.Authorization, context.RequestAborted);
            if (caller is null)
            {
                await ApiError(context, 401, "Missing or invalid token.");
                return;
            }
            if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _))
            {
                await ApiError(context, 400, "Invalid name or version.");
                return;
            }
            await registry.YankAsync(caller, name, version, yanked, ip, context.RequestAborted);
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new { name, version, yanked }));
        }
        app.MapPost("/api/v2/packages/{name}/{version}/yank", (HttpContext context, string name, string version) => Yank(context, name, version, true));
        app.MapPost("/api/v2/packages/{name}/{version}/unyank", (HttpContext context, string name, string version) => Yank(context, name, version, false));

        app.MapGet("/api/v2/users/{name}", async (HttpContext context, string name) =>
        {
            if (!FrogRegistryTokens.IsValidOwner(name) || await registry.Repository.UserAsync(name, context.RequestAborted) is not { Disabled: false } user)
            {
                await ApiError(context, 404, $"There is no publisher '{name}'.");
                return;
            }
            List<SigningKey> keys = await registry.Repository.KeysAsync(user.Id, context.RequestAborted);
            List<PackageSummary> packages = await registry.Repository.PackagesOfAsync(user.Id, context.RequestAborted);
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
            {
                ["name"] = user.Name,
                ["verified"] = user.IsVerified,
                ["keys"] = keys.Select(key => new { keyId = key.KeyId, publicKey = key.PublicKey, label = key.Label, revoked = key.RevokedAt is not null }).ToArray(),
                ["packages"] = packages.Select(package => package.Name).ToArray(),
            }));
        });

        // An owner: an account or an organisation, its members, its verified domain (a badge, never part of a name), and
        // the packages published under it (owner.*).
        app.MapGet("/api/v2/owners/{name}", async (HttpContext context, string name) =>
        {
            // std and froglet: the toolchain, whose packages ship with Froglet.
            if (FletPackageNaming.IsLanguageOwner(name))
            {
                await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
                {
                    ["name"] = name,
                    ["kind"] = "toolchain",
                    ["displayName"] = "Froglet toolchain",
                    ["froglet"] = BundledPackages.Shipped.FrogletVersion,
                    ["packages"] = BundledPackages.Shipped.OfOwner(name).Select(package => new
                    {
                        name = package.Name, latest = BundledPackages.Shipped.FrogletVersion, description = package.Description, bundled = true,
                    }).ToArray(),
                }));
                return;
            }
            if (!FrogRegistryTokens.IsValidOwner(name) || await registry.OwnerAsync(name, context.RequestAborted) is not { } owner)
            {
                await ApiError(context, 404, $"There is no account or organisation '{name}'.");
                return;
            }
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
            {
                ["name"] = owner.Name,
                ["kind"] = owner.Kind,
                ["displayName"] = owner.DisplayName,
                ["verified"] = owner.Verified,
                ["domain"] = owner.Domain is { } domain
                    ? new { name = domain.Domain, verifiedAt = DateTimeOffset.FromUnixTimeMilliseconds(domain.VerifiedAt!.Value), by = domain.VerifiedBy }
                    : null,
                ["members"] = owner.Members.Select(member => new { name = member.User, role = member.Role }).ToArray(),
                ["packages"] = owner.Packages.Select(package => new { name = package.Name, latest = package.Latest, description = package.Description }).ToArray(),
            }));
        });

        app.MapPost("/api/v2/me/keys", async (HttpContext context) =>
        {
            string ip = Ip(context, registry);
            if (!limits.ApiWrites.TryAcquire(ip, out _))
            {
                await ApiError(context, 429, "Too many requests.");
                return;
            }
            Caller? caller = await registry.AuthenticateAsync(context.Request.Headers.Authorization, context.RequestAborted);
            if (caller is null)
            {
                await ApiError(context, 401, "Missing or invalid token.");
                return;
            }
            if (!caller.May(TokenScopes.Keys))
            {
                await ApiError(context, 403, "This token may not manage keys (its scopes do not include 'keys').");
                return;
            }
            Dictionary<string, string?>? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<Dictionary<string, string?>>(context.Request.Body, cancellationToken: context.RequestAborted);
            }
            catch (JsonException)
            {
                await ApiError(context, 400, "Expected {\"publicKey\": \"…\", \"label\": \"…\"}.");
                return;
            }
            string keyId = await registry.AddKeyAsync(caller.User, body?.GetValueOrDefault("publicKey") ?? "", body?.GetValueOrDefault("label"), ip,
                context.RequestAborted);
            await Json(context, 201, JsonSerializer.SerializeToUtf8Bytes(new { keyId }));
        });

        MapAiSkills(app, registry, limits);
    }

    private static async Task<byte[]> ReadBounded(Stream body, long limit, CancellationToken cancellation)
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellation).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > limit)
                throw new RegistryException(413, "Archive too large.");
        }
        return buffer.ToArray();
    }

    private const string ApiDescription = """
        {
          "protocol": "frogpkg v2",
          "routes": {
            "GET /api/v2/search?q=": "search hits (as v1), the packages that ship with Froglet first, marked bundled",
            "GET /api/v2/bundled": "the packages that ship with this Froglet release: never installed, never published",
            "GET /api/v2/packages/{name}": "package, owners, versions (yanked, signer, capabilities, docs status); bundled: true for std.* and froglet.*",
            "GET /api/v2/packages/{name}/dependents": "packages that depend on it",
            "PUT /api/v2/packages": "publish (as PUT /v1/packages); Frog-Signature header when signed, Frog-Source with the commit and tag; token scope 'publish'",
            "POST /api/v2/packages/{name}/{version}/yank": "token scope 'yank', owner",
            "POST /api/v2/packages/{name}/{version}/unyank": "token scope 'yank', owner",
            "GET /api/v2/users/{name}": "publisher, verified, signing keys, packages",
            "GET /api/v2/owners/{name}": "account or organisation: kind, members, verified domain, its owner.* packages",
            "POST /api/v2/me/keys": "{\"publicKey\": base64, \"label\": text}; token scope 'keys'",
            "GET /api/v2/packages/{name}/{version}/ai": "the version's AI skills: origin, sha256, review, quarantine, reports, diff from the previous version",
            "GET /api/v2/packages/{name}/{version}/ai/{skill}": "a skill's text, text/plain",
            "POST /api/v2/packages/{name}/{version}/ai/{skill}/report": "{\"reason\": text}; any token; one report per account and skill",
            "GET /api/v2/me/notifications": "notices sent to the token's account (a skill held back or released)"
          },
          "v1": "GET /v1/packages/{name}, GET /v1/packages/{name}/{version}.zip, GET /v1/search?q=, PUT /v1/packages (Docs/PACKAGES.md)"
        }
        """;

    // ───────────────────────────── runnable examples: /run/ ─────────────────────────────

    [GeneratedRegex("^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}(/[A-Za-z0-9_][A-Za-z0-9._-]{0,127}){0,8}$")]
    private static partial Regex RunPath();

    private static readonly Dictionary<string, string> RunTypes = new(StringComparer.Ordinal)
    {
        [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8", [".wasm"] = "application/wasm", [".dat"] = "application/octet-stream",
        [".css"] = "text/css; charset=utf-8", [".ttf"] = "font/ttf", [".woff2"] = "font/woff2", [".svg"] = "image/svg+xml",
    };

    /// <summary>
    /// The Froglet playground (the frame a runnable example runs in, the .NET runtime, the parent-side script and the
    /// code block's editor), served from the folder the operator named (--playground): never from a CDN. Paths are checked
    /// segment by segment and must stay inside their folder; links are not followed; a precompressed .br is sent
    /// when the browser takes Brotli. Every answer carries the frame's sandbox policy (SecurityHeaders).
    /// </summary>
    private static void MapRun(WebApplication app, RegistryService registry)
    {
        IResult Serve(HttpContext context, string? path, bool immutable)
        {
            string? root = registry.Options.PlaygroundDirectory;
            return root is null || path is null ? Results.NotFound() : ServeStatic(context, root, path, immutable);
        }

        // What pages load: under the build's id, so a year of caching is safe (a new build is a new folder).
        app.MapGet("/run/b/{build}/{**path}", (HttpContext context, string build, string? path) =>
            registry.Run is { } run && build == run.Build ? Serve(context, path, immutable: true) : Results.NotFound());
        // The same files at a stable address, for embedding sites: revalidated after five minutes.
        app.MapGet("/run/{**path}", (HttpContext context, string? path) =>
            path?.StartsWith("b/", StringComparison.Ordinal) == true ? Results.NotFound() : Serve(context, path, immutable: false));
    }

    internal static IResult ServeStatic(HttpContext context, string root, string path, bool immutable = false)
    {
        if (!RunPath().IsMatch(path) || path.Split('/').Any(segment => segment is "." or ".."))
            return Results.NotFound();
        string extension = Path.GetExtension(path);
        if (!RunTypes.TryGetValue(extension, out string? type))
            return Results.NotFound();
        string folder = Path.GetFullPath(root);
        string file = Path.GetFullPath(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!file.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(file) ||
            new FileInfo(file).LinkTarget is not null)
            return Results.NotFound();
        context.Response.Headers.CacheControl = immutable
            ? "public, max-age=31536000, immutable"
            : path.StartsWith("_framework/", StringComparison.Ordinal) && path != "_framework/dotnet.js"
                ? "public, max-age=86400"
                : "public, max-age=300";
        context.Response.Headers.Vary = "Accept-Encoding";
        string brotli = file + ".br";
        bool compressed = context.Request.Headers.AcceptEncoding.ToString().Contains("br", StringComparison.Ordinal) && File.Exists(brotli) &&
                          new FileInfo(brotli).LinkTarget is null;
        string sent = compressed ? brotli : file;
        FileInfo info = new(sent);
        // A text file shipped without its Brotli copy is compressed once, kept in memory.
        byte[]? packed = !compressed && context.Request.Headers.AcceptEncoding.ToString().Contains("br", StringComparison.Ordinal)
            ? Compressed(file, info, extension)
            : null;
        // Validators, so an expired copy costs a 304 and not the file again.
        Microsoft.Net.Http.Headers.EntityTagHeaderValue tag = new(
            "\"" + $"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}{(compressed || packed is not null ? "-br" : "")}" + "\"");
        if (compressed || packed is not null)
            context.Response.Headers.ContentEncoding = "br";
        return packed is not null
            ? Results.Bytes(packed, type, lastModified: info.LastWriteTimeUtc, entityTag: tag)
            : Results.File(sent, type, lastModified: info.LastWriteTimeUtc, entityTag: tag);
    }

    private const long MaxCompressedBytes = 64L * 1024 * 1024;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Length, long Ticks, byte[] Bytes)> CompressedFiles =
        new(StringComparer.Ordinal);
    private static long _compressedTotal;

    /// <summary>The Brotli form of a text file (js, css, json, html, svg) from 1 kB to 16 MB, compressed on first use.</summary>
    private static byte[]? Compressed(string file, FileInfo info, string extension)
    {
        if (extension is not (".js" or ".mjs" or ".css" or ".json" or ".html" or ".svg") || info.Length is < 1024 or > 16 * 1024 * 1024)
            return null;
        if (CompressedFiles.TryGetValue(file, out var cached) && cached.Length == info.Length && cached.Ticks == info.LastWriteTimeUtc.Ticks)
            return cached.Bytes;
        if (Interlocked.Read(ref _compressedTotal) > MaxCompressedBytes)
            return null;
        byte[] raw = File.ReadAllBytes(file);
        using MemoryStream output = new();
        using (System.IO.Compression.BrotliStream brotli = new(output, System.IO.Compression.CompressionLevel.SmallestSize))
            brotli.Write(raw);
        byte[] bytes = output.ToArray();
        CompressedFiles[file] = (info.Length, info.LastWriteTimeUtc.Ticks, bytes);
        Interlocked.Add(ref _compressedTotal, bytes.Length);
        return bytes;
    }

    // ───────────────────────────── site ─────────────────────────────

    private static void MapSite(WebApplication app, RegistryService registry)
    {
        Pages pages = app.Services.GetRequiredService<Pages>();
        app.MapGet("/", Run(pages.Home));
        app.MapGet("/search", Run(pages.Search));
        app.MapGet("/search/suggest", Run(pages.Suggest));
        app.MapGet("/bundled", Run(pages.BundledList));
        app.MapGet("/packages/{name}", (HttpContext context, string name) => pages.Package(context, name, null));
        app.MapGet("/packages/{name}/settings", (HttpContext context, string name) => pages.Settings(context, name));
        app.MapGet("/packages/{name}/{version}", (HttpContext context, string name, string version) => pages.Package(context, name, version));
        app.MapGet("/packages/{name}/{version}/assets/{**path}", (HttpContext context, string name, string version, string? path) =>
            pages.PackageAsset(context, name, version, path));
        app.MapPost("/packages/{name}/settings/yank", (HttpContext context, string name) => pages.SettingsAction(context, name, "yank"));
        app.MapPost("/packages/{name}/settings/unyank", (HttpContext context, string name) => pages.SettingsAction(context, name, "unyank"));
        app.MapPost("/packages/{name}/settings/owners/add", (HttpContext context, string name) => pages.SettingsAction(context, name, "owners/add"));
        app.MapPost("/packages/{name}/settings/owners/remove", (HttpContext context, string name) => pages.SettingsAction(context, name, "owners/remove"));
        app.MapGet("/users/{name}", (HttpContext context, string name) => pages.Publisher(context, name));
        app.MapGet("/login", Run(context => pages.LoginForm(context)));
        app.MapPost("/login", Run(pages.Login));
        app.MapPost("/logout", Run(pages.Logout));
        app.MapGet("/register", Run(context => pages.RegisterForm(context)));
        app.MapPost("/register", Run(pages.Register));
        app.MapGet("/account", Run(context => pages.Account(context)));
        app.MapPost("/account/tokens", Run(pages.CreateToken));
        app.MapPost("/account/tokens/revoke", Run(pages.RevokeToken));
        app.MapPost("/account/keys", Run(pages.AddKey));
        app.MapPost("/account/keys/revoke", Run(pages.RevokeKey));
        app.MapPost("/account/password", Run(pages.ChangePassword));

        // The site's scripts (embedded; versioned URLs, cached a year).
        foreach (string asset in new[] { "theme-init.js", "app.js" })
        {
            string name = asset;
            app.MapGet("/static/" + name, (HttpContext context) => Asset(context, name));
        }
        // The pages' style sheet, compiled by MOSS from ui/site.moss when the registry starts.
        app.MapGet("/static/site.css", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = context.Request.Query["v"] == SiteUi.Default.CssVersion
                ? BlobKeys.CacheControl(BlobCache.Immutable)
                : "public, max-age=300";
            return Results.Bytes(SiteUi.Default.CssBytes, "text/css; charset=utf-8");
        });

        app.MapFallback(async (HttpContext context) =>
        {
            if (IsApi(context))
            {
                await ApiError(context, 404, "Unknown route.");
                return;
            }
            IResult page = await pages.NotFound(context, "There is nothing here.");
            await page.ExecuteAsync(context);
        });
    }

    // ───────────────────────────── docs ─────────────────────────────

    private static void MapDocs(WebApplication app, RegistryService registry)
    {
        Pages pages = app.Services.GetRequiredService<Pages>();
        // One build of old docs at a time (see below): a reader cannot start many.
        SemaphoreSlim docBuilds = new(1, 1);

        app.MapGet("/llms.txt", Run(async context =>
        {
            List<PackageSummary> popular = await registry.Repository.PopularAsync(LlmsTxt.MaxPackagesListed, context.RequestAborted);
            long total = await registry.Repository.PackageCountAsync(context.RequestAborted);
            return Results.Text(LlmsTxt.ForRegistry(popular, total, registry.Options.PublicUrl), "text/plain; charset=utf-8");
        }));

        app.MapGet("/docs/{name}/llms.txt", async (HttpContext context, string name) =>
        {
            if (!FletPackageMetadata.IsValidName(name) || await registry.Repository.PackageAsync(name, context.RequestAborted) is not { } package)
                return Results.NotFound();
            List<VersionRecord> versions = await registry.Repository.VersionsAsync(name, c: context.RequestAborted);
            return Results.Text(LlmsTxt.ForPackage(name, package.Description, versions, registry.Options.PublicUrl), "text/plain; charset=utf-8");
        });

        app.MapGet("/docs/{name}", (string name) => Results.Redirect($"/docs/{Uri.EscapeDataString(name)}/latest/"));
        app.MapGet("/docs/{name}/index.html", (string name) => Results.Redirect($"/docs/{Uri.EscapeDataString(name)}/latest/index.html"));

        // frog-docs' version selector (its Versions, frog-docs/src/output.rs): newest first, releases before
        // pre-releases, yanked versions left out; versions.js for pages read from file://, where fetch is refused.
        async Task<(string Json, List<string> Versions)?> VersionsOf(HttpContext context, string name)
        {
            // A package that ships with Froglet has one version: the release this registry was built with.
            if (BundledPackages.Shipped.Find(name) is not null)
            {
                List<string> release = [BundledPackages.Shipped.FrogletVersion];
                return (JsonSerializer.Serialize(new { package = name, latest = release[0], versions = release }), release);
            }
            if (!FletPackageMetadata.IsValidName(name))
                return null;
            List<VersionRecord> all = await registry.Repository.VersionsAsync(name, c: context.RequestAborted);
            if (all.Count == 0)
                return null;
            List<string> versions = all.Where(v => !v.Yanked).Select(v => v.Version).Reverse()
                .OrderBy(v => v.Contains('-') ? 1 : 0).ToList();
            string json = JsonSerializer.Serialize(new { package = name, latest = versions.FirstOrDefault(), versions });
            return (json, versions);
        }
        app.MapGet("/docs/{name}/versions.json", async Task<IResult> (HttpContext context, string name) =>
            await VersionsOf(context, name) is { } found
                ? Results.Text(found.Json, "application/json; charset=utf-8") : Results.NotFound());
        app.MapGet("/docs/{name}/versions.js", async Task<IResult> (HttpContext context, string name) =>
            await VersionsOf(context, name) is { } found
                ? Results.Text("window.__FD_VERSIONS__=" + found.Json + ";", "text/javascript; charset=utf-8") : Results.NotFound());
        app.MapGet("/docs/{name}/versions.html", async Task<IResult> (HttpContext context, string name) =>
        {
            if (await VersionsOf(context, name) is not { } found)
                return await pages.NotFound(context, "No such package.");
            return await pages.DocsPage(context, name, found.Versions.FirstOrDefault() ?? "", "Versions", null,
                new SiteModels.DocBody("versions", "")
                {
                    Name = name,
                    Versions = found.Versions.Select(v => new SiteModels.Link(v, SafeUrl.Path("docs", name, v) + "/")).ToList(),
                });
        });
        app.MapGet("/docs/{name}/{version}/{**path}", async Task<IResult> (HttpContext context, string name, string version, string? path) =>
        {
            FletBundledPackage? shipped = BundledPackages.Shipped.Find(name);
            if (shipped is null && !FletPackageMetadata.IsValidName(name))
                return await pages.NotFound(context, "No such package.");
            path = path?.TrimEnd('/');
            if (!string.IsNullOrEmpty(path) && (!BlobKeys.IsValid(path) || DocBuilder.IsReserved(path)))
                return await pages.NotFound(context, "No such page.");
            if (shipped is not null)
            {
                // Rendered from the catalog of this build, in memory (BundledDocs): one version, the release's.
                if (version == "latest")
                    return Results.Redirect(BundledDocs.Url(name, BundledPackages.Shipped.FrogletVersion) + (path ?? ""));
                if (version != BundledPackages.Shipped.FrogletVersion)
                    return await pages.NotFound(context, $"{name} ships with Froglet {BundledPackages.Shipped.FrogletVersion}: it has no version {version}.");
                BundledDocs.Rendered rendered = BundledDocs.For(BundledPackages.Shipped, shipped, registry.Options.PublicUrl);
                return await ServeDocs(context, name, version, path, DocListing.Read(rendered.Listing),
                    key => Task.FromResult(BundledDocs.Get(rendered, key)), BlobCache.Short);
            }
            if (version == "latest")
            {
                PackageSummary? package = await registry.Repository.PackageAsync(name, context.RequestAborted);
                return package?.Latest is { } latest
                    ? Results.Redirect($"/docs/{name}/{Uri.EscapeDataString(latest)}/{path ?? ""}")
                    : await pages.NotFound(context, $"There is no package '{name}'.");
            }
            if (!FletPackageMetadata.TryParseVersion(version, out _))
                return await pages.NotFound(context, "No such version.");
            byte[]? listingBytes = await registry.Blobs.GetAsync(BlobKeys.Doc(name, version, "_files.json"), context.RequestAborted);
            if (listingBytes is null)
            {
                bool exists = await registry.Repository.VersionAsync(name, version, context.RequestAborted) is not null;
                return exists
                    ? Results.Content("<!doctype html><title>Docs</title><p>The docs of this version are being built. Come back in a minute.</p>",
                        "text/html; charset=utf-8", statusCode: 404)
                    : await pages.NotFound(context, $"{name} has no version {version}.");
            }
            DocListing listing = DocListing.Read(listingBytes);
            if (listing.Format < DocListing.CurrentFormat)
            {
                // Built by a registry that stored HTML: built again, once, as models.
                await docBuilds.WaitAsync(context.RequestAborted);
                try
                {
                    listingBytes = await registry.Blobs.GetAsync(BlobKeys.Doc(name, version, "_files.json"), context.RequestAborted);
                    if (listingBytes is null || DocListing.Read(listingBytes).Format < DocListing.CurrentFormat)
                    {
                        await app.Services.GetRequiredService<DocBuilder>().BuildAsync(name, version, context.RequestAborted);
                        listingBytes = await registry.Blobs.GetAsync(BlobKeys.Doc(name, version, "_files.json"), context.RequestAborted);
                    }
                }
                finally
                {
                    docBuilds.Release();
                }
                listing = DocListing.Read(listingBytes!);
            }
            return await ServeDocs(context, name, version, path, listing,
                key => registry.Blobs.GetAsync(BlobKeys.Doc(name, version, key), context.RequestAborted), BlobCache.Immutable);
        });

        // A version's docs from its files, wherever they are kept: the blob store (a published version) or memory (a
        // package that ships with Froglet); the same pages either way.
        async Task<IResult> ServeDocs(HttpContext context, string name, string version, string? path, DocListing listing,
            Func<string, Task<byte[]?>> get, BlobCache rawCache)
        {
            path = (path ?? "").TrimEnd('/');

            async Task<SiteModels.DocNav?> NavigationAsync()
            {
                byte[]? nav = await get("_nav.json");
                return nav is null ? null : JsonSerializer.Deserialize<SiteModels.DocNav>(nav, DocBuilder.ModelJson);
            }

            async Task<IResult> Framed(string key, string title)
            {
                byte[]? stored = await get(key);
                if (stored is null || JsonSerializer.Deserialize<SiteModels.DocBody>(stored, DocBuilder.ModelJson) is not { } body)
                    return await pages.NotFound(context, "No such page.");
                // The registry's own models (SafeMarkdown.Model for the Markdown), stored by DocBuilder.
                return await pages.DocsPage(context, name, version, title, (await NavigationAsync())?.Marking(body.Url), body);
            }

            if (path.Length == 0)
                return listing.First is { } first ? await Framed("_page/" + first + ".json", name) : await Framed("_api/index.json", "API");
            if (path == "api")
                return await Framed("_api/index.json", "API");
            if (path.StartsWith("api/", StringComparison.Ordinal) && listing.Modules.Contains(path[4..]))
                return await Framed("_api/" + path[4..] + ".json", path[4..]);
            if (path == "examples")
                return await Framed("_examples.json", "Examples");
            if (path == "search")
            {
                string query = context.Request.Query["q"].ToString();
                byte[]? index = await get("_search.json");
                List<SearchEntry> entries = index is null ? [] : JsonSerializer.Deserialize<List<SearchEntry>>(index) ?? [];
                return await pages.DocsPage(context, name, version, "Search", await NavigationAsync(),
                    DocSearch.Model(entries, query.Length > 100 ? query[..100] : query));
            }
            if (listing.Files.Contains(path) && DocBuilder.ContentTypeOf(path) is { } type)
            {
                byte[]? content = await get(path);
                if (content is null)
                    return await pages.NotFound(context, "No such page.");
                context.Response.Headers.CacheControl = BlobKeys.CacheControl(rawCache);
                return Results.Bytes(content, type);
            }
            if (listing.Files.Contains(path + ".md"))
                return await Framed("_page/" + path + ".md.json", path);
            return await pages.NotFound(context, "No such page.");
        }
    }
}
