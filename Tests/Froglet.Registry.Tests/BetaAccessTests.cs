using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>Exercise the beta access decisions without creating credentials or publishing packages.</summary>
public sealed class BetaAccessTests
{
    [Fact]
    public async Task OrganisationMembershipGrantsThePrefixUntilRemoval()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options =>
        {
            options.OpenRegistration = false;
            options.Private = false;
        });
        Repository store = registry.Store;
        long admin = await store.CreateUserAsync("alice", null, false);
        long invited = await store.CreateUserAsync("bob", null, false);
        User editor = (await store.UserByIdAsync(invited))!;
        long org = (await store.CreateOrganisationAsync("team", null, admin, "alice"))!.Value;
        Assert.True(await registry.Registry.MayPublishUnderAsync(editor, "bob"));
        Assert.False(await registry.Registry.MayPublishUnderAsync(editor, "alice"));
        Assert.False(await registry.Registry.MayPublishUnderAsync(editor, "team"));
        Assert.True(await store.SetMemberAsync(org, invited, Repository.RoleMember, "alice"));
        Assert.True(await registry.Registry.MayPublishUnderAsync(editor, "team"));
        Assert.Equal(Repository.RoleMember, await store.RoleAsync("team", invited));
        Assert.False(await store.RemoveMemberAsync(org, admin, "alice"));
        Assert.True(await store.RemoveMemberAsync(org, invited, "alice"));
        Assert.False(await registry.Registry.MayPublishUnderAsync(editor, "team"));
    }

    [Theory]
    [InlineData(TokenScopes.Read, true, false, false, false)]
    [InlineData(TokenScopes.Publish, true, true, false, false)]
    [InlineData(TokenScopes.Keys, false, false, true, false)]
    [InlineData(TokenScopes.Yank, false, false, false, true)]
    public void ScopesAreIndependentOfTheOwnerFilter(TokenScopes scope, bool read, bool publish, bool keys, bool yank)
    {
        User editor = new(7, "bob", null, null, false, null, null, false, 0);
        ApiToken model = new(1, editor.Id, "fixture", scope, ["team.*"], 0, 100, null, null);
        Caller caller = new(editor, model);
        Assert.Equal(read, caller.MayRead("team.text"));
        Assert.False(caller.MayRead("other.text"));
        Assert.True(caller.MayTouch("team.text"));
        Assert.False(caller.MayTouch("other.text"));
        Assert.Equal(publish, caller.May(TokenScopes.Publish));
        Assert.Equal(keys, caller.May(TokenScopes.Keys));
        Assert.Equal(yank, caller.May(TokenScopes.Yank));
        Assert.True(model.IsActive(99));
        Assert.False(model.IsActive(100));
        Assert.False((model with { RevokedAt = 50 }).IsActive(51));
    }
}
