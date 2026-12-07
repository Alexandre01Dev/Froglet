using Froglet.Registry.Web;
using Xunit;
using static Froglet.Registry.Web.SiteModels;

namespace Froglet.Registry.Tests;

/// <summary>
/// The package page's side card as npm's: repository and homepage (followed only when http(s)), the weekly downloads
/// and their chart, and for a package with commands, how to install them, the commands and their sandbox; what a new
/// version changes in them is said above its README, and cards say a package has commands.
/// </summary>
public sealed class RichPageTests
{
    private const string ToolSource =
        "/// Tidies files.\nexport fun main(args: List<String>): Int {\n    return 0;\n}\n\n" +
        "/// Checks files.\nexport fun check(args: List<String>): Int {\n    return 0;\n}\n";

    /// <summary>A package with commands: its manifest in blocks, the only form <c>commands</c> and <c>sandbox</c> take.</summary>
    private static byte[] Tool(RegistryFixture registry, string name, string version, string blocks) =>
        registry.Archive(name, version, ToolSource, files: new Dictionary<string, string>
        {
            [Froglet.ProjectSystem.FletProjectManifest.DefaultFileName] =
                $"project {name} {{\n    version = \"{version}\"\n    license = \"MIT\"\n    description = \"A test tool\"\n{blocks}\n}}\n",
        });

    private static async Task Published(RegistryFixture registry, string token, byte[] archive)
    {
        HttpResponseMessage response = await registry.PublishAsync(token, archive);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheSideCardLinksTheRepositoryAndHomepageOnlyWhenTheyAreWebAddresses()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await Published(registry, token, registry.Archive("alice.linked",
            manifestExtra: "repository https://git.example.org/alice/linked/\nhomepage https://linked.example.org"));
        await Published(registry, token, registry.Archive("alice.trapped",
            manifestExtra: "repository javascript:alert(1)\nhomepage //evil.example.org/x"));

        string linked = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.linked"));
        Assert.Contains("<h3>Repository</h3><div><a rel=\"nofollow noopener noreferrer\" href=\"https://git.example.org/alice/linked/\">git.example.org/alice/linked</a></div>", linked);
        Assert.Contains("<h3>Homepage</h3><div><a rel=\"nofollow noopener noreferrer\" href=\"https://linked.example.org/\">linked.example.org</a></div>", linked);

        string trapped = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.trapped"));
        Assert.Contains("<h3>Repository</h3><div>javascript:alert(1)</div>", trapped);
        Assert.Contains("<h3>Homepage</h3><div>//evil.example.org/x</div>", trapped);
        Assert.DoesNotContain("href=\"javascript:", trapped);
        Assert.DoesNotContain("href=\"//evil", trapped);

        // Without either line, neither section.
        await Published(registry, token, registry.Archive("alice.plain"));
        string plain = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.plain"));
        Assert.DoesNotContain("<h3>Repository</h3>", plain);
        Assert.DoesNotContain("<h3>Homepage</h3>", plain);
    }

