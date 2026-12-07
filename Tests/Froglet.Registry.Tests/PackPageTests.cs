using Froglet.Registry.Store;
using Xunit;
using static Froglet.Registry.Tests.PackTests;

namespace Froglet.Registry.Tests;

/// <summary>
/// A pack on the site (Docs/FROGPKG.md, "Packs"): its page says it is a pack and lists, for the version shown, the
/// packages it brings with the version each takes today and what to check before trusting it; a member's Dependents
/// tab lists the packs that bring it apart from the packages that use it; cards mark packs.
/// </summary>
public sealed class PackPageTests
{
    [Fact]
    public async Task APacksPageListsWhatItBringsForTheVersionShown()
    {
        (RegistryFixture registry, string token, User _) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.geo", manifestExtra: "capabilities net"));
        await Created(registry, token, registry.Archive("frogengine.weather", manifestExtra: "dependency frogengine.geo ^1.0.0"));
        await Created(registry, token, registry.Archive("frogengine.shout"));
        await Created(registry, token, Pack(registry, "frogengine.kit", "1.0.0", "net", ("frogengine.weather", "^1.0.0")));
        await Created(registry, token, Pack(registry, "frogengine.kit", "1.1.0", "net",
            ("frogengine.weather", "^1.0.0"), ("frogengine.shout", "^1.0.0")));

        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/frogengine.kit?tab=dependencies"));
        Assert.Contains("Brings other packages and has no code of its own", page);
        Assert.Contains("Packages", page);
        Assert.DoesNotContain(">Dependencies<", page);
        Assert.Contains("<code>frog add frogengine.kit</code>", page);
        // Each package with the range the pack asks and the version taken; then what they bring in turn.
        Assert.Contains("<a href=\"/packages/frogengine.shout/1.0.0\">frogengine.shout</a> <code>^1.0.0</code>", page);
        Assert.Contains("<a href=\"/packages/frogengine.weather/1.0.0\">frogengine.weather</a> <code>^1.0.0</code>", page);
        Assert.Contains("1.0.0 · by alice", page);
        Assert.Contains("unsigned", page);
        Assert.Contains("new: 24 h cooldown", page);
        int also = page.IndexOf("Also installed", StringComparison.Ordinal);
        Assert.True(also > page.IndexOf("frogengine.weather</a>", StringComparison.Ordinal), page);
        Assert.Contains("<a href=\"/packages/frogengine.geo/1.0.0\">frogengine.geo</a>", page[also..]);
        Assert.Contains("title=\"network access: servers", page[also..]);
        Assert.DoesNotContain("no longer resolve together", page);

        // The version shown is the one chosen: 1.0.0 brings weather alone.
        string older = Markup.Bare(await registry.Http.GetStringAsync("/packages/frogengine.kit/1.0.0?tab=dependencies"));
        Assert.Contains("frogengine.weather</a>", older);
        Assert.DoesNotContain("frogengine.shout</a>", older);

        // A library keeps its Dependencies tab, and no pack pill.
        string library = Markup.Bare(await registry.Http.GetStringAsync("/packages/frogengine.weather?tab=dependencies"));
        Assert.Contains("Dependencies", library);
        Assert.DoesNotContain("A pack has no code", library);
        Assert.DoesNotContain("has no code of its own", library);
    }

    [Fact]
    public async Task APackWhosePackagesNoLongerResolveSaysSoOnItsPage()
    {
        (RegistryFixture registry, string token, User alice) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.shout"));
        await Created(registry, token, Pack(registry, "frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0")));
        await registry.Registry.YankAsync(new Caller(alice, null), "frogengine.shout", "1.0.0", true, null);

        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/frogengine.kit?tab=dependencies"));
        Assert.Contains("These packages no longer resolve together: ", page);
        Assert.Contains("the pack frogengine.kit", page);
        Assert.Contains("<a href=\"/packages/frogengine.shout\">frogengine.shout</a> <code>^1.0.0</code>", page);
        Assert.Contains("nothing fits", page);
        Assert.DoesNotContain("Also installed", page);
    }

    [Fact]
    public async Task AMembersDependentsListThePacksApart()
    {
        (RegistryFixture registry, string token, User _) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.shout"));
        await Created(registry, token, registry.Archive("frogengine.loud", manifestExtra: "dependency frogengine.shout ^1.0.0"));
        await Created(registry, token, Pack(registry, "frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0")));

        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/frogengine.shout?tab=dependents"));
        int packs = page.IndexOf("<h2>In packs</h2>", StringComparison.Ordinal);
        int users = page.IndexOf("<h2>Used by</h2>", StringComparison.Ordinal);
        Assert.True(packs >= 0 && users > packs, page);
        Assert.Contains("frogengine.kit</a>", page[packs..users]);
        Assert.Contains("frogengine.loud</a>", page[users..]);
        Assert.DoesNotContain("frogengine.kit</a>", page[users..]);

        // Without a pack, the list is as before, under no heading.
        string loud = Markup.Bare(await registry.Http.GetStringAsync("/packages/frogengine.loud?tab=dependents"));
        Assert.DoesNotContain("In packs", loud);
        await Created(registry, token, registry.Archive("frogengine.louder", manifestExtra: "dependency frogengine.loud ^1.0.0"));
        loud = Markup.Bare(await registry.Http.GetStringAsync("/packages/frogengine.loud?tab=dependents"));
        Assert.Contains("frogengine.louder</a>", loud);
        Assert.DoesNotContain("<h2>", loud[loud.IndexOf("Dependents", StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task CardsMarkPacks()
    {
        (RegistryFixture registry, string token, User _) = await StartAsync();
        await using RegistryFixture running = registry;
        await Created(registry, token, registry.Archive("frogengine.shout"));
        await Created(registry, token, Pack(registry, "frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0")));

        string search = Markup.Bare(await registry.Http.GetStringAsync("/search?q=frogengine"));
        Assert.Contains("title=\"A pack: it brings other packages\">pack</span>", search);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(search, "A pack: it brings other packages"));
    }
}
