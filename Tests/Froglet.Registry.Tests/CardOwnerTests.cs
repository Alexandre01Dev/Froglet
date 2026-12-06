using Froglet.Registry.Web;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>The cards' owners: who a package belongs to, and the round avatar drawn for them.</summary>
public sealed class CardOwnerTests
{
    [Theory]
    [InlineData("frogengine.paged_map", "alice", "frogengine")]   // owner.name: the owner is in the name
    [InlineData("paged_map", "alice", "alice")]                   // a flat name: its first owner account
    [InlineData("paged_map", null, "")]                           // nobody
    [InlineData(".odd", "alice", "alice")]                        // no owner before the dot
    public void TheOwnerIsTheNamesPrefixElseTheFirstOwnerAccount(string package, string? firstOwner, string owner) =>
        Assert.Equal(owner, PackageOwner.Of(package, firstOwner));

    [Fact]
    public void TheAvatarIsTheInitialOnAToneTheNameAlwaysGives()
    {
        Assert.Equal("A", PackageOwner.Initial("alice"));
        Assert.Equal("", PackageOwner.Initial(""));
        Assert.Equal(PackageOwner.Tone("frogengine"), PackageOwner.Tone("frogengine"));
        // Every tone is reached, and by owners alike in name.
        HashSet<string> seen = Enumerable.Range(0, 40).Select(i => PackageOwner.Tone("user" + i)).ToHashSet();
        Assert.Equal(PackageOwner.Tones.Order(), seen.Order());
    }

    /// <summary>The home page, a search and a publisher's page: each card names its owner beside their avatar.</summary>
    [Fact]
    public async Task EveryCardShowsItsOwnersAvatarAndName()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string alice = await registry.TokenAsync(await registry.UserAsync("alice"));
        string bob = await registry.TokenAsync(await registry.UserAsync("bob"));
        await registry.PublishAsync(alice, registry.Archive("greet", docs: false));
        await registry.PublishAsync(bob, registry.Archive("party", docs: false));

        foreach (string path in new[] { "/", "/search?q=e", "/users/alice" })
        {
            string page = Markup.Bare(await registry.Http.GetStringAsync(path));
            Assert.Contains($"<div><span aria-hidden=\"true\">A</span><span>alice</span></div>", page);
            if (path != "/users/alice")
                Assert.Contains($"<div><span aria-hidden=\"true\">B</span><span>bob</span></div>", page);
        }
        // The avatar takes the classes of the tone PackageOwner chose, and each tone has classes of its own.
        Dictionary<string, string> tones = AvatarClasses();
        Assert.Equal(PackageOwner.Tones.Count, tones.Values.Distinct().Count());
        string home = await registry.Http.GetStringAsync("/");
        Assert.Contains($"<span aria-hidden=\"true\" class=\"{tones[PackageOwner.Tone("alice")]}\">A</span>", home);
    }

    /// <summary>The classes of the avatar of each tone, found by drawing a home page with one card of each.</summary>
    private static Dictionary<string, string> AvatarClasses()
    {
        List<SiteModels.Card> cards = PackageOwner.Tones.Select((tone, i) =>
            new SiteModels.Card("p" + i, "/packages/p" + i, "1.0.0", "", "0", "", "o" + i, "Z" + i, tone)).ToList();
        string page = SiteUi.Default.Body("HomePage", new SiteModels.HomeModel(new SiteModels.Chrome("", null), cards, [], "0", "0", "0", [], "0", "0.1.0"));
        Dictionary<string, string> classes = new(StringComparer.Ordinal);
        foreach (System.Text.RegularExpressions.Match span in System.Text.RegularExpressions.Regex.Matches(page,
                     "<span aria-hidden=\"true\" class=\"([^\"]+)\">Z([0-9])</span>"))
            classes[PackageOwner.Tones[int.Parse(span.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)]] = span.Groups[1].Value;
        Assert.Equal(PackageOwner.Tones.Count, classes.Count);
        return classes;
    }
}
