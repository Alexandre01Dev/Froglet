using Froglet.Packages;
using Froglet.Registry.Web;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// Each version its own page and its own source: the commit and tag it was published from (Frog-Source), kept in its
/// entry, given by the API, shown in the side card with a link to that commit on a known forge; and the version menu
/// keeping the tab (and the file) the reader is on.
/// </summary>
public sealed class VersionSourceTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task AVersionKeepsTheCommitAndTagItWasPublishedFromAndThePageLinksThem()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        HttpResponseMessage published = await registry.PublishAsync(token,
            registry.Archive("alice.sourced", manifestExtra: "repository https://github.com/alice/sourced.git"),
            source: $"commit={Commit}, tag=v1.0.0");
        Assert.True(published.IsSuccessStatusCode, await published.Content.ReadAsStringAsync());
        Assert.Contains($"\"source\":", await published.Content.ReadAsStringAsync());

        string api = await registry.Http.GetStringAsync("/api/v2/packages/alice.sourced");
        Assert.Contains($"\"source\":{{\"commit\":\"{Commit}\",\"tag\":\"v1.0.0\"}}", api.Replace(" ", "").Replace("\n", ""));

        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.sourced"));
        Assert.Contains($"<h3>Source</h3><div><a rel=\"nofollow noopener noreferrer\" href=\"https://github.com/alice/sourced/tree/{Commit}\">v1.0.0 · {Commit[..12]}</a></div>", page);

        // Without the header, no Source.
        Assert.True((await registry.PublishAsync(token, registry.Archive("alice.plainsrc", manifestExtra: "repository https://github.com/alice/p"))).IsSuccessStatusCode);
        Assert.DoesNotContain("<h3>Source</h3>", Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.plainsrc")));
    }

    [Theory]
    [InlineData("tag=<script>")]
    [InlineData("commit=abc")]
    [InlineData("branch=main")]
    public async Task AMalformedSourceIsRefused(string header)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        HttpResponseMessage response = await registry.PublishAsync(token, registry.Archive("alice.badsrc"), source: header);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(FrogSources.Header, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("https://github.com/alice/tidy", Commit, "v1", "https://github.com/alice/tidy/tree/" + Commit)]
    [InlineData("https://github.com/alice/tidy.git/", null, "v1.0.0", "https://github.com/alice/tidy/tree/v1.0.0")]
    [InlineData("https://gitlab.com/group/sub/tidy", Commit, null, "https://gitlab.com/group/sub/tidy/-/tree/" + Commit)]
    [InlineData("https://codeberg.org/alice/tidy", Commit, "v1", "https://codeberg.org/alice/tidy/src/commit/" + Commit)]
    [InlineData("https://codeberg.org/alice/tidy", null, "release/1.0", "https://codeberg.org/alice/tidy/src/tag/release/1.0")]
    [InlineData("https://git.example.org/alice/tidy", Commit, "v1", null)]   // a forge whose addresses are not known
    [InlineData("https://github.com/alice", Commit, null, null)]             // not a repository
    [InlineData("javascript:alert(1)", Commit, null, null)]
    [InlineData(null, Commit, null, null)]
    public void TheSourceLinksToItsCommitOnAKnownForge(string? repository, string? commit, string? tag, string? expected) =>
        Assert.Equal(expected, Pages.TreeUrl(repository, new FrogPublishedSource(commit, tag)));

    [Fact]
    public void TheSourceIsShownAsTagAndShortCommit()
    {
        Assert.Equal($"v1 · {Commit[..12]}", Pages.SourceOf(null, new FrogPublishedSource(Commit, "v1"))!.Text);
        Assert.Equal("", Pages.SourceOf(null, new FrogPublishedSource(Commit, "v1"))!.Href);
        Assert.Equal(Commit[..12], Pages.SourceOf(null, new FrogPublishedSource(Commit, null))!.Text);
        Assert.Null(Pages.SourceOf("https://github.com/a/b", null));
    }

    [Fact]
    public async Task TheVersionMenuKeepsTheTabAndTheFile()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        Assert.True((await registry.PublishAsync(token, registry.Archive("alice.menu", "1.0.0"))).IsSuccessStatusCode);
        Assert.True((await registry.PublishAsync(token, registry.Archive("alice.menu", "1.1.0"))).IsSuccessStatusCode);

        string code = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.menu/1.1.0?tab=code&file=menu.flet"));
        Assert.Contains("href=\"/packages/alice.menu/1.0.0?tab=code&amp;file=menu.flet\"", code);
        string dependencies = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.menu?tab=dependencies"));
        Assert.Contains("href=\"/packages/alice.menu/1.0.0?tab=dependencies\"", dependencies);
        string readme = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.menu"));
        Assert.Contains("href=\"/packages/alice.menu/1.0.0\"", readme);
        Assert.Equal("", Pages.Kept("readme", "x"));
        Assert.Equal("?tab=versions", Pages.Kept("versions", "x"));
        Assert.Equal("?tab=code&file=a%20b%2Fc.flet", Pages.Kept("code", "a b/c.flet"));
    }
}
