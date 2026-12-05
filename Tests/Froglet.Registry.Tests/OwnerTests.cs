using System.Net;
using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Registry.Store;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// owner.name on frogpkg: who publishes under an owner (the account, the members of an organisation), the owners nobody
/// takes (the language's, the registry's reserved ones, look-alikes), old names moved to an owner (aliases), verified
/// domains, and the owners API.
/// </summary>
public sealed class OwnerTests
{
    private static Task<RegistryFixture> OwnersOnly() =>
        RegistryFixture.StartAsync(options =>
        {
            options.LegacyNames = false;
            options.PublishPerMinute = 1000;
        });

    // ───────────────────────────── publishing under an owner ─────────────────────────────

    [Fact]
    public async Task AnAccountPublishesUnderItsOwnNameOnly()
    {
        await using RegistryFixture registry = await OwnersOnly();
        User alice = await registry.UserAsync("alice");
        User bob = await registry.UserAsync("bob");
        string aliceToken = await registry.TokenAsync(alice);
        string bobToken = await registry.TokenAsync(bob);

        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(aliceToken, registry.Archive("alice.json"))).StatusCode);
        // The same short name under another owner is another package, not a look-alike.
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("bob.json"))).StatusCode);

        HttpResponseMessage newVersion = await registry.PublishAsync(bobToken, registry.Archive("alice.json", "1.0.1"));
        Assert.Equal(HttpStatusCode.Forbidden, newVersion.StatusCode);
        Assert.Contains("only 'alice' and its members", await Error(newVersion));

        HttpResponseMessage newName = await registry.PublishAsync(bobToken, registry.Archive("alice.other"));
        Assert.Equal(HttpStatusCode.Forbidden, newName.StatusCode);
        Assert.Contains("neither 'alice' nor a member", await Error(newName));

        HttpResponseMessage nobody = await registry.PublishAsync(bobToken, registry.Archive("carol.json"));
        Assert.Equal(HttpStatusCode.Forbidden, nobody.StatusCode);
        Assert.Contains("No account or organisation is named 'carol'", await Error(nobody));

        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(aliceToken, registry.Archive("alice.json", "1.0.1"))).StatusCode);
        FrogPackageIndex? index = await registry.Client().GetIndexAsync("alice.json");
        Assert.Equal(["alice"], index!.Owners);
        Assert.Equal(["1.0.0", "1.0.1"], index.Versions.Select(version => version.Version));
    }

    [Fact]
    public async Task ANewNameWithoutAnOwnerIsRefusedButAnOldPackageKeepsPublishing()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 1000);
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("paged_map"))).StatusCode);

        registry.App.Services.GetRequiredService<RegistryOptions>().LegacyNames = false;

        HttpResponseMessage fresh = await registry.PublishAsync(token, registry.Archive("paged_list"));
        Assert.Equal(HttpStatusCode.Forbidden, fresh.StatusCode);
        Assert.Contains("has no owner", await Error(fresh));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("paged_map", "1.0.1"))).StatusCode);
    }

    [Theory]
    [InlineData("a.b.c")]
    [InlineData("std.json")]
    [InlineData("froglet.json")]
    [InlineData("Alice.json")]
    public async Task InvalidNamesAreRefusedBeforeAnythingIsStored(string name)
    {
        await using RegistryFixture registry = await OwnersOnly();
        User admin = await registry.UserAsync("root", admin: true);
        string token = await registry.TokenAsync(admin);
        HttpResponseMessage response = await registry.PublishAsync(token, registry.Archive(name, docs: false));
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden, response.StatusCode.ToString());
        Assert.Null(await registry.Store.PackageAsync(name));
        Assert.Null(await registry.Registry.NameRefusalAsync("root.json", admin));
        Assert.NotNull(await registry.Registry.NameRefusalAsync(name, admin));
    }

    // ───────────────────────────── organisations ─────────────────────────────

    [Fact]
    public async Task TheMembersOfAnOrganisationPublishUnderIt()
    {
        await using RegistryFixture registry = await OwnersOnly();
        User alice = await registry.UserAsync("alice");
        User bob = await registry.UserAsync("bob");
        string aliceToken = await registry.TokenAsync(alice);
        string bobToken = await registry.TokenAsync(bob);

        RegistryException reserved = await Assert.ThrowsAsync<RegistryException>(() =>
            registry.Registry.CreateOrganisationAsync("frogengine", null, alice, byAdmin: false, "alice"));
        Assert.Equal(409, reserved.Status);
        Organisation organisation = await registry.Registry.CreateOrganisationAsync("frogengine", "FrogEngine", alice, byAdmin: true, "admin");
        Assert.Equal("admin", await registry.Store.RoleAsync("frogengine", alice.Id));

        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(aliceToken, registry.Archive("frogengine.paged_map"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(bobToken, registry.Archive("frogengine.paged_map", "1.0.1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(bobToken, registry.Archive("frogengine.paged_list"))).StatusCode);

        await registry.Store.SetMemberAsync(organisation.Id, bob.Id, Repository.RoleMember, "alice");
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("frogengine.paged_map", "1.0.1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(bobToken, registry.Archive("frogengine.paged_list"))).StatusCode);
        Assert.Equal(["frogengine"], await registry.Store.OrganisationsOfAsync(bob.Id));

        Assert.True(await registry.Store.RemoveMemberAsync(organisation.Id, bob.Id, "alice"));
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(bobToken, registry.Archive("frogengine.paged_map", "1.0.2"))).StatusCode);
        // An organisation always keeps an admin.
        Assert.False(await registry.Store.RemoveMemberAsync(organisation.Id, alice.Id, "alice"));
        Assert.False(await registry.Store.SetMemberAsync(organisation.Id, alice.Id, Repository.RoleMember, "alice"));
        Assert.Equal("admin", await registry.Store.RoleAsync("frogengine", alice.Id));
        Assert.True(await registry.Store.SetMemberAsync(organisation.Id, bob.Id, Repository.RoleAdmin, "alice"));
        Assert.True(await registry.Store.SetMemberAsync(organisation.Id, alice.Id, Repository.RoleMember, "alice"));
        Assert.Equal("member", await registry.Store.RoleAsync("frogengine", alice.Id));

        // Accounts and organisations share one namespace.
        await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.CreateOrganisationAsync("alice", null, bob, byAdmin: true, "admin"));
        Assert.NotNull(await registry.Registry.OwnerRefusalAsync("frogengine", byAdmin: true));
    }

    // ───────────────────────────── owners nobody takes ─────────────────────────────

    [Theory]
    [InlineData("std", true)]
    [InlineData("froglet", true)]
    [InlineData("frogengine", false)]
    [InlineData("lilyframe", false)]
    [InlineData("admin", false)]
    public async Task ReservedOwnersAreRefused(string owner, bool evenToAdministrators)
    {
        await using RegistryFixture registry = await OwnersOnly();
        Assert.NotNull(await registry.Registry.OwnerRefusalAsync(owner, byAdmin: false));
        Assert.Equal(evenToAdministrators, await registry.Registry.OwnerRefusalAsync(owner, byAdmin: true) is not null);
    }

    [Fact]
    public async Task NoPackageCanStandInForTheLanguage()
    {
        await using RegistryFixture registry = await OwnersOnly();
        User admin = await registry.UserAsync("root", admin: true);
        await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.CreateOrganisationAsync("std", null, admin, byAdmin: true, "admin"));
        await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.CreateOrganisationAsync("froglet", null, admin, byAdmin: true, "admin"));
        Assert.Contains("reserved for the language", await registry.Registry.NameRefusalAsync("std.io", admin));
        Assert.Contains("reserved for the language", await registry.Registry.NameRefusalAsync("std", admin));
    }

    [Theory]
    [InlineData("a1ice")] // 1 for l
    [InlineData("al_ice")] // an inserted _
    [InlineData("alcie")] // two letters swapped
    [InlineData("alices")] // one letter more
    [InlineData("frog_engine")] // a reserved owner
    [InlineData("frogengin")] // a reserved owner, one letter less
    [InlineData("st_d")] // the language's
    [InlineData("acme_1abs")] // an organisation
    public async Task LookAlikeOwnersAreRefused(string name)
    {
        await using RegistryFixture registry = await OwnersOnly();
        User alice = await registry.UserAsync("alice");
        await registry.Registry.CreateOrganisationAsync("acme_labs", null, alice, byAdmin: false, "alice");

        string? refusal = await registry.Registry.OwnerRefusalAsync(name, byAdmin: false);
        Assert.NotNull(refusal);
        Assert.Contains("too close", refusal);
        await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.CreateOrganisationAsync(name, null, alice, byAdmin: false, "alice"));
        Assert.Null(await registry.Registry.OwnerRefusalAsync("carol", byAdmin: false));
    }

    [Fact]
    public async Task AnOldPackageNameCannotBecomeAnOwner()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        User alice = await registry.UserAsync("alice");
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(await registry.TokenAsync(alice), registry.Archive("paged_map"))).StatusCode);

        Assert.Contains("from before owners", await registry.Registry.OwnerRefusalAsync("paged_map", byAdmin: true));
    }

    // ───────────────────────────── aliases ─────────────────────────────

    [Fact]
    public async Task AnOldNameMovesToItsOwnerAndKeepsItsVersions()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 1000);
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice);
        await registry.Registry.CreateOrganisationAsync("frogengine", null, alice, byAdmin: true, "admin");
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("paged_map", "0.1.0"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("frogengine.paged_map", "0.2.0"))).StatusCode);
        using FrogHttpRegistry client = registry.Client();
        Assert.Null((await client.GetIndexAsync("paged_map"))!.MovedTo);

        await registry.Registry.SetAliasAsync("paged_map", "frogengine.paged_map", "admin");

        FrogPackageIndex moved = (await client.GetIndexAsync("paged_map"))!;
        Assert.Equal("frogengine.paged_map", moved.MovedTo);
        Assert.Equal(["0.1.0"], moved.Versions.Select(version => version.Version)); // frogs from before owners still install it

        // A frog resolves the new package for the old name.
        FrogResolution resolution = await FrogResolver.ResolveAsync(
            [new FletProjectDependency("paged_map", FletVersionRange.Parse("^0.2"), 1)], client);
        Assert.Equal("frogengine.paged_map", Assert.Single(resolution.Packages).Name);
        Assert.Equal("frogengine.paged_map", resolution.Aliases["paged_map"]);

        // Nobody publishes under the old name any more, nor depends on it.
        HttpResponseMessage old = await registry.PublishAsync(token, registry.Archive("paged_map", "0.1.1"));
        Assert.Equal(HttpStatusCode.Forbidden, old.StatusCode);
        Assert.Contains("moved to 'frogengine.paged_map'", await Error(old));
        HttpResponseMessage dependent = await registry.PublishAsync(token,
            registry.Archive("frogengine.paged_list", manifestExtra: "dependency paged_map ^0.1"));
        Assert.Equal(HttpStatusCode.BadRequest, dependent.StatusCode);
        Assert.Contains("depend on 'frogengine.paged_map'", await Error(dependent));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token,
            registry.Archive("frogengine.paged_list", manifestExtra: "dependency frogengine.paged_map ^0.2"))).StatusCode);

        // The API says where a name went and which names came.
        using JsonDocument oldJson = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/packages/paged_map"));
        Assert.Equal("frogengine.paged_map", oldJson.RootElement.GetProperty("movedTo").GetString());
        using JsonDocument newJson = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/packages/frogengine.paged_map"));
        Assert.Equal("frogengine", newJson.RootElement.GetProperty("owner").GetString());
        Assert.Equal(["paged_map"], newJson.RootElement.GetProperty("aliases").EnumerateArray().Select(alias => alias.GetString()));
    }

    [Fact]
    public async Task AnAliasIsOneStepToAPackageThatExists()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 1000);
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice);
        await registry.PublishAsync(token, registry.Archive("alice.new"));
        await registry.PublishAsync(token, registry.Archive("alice.mid"));
        await registry.PublishAsync(token, registry.Archive("alice.last"));

        Assert.Equal(400, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.SetAliasAsync("old", "other_legacy", "admin"))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.SetAliasAsync("alice.new", "alice.new", "admin"))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.SetAliasAsync("old", "alice.ghost", "admin"))).Status);

        await registry.Registry.SetAliasAsync("alice.mid", "alice.new", "admin");
        // Never to a name that moved, never from a name others point at.
        Assert.Equal(409, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.SetAliasAsync("old", "alice.mid", "admin"))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.SetAliasAsync("alice.new", "alice.mid", "admin"))).Status);
        Assert.Equal("alice.new", (await registry.Store.AliasAsync("alice.mid"))!.Target);
        // A name others point at does not move, even to a package that has not moved: "old" would end two steps away.
        await registry.Registry.SetAliasAsync("old", "alice.new", "admin");
        Assert.Equal(409, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.SetAliasAsync("alice.new", "alice.last", "admin"))).Status);
        Assert.Null(await registry.Store.AliasAsync("alice.new"));
    }

    // ───────────────────────────── verified domains and the owners API ─────────────────────────────

    [Fact]
    public async Task ADomainIsABadgeOnTheOwnerOnceItsRecordIsChecked()
    {
        await using RegistryFixture registry = await OwnersOnly();
        User alice = await registry.UserAsync("alice");
        await registry.PublishAsync(await registry.TokenAsync(alice), registry.Archive("alice.json"));

        OwnerDomain claim = await registry.Registry.ClaimDomainAsync("alice", " Example.COM. ", "alice");
        Assert.Equal("example.com", claim.Domain);
        Assert.Equal("_frogpkg.example.com", claim.RecordName);
        Assert.Matches("^frogpkg-owner=alice [A-Za-z0-9_-]{32}$", claim.RecordValue);
        Assert.False(claim.IsVerified);
        Assert.Null((await registry.Registry.OwnerAsync("alice"))!.Domain);

        Assert.True(RegistryService.DomainRecordMatches(claim, ["v=spf1 -all", "\"" + claim.RecordValue + "\""]));
        Assert.False(RegistryService.DomainRecordMatches(claim, [$"frogpkg-owner=bob {claim.Challenge}"]));
        Assert.False(RegistryService.DomainRecordMatches(claim, ["frogpkg-owner=alice " + new string('x', 32)]));
        Assert.False(RegistryService.DomainRecordMatches(claim, []));

        Assert.True(await registry.Store.SetDomainVerifiedAsync("alice", "admin:test"));
        using JsonDocument owner = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/owners/alice"));
        Assert.Equal("user", owner.RootElement.GetProperty("kind").GetString());
        Assert.Equal("example.com", owner.RootElement.GetProperty("domain").GetProperty("name").GetString());
        Assert.Equal("admin:test", owner.RootElement.GetProperty("domain").GetProperty("by").GetString());
        Assert.Equal(["alice.json"], owner.RootElement.GetProperty("packages").EnumerateArray().Select(package => package.GetProperty("name").GetString()));

        // A new claim starts over: the badge goes until the new record is checked.
        await registry.Registry.ClaimDomainAsync("alice", "example.org", "alice");
        Assert.Null((await registry.Registry.OwnerAsync("alice"))!.Domain);

        Assert.Equal(404, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.ClaimDomainAsync("nobody", "example.com", "x"))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<RegistryException>(() => registry.Registry.ClaimDomainAsync("alice", "localhost", "x"))).Status);
    }

    [Theory]
    [InlineData("example.com", true)]
    [InlineData("a-b.example.co.uk", true)]
    [InlineData("xn--frosch-n2a.de", true)]
    [InlineData("localhost", false)]
    [InlineData("-a.com", false)]
    [InlineData("a-.com", false)]
    [InlineData("a..com", false)]
    [InlineData("exa_mple.com", false)]
    [InlineData("Example.com", false)]
    [InlineData("example.com/x", false)]
    public void DomainNamesAreLowercaseDnsNames(string domain, bool valid) =>
        Assert.Equal(valid, RegistryService.IsDomainName(domain));

    [Fact]
    public async Task TheOwnersApiShowsAnOrganisationAndItsMembers()
    {
        await using RegistryFixture registry = await OwnersOnly();
        User alice = await registry.UserAsync("alice");
        User bob = await registry.UserAsync("bob");
        Organisation organisation = await registry.Registry.CreateOrganisationAsync("acme", "Acme", alice, byAdmin: false, "alice");
        await registry.Store.SetMemberAsync(organisation.Id, bob.Id, Repository.RoleMember, "alice");
        await registry.PublishAsync(await registry.TokenAsync(bob), registry.Archive("acme.tools"));

        using JsonDocument owner = JsonDocument.Parse(await registry.Http.GetStringAsync("api/v2/owners/acme"));
        Assert.Equal("organisation", owner.RootElement.GetProperty("kind").GetString());
        Assert.Equal("Acme", owner.RootElement.GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, owner.RootElement.GetProperty("domain").ValueKind);
        Assert.Equal(["alice:admin", "bob:member"], owner.RootElement.GetProperty("members").EnumerateArray()
            .Select(member => member.GetProperty("name").GetString() + ":" + member.GetProperty("role").GetString()).Order());
        Assert.Equal(["acme.tools"], owner.RootElement.GetProperty("packages").EnumerateArray().Select(package => package.GetProperty("name").GetString()));

        Assert.Equal(HttpStatusCode.NotFound, (await registry.Http.GetAsync("api/v2/owners/nobody")).StatusCode);
    }

    /// <summary>The message of an API error ({"error": "…"}).</summary>
    private static async Task<string> Error(HttpResponseMessage response)
    {
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("error").GetString() ?? "";
    }
}
