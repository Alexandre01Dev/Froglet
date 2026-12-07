using Froglet.ProjectSystem;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Packages;
using Froglet.Registry;
using Froglet.Registry.Docs;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Froglet.Registry.Tests;

/// <summary>
/// One frogpkg node on 127.0.0.1 with a SQLite store and blobs in a temporary folder, and the helpers the tests share:
/// accounts, tokens, archives (well-formed or hostile), publishing, signing in.
/// </summary>
public sealed partial class RegistryFixture : IAsyncDisposable
{
    public string Root { get; }
    public WebApplication App { get; }
    public Uri Address { get; }
    public RegistryService Registry { get; }
    public HttpClient Http { get; }

    private RegistryFixture(string root, WebApplication app)
    {
        Root = root;
        App = app;
        Address = RegistryApp.Address(app);
        Registry = app.Services.GetRequiredService<RegistryService>();
        Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = Address };
    }

    public static async Task<RegistryFixture> StartAsync(Action<RegistryOptions>? configure = null, IBlobStore? blobs = null)
    {
        Passwords.IterationsInUse = 1_000; // the production count is tested separately; here it would only slow every login
        string root = Path.Combine(Path.GetTempPath(), "frogpkg-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        RegistryOptions options = new()
        {
            Database = "sqlite:" + Path.Combine(root, "registry.db"),
            Blobs = "file:" + Path.Combine(root, "blobs"),
            Port = 0,
            Worker = false, // tests run jobs themselves (RunJobsAsync), so nothing happens behind their back
            // Most tests exercise publishing under the names packages had before owners, which the live registry still
            // holds until its migration; the tests of owner.name names turn this off (OwnerTests).
            LegacyNames = true,
        };
        configure?.Invoke(options);
        WebApplication app = await RegistryApp.CreateAsync(options, logging => logging.SetMinimumLevel(LogLevel.None), blobs);
        await app.StartAsync();
        return new RegistryFixture(root, app);
    }

    public Repository Store => Registry.Repository;

    public async Task<User> UserAsync(string name, string password = "correct horse battery", bool admin = false)
    {
        long id = await Store.CreateUserAsync(name, Passwords.Hash(password), admin);
        return (await Store.UserByIdAsync(id))!;
    }

    public async Task<string> TokenAsync(User user, TokenScopes scopes = TokenScopes.All, IReadOnlyList<string>? packages = null,
        TimeSpan? lifetime = null) =>
        (await Registry.CreateTokenAsync(user, "test", scopes, packages, lifetime ?? TimeSpan.FromDays(30), null)).Token;

    public async Task<int> RunJobsAsync()
    {
        Worker worker = new(Registry, App.Services.GetRequiredService<DocBuilder>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Worker>.Instance);
        return await worker.DrainAsync();
    }

    public FrogHttpRegistry Client() => new(Address);

    /// <summary>
    /// A valid package archive, packed by frog's own packer from a folder written here — with its documentation package
    /// under docs/, as frog publish packs it, unless <paramref name="docs"/> is false (a frog that predates them).
    /// </summary>
    public byte[] Archive(string name, string version = "1.0.0", string? source = null, string manifestExtra = "",
        IReadOnlyDictionary<string, string>? files = null, bool docs = true, IReadOnlyDictionary<string, byte[]>? binaries = null)
    {
        string folder = Path.Combine(Root, "src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, $"{FletProjectManifest.DefaultFileName}"),
            $"name {name}\nversion {version}\nlicense MIT\ndescription A test package\n{manifestExtra}\n");
        File.WriteAllText(Path.Combine(folder, Froglet.ProjectSystem.FletPackageNaming.ShortName(name) + ".flet"),
            source ?? "/// Says hello.\n///\n/// Twice if needed.\nexport fun hello(who: String): String {\n    return \"hi \" + who;\n}\n");
        foreach ((string path, string text) in files ?? new Dictionary<string, string>())
        {
            string target = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text);
        }
        foreach ((string path, byte[] bytes) in binaries ?? new Dictionary<string, byte[]>())
        {
            string target = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, bytes);
        }
        return docs ? FrogArchive.Pack(folder, FrogDocPackage.Build(folder)) : FrogArchive.Pack(folder);
    }

    /// <summary>A zip whose entries are written as given: names, contents — whatever a hostile publisher sends.</summary>
    public static byte[] RawZip(params (string Name, byte[] Content)[] entries)
    {
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in entries)
            {
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using Stream output = entry.Open();
                output.Write(content);
            }
        }
        return stream.ToArray();
    }

    /// <summary>An archive with a hand-written docs/ (whatever a hostile publisher writes there), and valid sources.</summary>
    public static byte[] ArchiveWithDocs(string name, IReadOnlyDictionary<string, string> docs, string version = "1.0.0")
    {
        List<(string, byte[])> entries = [($"{FletProjectManifest.DefaultFileName}", Manifest(name, version)),
            (name + ".flet", Encoding.UTF8.GetBytes("/// Hello.\nexport fun hello(): String { return \"hi\"; }\n"))];
        entries.AddRange(docs.Select(pair => ("docs/" + pair.Key, Encoding.UTF8.GetBytes(pair.Value))));
        return RawZip([.. entries]);
    }

    public static byte[] Manifest(string name, string version = "1.0.0") =>
        Encoding.UTF8.GetBytes($"name {name}\nversion {version}\nlicense MIT\n");

    public async Task<HttpResponseMessage> PublishAsync(string? token, byte[] archive, FrogSignature? signature = null, string? source = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, "v1/packages") { Content = new ByteArrayContent(archive) };
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (signature is not null)
            request.Headers.TryAddWithoutValidation(FrogSignatures.Header, FrogSignatures.ToHeader(signature));
        if (source is not null)
            request.Headers.TryAddWithoutValidation(FrogSources.Header, source);
        return await Http.SendAsync(request);
    }

    // ───────────────────────────── browser ─────────────────────────────

    [GeneratedRegex("name=\"_csrf\" value=\"([^\"]+)\"")]
    private static partial Regex CsrfField();

    /// <summary>A browser: cookies kept by hand, the CSRF token read from the last page.</summary>
    public sealed class Browser(RegistryFixture fixture)
    {
        private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

        public string? Csrf { get; private set; }

        public IReadOnlyDictionary<string, string> Cookies => _cookies;

        public List<string> SetCookieHeaders { get; } = [];

        public async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> GetAsync(string path)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, path);
            return await SendAsync(request);
        }

        public async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> PostAsync(string path,
            IEnumerable<KeyValuePair<string, string>> form, string? csrf = "page", string? origin = "self", string? fetchSite = "same-origin")
        {
            List<KeyValuePair<string, string>> fields = [.. form];
            if (csrf is not null)
                fields.Add(new("_csrf", csrf == "page" ? Csrf ?? "" : csrf));
            using HttpRequestMessage request = new(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) };
            if (origin is not null)
                request.Headers.TryAddWithoutValidation("Origin", origin == "self" ? fixture.Address.GetLeftPart(UriPartial.Authority) : origin);
            if (fetchSite is not null)
                request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", fetchSite);
            return await SendAsync(request);
        }

        private async Task<(HttpStatusCode, string, HttpResponseMessage)> SendAsync(HttpRequestMessage request)
        {
            if (_cookies.Count > 0)
                request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", _cookies.Select(pair => $"{pair.Key}={pair.Value}")));
            HttpResponseMessage response = await fixture.Http.SendAsync(request);
            if (response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? setCookies))
            {
                foreach (string header in setCookies)
                {
                    SetCookieHeaders.Add(header);
                    string pair = header.Split(';')[0];
                    int equals = pair.IndexOf('=');
                    string value = pair[(equals + 1)..];
                    if (value.Length == 0 || header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase))
                        _cookies.Remove(pair[..equals]);
                    else
                        _cookies[pair[..equals]] = value;
                }
            }
            string body = await response.Content.ReadAsStringAsync();
            Match match = CsrfField().Match(body);
            if (match.Success)
                Csrf = WebUtility.HtmlDecode(match.Groups[1].Value);
            return (response.StatusCode, body, response);
        }

        public async Task<HttpStatusCode> LoginAsync(string name, string password = "correct horse battery")
        {
            await GetAsync("/login");
            (HttpStatusCode status, _, _) = await PostAsync("/login", [new("name", name), new("password", password)]);
            if (status == HttpStatusCode.Redirect)
                await GetAsync("/account");
            return status;
        }
    }

    public Browser NewBrowser() => new(this);

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A file still held by a finishing request: the temporary folder is left to the system.
        }
    }
}