    [Fact]
    public async Task TheWeeklyDownloadsAreLastWeeksCountAndAChartOfTheLastWeeks()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await Published(registry, token, registry.Archive("alice.counted"));
        await registry.Store.AddDownloadsAsync(new Dictionary<(string, string), long> { [("alice.counted", "1.0.0")] = 1234 });

        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.counted"));
        Assert.Contains("<h3>Weekly downloads</h3>", page);
        Assert.Contains("1,234", page);
        int today = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 86_400);
        Assert.Contains($"title=\"1,234 downloads in the week to {DateTime.UnixEpoch.AddDays(today):yyyy-MM-dd}\"", page);
        Assert.Contains($"aria-label=\"Downloads of the last {Pages.ChartWeeks} weeks\"", page);
        Assert.Equal(Pages.ChartWeeks, CountOf(page, " downloads in the week to ") + CountOf(page, " download in the week to "));
    }

    [Fact]
    public async Task WeeksAreCountedSevenDaysEachAndOlderDaysAreLeftOut()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await Published(registry, token, registry.Archive("alice.weeks"));
        await registry.Store.AddDownloadsAsync(new Dictionary<(string, string), long> { [("alice.weeks", "1.0.0")] = 5 });
        int today = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 86_400);

        Assert.Equal(new long[] { 0L, 0L, 5L }, await registry.Store.WeeklyDownloadsAsync("alice.weeks", 3, today));
        // Seen from a week later, those downloads are in the week before the last; from 3 weeks later, out of the chart.
        Assert.Equal(new long[] { 0L, 5L, 0L }, await registry.Store.WeeklyDownloadsAsync("alice.weeks", 3, today + 7));
        Assert.Equal(new long[] { 5L, 0L, 0L }, await registry.Store.WeeklyDownloadsAsync("alice.weeks", 3, today + 20));
        Assert.Equal(new long[] { 0L, 0L, 0L }, await registry.Store.WeeklyDownloadsAsync("alice.weeks", 3, today + 21));
        Assert.Equal(new long[] { 0L, 0L, 0L }, await registry.Store.WeeklyDownloadsAsync("alice.other", 3, today));
    }

    [Fact]
    public void BarsAreStepsOfEightOfTheBusiestWeekAndAnyDownloadShows()
    {
        Assert.Equal(["0", "1", "4", "8"], Pages.Bars([0, 1, 50, 100], 20_000).Select(bar => bar.Level));
        Assert.Equal(["0", "0"], Pages.Bars([0, 0], 20_000).Select(bar => bar.Level));
        List<Bar> one = Pages.Bars([1, 0], 20_000);
        Assert.Equal("1 download in the week to 2024-09-27", one[0].Title);
        Assert.Equal("0 downloads in the week to 2024-10-04", one[1].Title);
    }

    [Fact]
    public async Task APackageWithCommandsSaysHowToInstallThemWhatTheyAreAndWhatTheyMayReach()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await Published(registry, token, Tool(registry, "alice.tidy", "1.0.0", """
                capabilities fs
                commands {
                    tidy { function = main, description = "Tidies files" }
                }
                sandbox { fs = [cwd] }
            """));

        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.tidy"));
        Assert.Contains("<h3>Install its commands</h3>", page);
        Assert.Contains("frog tool install alice.tidy", page);
        Assert.Contains("<h3>Commands</h3><ul><li><code>tidy</code><span> Tidies files</span></li></ul>", page);
        Assert.Contains("<h3>Sandbox</h3><ul><li title=\"may read and write in cwd\"><span>fs</span> cwd</li></ul>", page);
        Assert.True(Markup.IsInert(Section(page, "<h3>Commands</h3>")));

        // A version without commands has none of it.
        await Published(registry, token, registry.Archive("alice.quiet"));
        string quiet = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.quiet"));
        Assert.DoesNotContain("frog tool install", quiet);
        Assert.DoesNotContain("<h3>Commands</h3>", quiet);
        Assert.DoesNotContain("<h3>Sandbox</h3>", quiet);

        // Cards say it: search and home.
        string search = Markup.Bare(await registry.Http.GetStringAsync("/search?q=tidy"));
        Assert.Contains("<span title=\"Commands: tidy\">commands</span>", search);
        Assert.DoesNotContain("commands</span>", Markup.Bare(await registry.Http.GetStringAsync("/search?q=quiet")));
    }

    [Fact]
    public async Task ANewVersionSaysWhichCommandsItAddsOrDropsAndWhatItsSandboxGains()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await Published(registry, token, Tool(registry, "alice.grow", "1.0.0", """
                capabilities fs
                commands { tidy = main }
                sandbox { fs-read = [project] }
            """));
        await Published(registry, token, Tool(registry, "alice.grow", "1.1.0", """
                capabilities fs, env
                commands {
                    check { function = check, description = "Checks files" }
                }
                sandbox { fs-read = [project], fs = [cwd], env = ["NO_COLOR"] }
            """));

        string page = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.grow/1.1.0"));
        Assert.Contains("<li><span>command</span> new command <code>check</code>: Checks files</li>", page);
        Assert.Contains("<li><span>command</span> <code>tidy</code> removed</li>", page);
        Assert.Contains("<li><span>sandbox</span> its commands may now reach <code>fs cwd</code></li>", page);
        Assert.Contains("<li><span>sandbox</span> its commands may now reach <code>env NO_COLOR</code></li>", page);
        Assert.DoesNotContain("<code>fs-read project</code>", page);   // held before: not new

        string first = Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.grow/1.0.0"));
        Assert.Contains("<li><span>command</span> new command <code>tidy</code></li>", first);
        Assert.Contains("<li><span>sandbox</span> its commands may now reach <code>fs-read project</code></li>", first);
    }

    [Fact]
    public async Task NativeCodeIsSaidAtTheTopOfThePage()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await Published(registry, token, registry.Archive("alice.bound", manifestExtra: "capabilities ffi"));
        await Published(registry, token, registry.Archive("alice.pure"));

        Assert.Contains(">native code</span>", Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.bound")));
        Assert.DoesNotContain(">native code</span>", Markup.Bare(await registry.Http.GetStringAsync("/packages/alice.pure")));
    }

    [Fact]
    public async Task TheIndexCarriesTheRepositoryAndHomepageAsTheArchiveSaysThem()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await Published(registry, token, registry.Archive("alice.indexed",
            manifestExtra: "repository https://git.example.org/alice/indexed\nhomepage https://indexed.example.org"));
        string index = await registry.Http.GetStringAsync("/api/v2/packages/alice.indexed");
        Assert.Contains("\"repository\":\"https://git.example.org/alice/indexed\"", index);
        Assert.Contains("\"homepage\":\"https://indexed.example.org\"", index);
    }

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        for (int at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = text.IndexOf(needle, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string Section(string page, string start)
    {
        int at = page.IndexOf(start, StringComparison.Ordinal);
        Assert.True(at >= 0, Markup.Around(page, start));
        int end = page.IndexOf("</section>", at, StringComparison.Ordinal);
        return page[at..end];
    }
}
