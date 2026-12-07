using System.Net;
using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem.Bundled;
using Froglet.Registry.Web;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// The packages that ship with Froglet, as the registry shows them (Docs/DESIGN-BUNDLED-PACKAGES.md §7): v1, what frog
/// installs from, never lists or serves one; v2 and the pages show them, marked bundled, with nothing that belongs to
/// an archive. (Publishing under std or froglet is refused: OwnerTests.)
/// </summary>
public sealed class BundledRegistryTests
{
    private static readonly string Froglet = FrogVersion.Text;

    private static async Task<(HttpStatusCode Status, JsonElement Json)> GetJsonAsync(RegistryFixture registry, string path)
    {
        HttpResponseMessage response = await registry.Http.GetAsync(path);
        string body = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("application/json", response.Content.Headers.ContentType?.MediaType ?? "");
        return (response.StatusCode, JsonDocument.Parse(body).RootElement.Clone());
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetPageAsync(RegistryFixture registry, string path)
    {
        HttpResponseMessage response = await registry.Http.GetAsync(path);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static List<string> Names(JsonElement hits) =>
        hits.EnumerateArray().Select(hit => hit.GetProperty("name").GetString()!).ToList();

    // ───────── v1: never installed ─────────

    [Theory]
    [InlineData("/v1/packages/std.http", true)]
    [InlineData("/v1/packages/std.http/0.1.0.zip", true)]
    [InlineData("/v1/packages/std.nothing", false)]
    [InlineData("/v1/packages/froglet.nothing/1.0.0.zip", false)]
    public async Task V1NeverServesAToolchainName(string path, bool shipped)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (HttpStatusCode status, JsonElement json) = await GetJsonAsync(registry, path);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal(shipped, json.GetProperty("bundled").GetBoolean());
        Assert.Equal(Froglet, json.GetProperty("froglet").GetString());
        Assert.Contains(shipped ? "nothing to install" : "no package of that name ships", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task V1SearchListsOnlyWhatFrogCanInstall()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (_, JsonElement hits) = await GetJsonAsync(registry, "/v1/search?q=http");
        Assert.DoesNotContain("std.http", Names(hits));
    }

    // ───────── v2: shown, marked bundled ─────────

    [Fact]
    public async Task V2SearchListsTheMatchingBundledPackagesFirst()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("httpkit", docs: false))).StatusCode);

        (_, JsonElement hits) = await GetJsonAsync(registry, "/api/v2/search?q=http");

        Assert.Equal(["std.http", "httpkit"], Names(hits));
        Assert.True(hits[0].GetProperty("bundled").GetBoolean());
        Assert.Equal(Froglet, hits[0].GetProperty("version").GetString());
        Assert.Equal(["net"], hits[0].GetProperty("capabilities").EnumerateArray().Select(c => c.GetString()));
        Assert.False(hits[1].TryGetProperty("bundled", out _));
        (_, JsonElement none) = await GetJsonAsync(registry, "/api/v2/search?q=");
        Assert.DoesNotContain(Names(none), name => BundledPackages.IsToolchainName(name));
    }

    [Fact]
    public async Task V2DescribesABundledPackageWithoutAnythingOfAnArchive()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (HttpStatusCode status, JsonElement package) = await GetJsonAsync(registry, "/api/v2/packages/std.http");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(package.GetProperty("bundled").GetBoolean());
        Assert.Equal("std", package.GetProperty("owner").GetString());
        Assert.Equal("library", package.GetProperty("kind").GetString());
        Assert.Equal(Froglet, package.GetProperty("froglet").GetString());
        Assert.Equal("include std.http", package.GetProperty("include").GetString());
        Assert.Equal(["http"], package.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(["std.http"], package.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        foreach (string archiveOnly in new[] { "versions", "integrity", "downloads", "owners", "size" })
            Assert.False(package.TryGetProperty(archiveOnly, out _), archiveOnly);
    }

    [Fact]
    public async Task V2ListsEveryBundledPackageOfTheRelease()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (_, JsonElement bundled) = await GetJsonAsync(registry, "/api/v2/bundled");

        Assert.Equal(Froglet, bundled.GetProperty("froglet").GetString());
        Assert.Equal(FletBundledCatalog.Shipped.Packages.Select(p => p.Name),
            bundled.GetProperty("packages").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        JsonElement core = bundled.GetProperty("packages").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "std.core");
        Assert.Equal(JsonValueKind.Null, core.GetProperty("include").ValueKind);
    }

    [Theory]
    [InlineData("std")]
    [InlineData("froglet")]
    public async Task TheLanguagesOwnersAreTheToolchain(string owner)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (HttpStatusCode status, JsonElement json) = await GetJsonAsync(registry, "/api/v2/owners/" + owner);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("toolchain", json.GetProperty("kind").GetString());
        List<string> names = json.GetProperty("packages").EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToList();
        Assert.Equal(FletBundledCatalog.Shipped.Packages.Where(p => p.Owner == owner).Select(p => p.Name), names);
        Assert.NotEmpty(names);
    }

    // ───────── the pages ─────────

    [Fact]
    public async Task ABundledPackagesPageSaysItShipsWithFrogletInsteadOfAnInstallCommand()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (HttpStatusCode status, string page) = await GetPageAsync(registry, "/packages/std.http");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains($"Ships with Froglet {Froglet}: nothing to install.", page);
        Assert.Contains("include std.http", page);
        Assert.Contains(">bundled<", page);
        Assert.Contains("Also imported as", page);
        // The page carries the package's README, which may name `frog add`; what a bundled page must not give is its install line.
        Assert.DoesNotContain("frog add std.http", page);
        Assert.DoesNotContain("SHA-256", page);
        Assert.DoesNotContain("Downloads", page);
    }

    [Fact]
    public async Task TheCodeTabShowsTheManifestThenTheContractsAndNothingElse()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (_, string first) = await GetPageAsync(registry, "/packages/std.http?tab=code");
        Assert.Contains("project.pad", first);
        Assert.Contains("interfaces/http.fleti", first);
        Assert.Contains("bundled", first);

        (_, string contract) = await GetPageAsync(registry, "/packages/std.http?tab=code&file=interfaces%2Fhttp.fleti");
        Assert.Contains("module std.http;", System.Text.RegularExpressions.Regex.Replace(contract, "<[^>]+>", ""));

        // A file the package does not have shows its first file, never a path read elsewhere.
        (_, string outside) = await GetPageAsync(registry, "/packages/std.http?tab=code&file=..%2Fstd.fory%2Fproject.pad");
        Assert.Equal(Pages.ShownFiles(BundledPackages.Shipped.Find("std.http")!)[0], "project.pad");
        Assert.DoesNotContain("std.fory", outside);
    }

    [Theory]
    [InlineData("/packages/std.http/9.9.9")]
    [InlineData("/packages/std.nothing")]
    [InlineData("/packages/froglet.nothing/1.0.0")]
    public async Task AnotherVersionOrAnUnshippedToolchainNameIsNotFound(string path)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await GetPageAsync(registry, path)).Status);
    }

    [Fact]
    public async Task TheReleasesVersionIsTheBundledPackagesOnlyVersion()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await GetPageAsync(registry, "/packages/std.http/" + Froglet)).Status);
    }

    [Fact]
    public async Task TheHomePageShowsAFewBundledPackagesAndLinksToAll()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (_, string home) = await GetPageAsync(registry, "/");
        Assert.Contains($"Ships with Froglet {Froglet}", home);
        Assert.Contains($"href=\"/bundled\"", home);
        Assert.Contains($"All {FletBundledCatalog.Shipped.Packages.Count}", home);
        int shown = FletBundledCatalog.Shipped.Packages.Count(p => home.Contains($"href=\"/packages/{p.Name}\"", StringComparison.Ordinal));
        Assert.Equal(Pages.HomeBundledCount, shown);

        (HttpStatusCode status, string all) = await GetPageAsync(registry, "/bundled");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.All(FletBundledCatalog.Shipped.Packages, p => Assert.Contains($"href=\"/packages/{p.Name}\"", all));
    }

    [Fact]
    public async Task AnOwnersPageListsOnlyItsOwnPackages()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (HttpStatusCode status, string std) = await GetPageAsync(registry, "/users/std");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Provided by the Froglet toolchain", std);
        Assert.Contains("href=\"/packages/std.http\"", std);
        Assert.DoesNotContain("href=\"/packages/froglet.", std);
    }

    [Fact]
    public async Task SearchAndSuggestionsPutTheBundledPackagesFirst()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("httpkit", docs: false))).StatusCode);

        (_, string page) = await GetPageAsync(registry, "/search?q=http");
        int bundled = page.IndexOf("href=\"/packages/std.http\"", StringComparison.Ordinal);
        int published = page.IndexOf("href=\"/packages/httpkit\"", StringComparison.Ordinal);
        Assert.True(bundled >= 0 && published > bundled, page);
        Assert.Contains("2 packages", page);

        string suggest = await registry.Http.GetStringAsync("/search/suggest?q=http");
        JsonElement hits = JsonDocument.Parse(suggest).RootElement.GetProperty("hits");
        Assert.Equal(["std.http", "httpkit"], Names(hits));
        Assert.Equal(Froglet, hits[0].GetProperty("version").GetString());
    }

    [Fact]
    public void ACardOfABundledPackageHasTheBadgeAndTheReleaseNotDownloads()
    {
        Assert.All(Pages.BundledCards(BundledPackages.Shipped.All), card =>
        {
            Assert.True(card.Bundled);
            Assert.Equal(Froglet, card.Latest);
            Assert.Equal("", card.Downloads);
            Assert.Equal(card.Name[..card.Name.IndexOf('.')], card.Owner);
        });
    }

    // ───────── the README of a package that ships none ─────────

    [Fact]
    public void TheGeneratedReadmeSaysHowAProgramGetsThePackage()
    {
        string http = Pages.GeneratedReadme(BundledPackages.Shipped.Find("std.http")!);
        Assert.Contains("```froglet\ninclude std.http\n```", http);
        Assert.Contains("Older programs import it as `http`", http);
        Assert.Contains("It asks for `net`", http);
        Assert.Contains("Its contracts and sources are under Code.", http);

        string core = Pages.GeneratedReadme(BundledPackages.Shipped.Find("std.core")!);
        Assert.Contains("Its module std is included in every file.", core);
        Assert.DoesNotContain("```froglet", core);

        FletBundledPackage feature = BundledPackages.Shipped.All.First(p => p.Kind != FletBundledPackageKind.Library);
        string text = Pages.GeneratedReadme(feature);
        Assert.Contains("It is part of the language in every project.", text);
        Assert.DoesNotContain("Older programs", text);
        Assert.DoesNotContain("under Code", text);
    }

    [Fact]
    public void ToolchainNamesAreTheLanguagesOwners()
    {
        Assert.True(BundledPackages.IsToolchainName("std.http"));
        Assert.True(BundledPackages.IsToolchainName("froglet.anything"));
        Assert.False(BundledPackages.IsToolchainName("stdx.http"));
        Assert.False(BundledPackages.IsToolchainName("http"));
        Assert.False(BundledPackages.IsToolchainName("alice.std"));
    }
}
