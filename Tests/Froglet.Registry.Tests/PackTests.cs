using System.Net;
using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// Packs on frogpkg (Docs/DESIGN-PACKS.md §5): what the registry checks before it stores a pack (no code, members
/// published under their name and not yanked, resolvable together, within the pack's capabilities, one kind per
/// package), and what its API says of a pack, of a version's members, of dependents and of search hits.
/// </summary>
public sealed class PackTests
{
    internal static async Task<(RegistryFixture Registry, string Token, User Alice)> StartAsync()
    {
        RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 1000);
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice);
        await registry.Registry.CreateOrganisationAsync("frogengine", null, alice, byAdmin: true, "admin");
        return (registry, token, alice);
    }

    [Fact]
    public async Task APackIsPublishedAndTheApiSaysWhatItBrings()
    {
        (RegistryFixture registry, string token, User _) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.geo", manifestExtra: "capabilities net"));
        await Created(registry, token, registry.Archive("frogengine.weather", manifestExtra: "dependency frogengine.geo ^1.0.0"));
        await Created(registry, token, registry.Archive("frogengine.shout"));

        await Created(registry, token, Pack(registry, "frogengine.kit", "1.0.0", "net",
            ("frogengine.weather", "^1.0.0"), ("frogengine.shout", "^1.0.0")));

        // A frog reads its members as dependencies, and its kind.
        FrogPackageIndex index = (await registry.Client().GetIndexAsync("frogengine.kit"))!;
        FrogPublishedVersion version = Assert.Single(index.Versions);
        Assert.True(version.IsPack);
        Assert.Equal(["frogengine.shout", "frogengine.weather"], version.Dependencies.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["net"], version.DeclaredCapabilities);

        using JsonDocument page = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/packages/frogengine.kit"));
        Assert.Equal(RegistryService.FrogletPack, page.RootElement.GetProperty("kind").GetString());
        JsonElement pack = page.RootElement.GetProperty("pack");
        Assert.Equal("1.0.0", pack.GetProperty("version").GetString());
        Assert.Equal(["net"], pack.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()));
        JsonElement[] members = [.. pack.GetProperty("members").EnumerateArray()];
        Assert.Equal(["frogengine.shout", "frogengine.weather"], members.Select(member => member.GetProperty("name").GetString()));
        Assert.Equal("^1.0.0", members[0].GetProperty("range").GetString());
        Assert.True(pack.GetProperty("error").ValueKind == JsonValueKind.Null, pack.GetProperty("error").ToString());
        JsonElement weather = members[1].GetProperty("resolved");
        Assert.Equal("frogengine.weather", weather.GetProperty("name").GetString());
        Assert.Equal("1.0.0", weather.GetProperty("version").GetString());
        Assert.Equal("frogengine", weather.GetProperty("owner").GetString());
        Assert.Equal("alice", weather.GetProperty("publisher").GetString());
        Assert.Equal(JsonValueKind.Null, weather.GetProperty("kind").ValueKind);
        Assert.Equal(JsonValueKind.Null, weather.GetProperty("signer").ValueKind);
        Assert.False(weather.GetProperty("yanked").GetBoolean());
        Assert.True(weather.GetProperty("young").GetBoolean()); // published seconds ago: frog add would ask first
        Assert.Equal("frogengine.shout", members[0].GetProperty("resolved").GetProperty("name").GetString());
        JsonElement brought = Assert.Single(pack.GetProperty("brings").EnumerateArray());
        Assert.Equal("frogengine.geo", brought.GetProperty("name").GetString());
        Assert.Equal(["net"], brought.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()));
        JsonElement listed = Assert.Single(page.RootElement.GetProperty("versions").EnumerateArray());
        Assert.Equal(["frogengine.shout", "frogengine.weather"],
            listed.GetProperty("members").EnumerateArray().Select(member => member.GetProperty("name").GetString()));

        // A library's page has no pack, and its versions no members.
        using JsonDocument library = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/packages/frogengine.shout"));
        Assert.Equal(JsonValueKind.Null, library.RootElement.GetProperty("pack").ValueKind);
        Assert.Equal(JsonValueKind.Null, library.RootElement.GetProperty("versions")[0].GetProperty("members").ValueKind);

        // A member's dependents say which are packs.
        using JsonDocument dependents = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/packages/frogengine.shout/dependents"));
        JsonElement dependent = Assert.Single(dependents.RootElement.EnumerateArray());
        Assert.Equal("frogengine.kit", dependent.GetProperty("package").GetString());
        Assert.Equal(RegistryService.FrogletPack, dependent.GetProperty("kind").GetString());

        // So does search.
        IReadOnlyList<FrogSearchHit> hits = await registry.Client().SearchAsync("kit");
        Assert.Equal(FrogPublishedVersion.PackKind, Assert.Single(hits, hit => hit.Name == "frogengine.kit").Kind);
        Assert.Null(Assert.Single(await registry.Client().SearchAsync("shout"), hit => hit.Name == "frogengine.shout").Kind);
    }

    [Fact]
    public async Task APacksPackagesAreCheckedBeforeItIsStored()
    {
        (RegistryFixture registry, string token, User alice) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.net", manifestExtra: "capabilities net"));
        await Created(registry, token, registry.Archive("frogengine.old"));
        await registry.Registry.YankAsync(new Caller(alice, null), "frogengine.old", "1.0.0", true, null);
        await Created(registry, token, registry.Archive("paged_map"));
        await Created(registry, token, registry.Archive("frogengine.paged_map"));
        await registry.Registry.SetAliasAsync("paged_map", "frogengine.paged_map", "admin");

        await Refused(registry, token, "does not have", ("frogengine.ghost", "^1.0.0"));
        await Refused(registry, token, "not yanked fits", ("frogengine.old", "^1.0.0"));
        await Refused(registry, token, "not yanked fits", ("frogengine.net", "^2.0.0"));
        await Refused(registry, token, "capabilities line does not declare", ("frogengine.net", "^1.0.0"));
        // An old name is refused when the archive is read (Docs/PACKAGES.md), the pack's own check says the same.
        HttpResponseMessage alias = await registry.PublishAsync(token, Pack(registry, "frogengine.kit", "1.0.0", null, ("paged_map", "^1.0.0")));
        Assert.Equal(HttpStatusCode.BadRequest, alias.StatusCode);

        // Nothing was stored.
        Assert.Null(await registry.Client().GetIndexAsync("frogengine.kit"));
    }

    [Fact]
    public async Task APackWhosePackagesNoLongerResolveSaysWhy()
    {
        (RegistryFixture registry, string token, User alice) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.shout"));
        await Created(registry, token, Pack(registry, "frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0")));
        await registry.Registry.YankAsync(new Caller(alice, null), "frogengine.shout", "1.0.0", true, null);

        using JsonDocument page = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/packages/frogengine.kit"));
        JsonElement pack = page.RootElement.GetProperty("pack");
        Assert.Contains("the pack frogengine.kit", pack.GetProperty("error").GetString());
        Assert.Equal(JsonValueKind.Null, Assert.Single(pack.GetProperty("members").EnumerateArray()).GetProperty("resolved").ValueKind);
    }

    [Fact]
    public async Task APackageStaysTheKindItWasFirstPublishedAs()
    {
        (RegistryFixture registry, string token, User _) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.shout"));
        await Created(registry, token, registry.Archive("frogengine.kit"));

        HttpResponseMessage response = await registry.PublishAsync(token, Pack(registry, "frogengine.kit", "1.1.0", null, ("frogengine.shout", "^1.0.0")));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("froglet-library", await Error(response));
    }

    [Fact]
    public async Task APackWithCodeIsRefused()
    {
        (RegistryFixture registry, string token, User _) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.shout"));
        byte[] archive = RegistryFixture.RawZip(
            (FletProjectManifest.DefaultFileName, System.Text.Encoding.UTF8.GetBytes(
                "pack frogengine.kit {\n    version = \"1.0.0\"\n    license = \"MIT\"\n    packages { frogengine.shout = \"^1.0.0\" }\n}\n")),
            ("kit.flet", "export fun f(): Int { return 1; }\n"u8.ToArray()));

        HttpResponseMessage response = await registry.PublishAsync(token, archive);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("a pack has no code", await Error(response));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    internal static byte[] Pack(RegistryFixture registry, string name, string version, string? capabilities,
        params (string Name, string Range)[] members)
    {
        string folder = Path.Combine(registry.Root, "pack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName),
            $"pack {name} {{\n    version = \"{version}\"\n    license = \"MIT\"\n    description = \"A test pack\"\n" +
            (capabilities is null ? "" : $"    capabilities {capabilities}\n") +
            "    packages {\n" + string.Concat(members.Select(member => $"        {member.Name} = \"{member.Range}\"\n")) + "    }\n}\n");
        return FrogArchive.Pack(folder);
    }

    internal static async Task Created(RegistryFixture registry, string token, byte[] archive)
    {
        HttpResponseMessage response = await registry.PublishAsync(token, archive);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    private static async Task Refused(RegistryFixture registry, string token, string expected, params (string Name, string Range)[] members)
    {
        HttpResponseMessage response = await registry.PublishAsync(token, Pack(registry, "frogengine.kit", "1.0.0", null, members));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expected, await Error(response));
    }

    private static async Task<string> Error(HttpResponseMessage response)
    {
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("error").GetString() ?? "";
    }
}
