using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Froglet.Registry.Web;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// The search boxes' suggestions: /search/suggest answers JSON with the search's first hits, the pages carry the
/// empty lists and the option's model that app.js fills, and nothing of the query comes back as markup.
/// (What the script does with them in a browser: Tools/frogpkg-ui/layout-checks.mjs, check search-suggest.)
/// </summary>
public sealed partial class SearchSuggestTests
{
    private static async Task<(JsonElement Answer, HttpResponseMessage Response)> SuggestAsync(RegistryFixture registry, string query)
    {
        HttpResponseMessage response = await registry.Http.GetAsync("/search/suggest?q=" + Uri.EscapeDataString(query));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        return (JsonDocument.Parse(body).RootElement.Clone(), response);
    }

    private static List<string> Names(JsonElement answer) =>
        answer.GetProperty("hits").EnumerateArray().Select(hit => hit.GetProperty("name").GetString()!).ToList();

    [Fact]
    public async Task SuggestionsAreTheSearchsFirstHitsInItsOrder()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        // Ten publishes, the registry's limit a minute: the exact name, eight more starting with it, one without.
        List<string> names = ["store", .. Enumerable.Range(0, Pages.SuggestLimit).Select(i => $"store_{i:D2}"), "other"];
        foreach (string name in names)
        {
            HttpResponseMessage published = await registry.PublishAsync(token, registry.Archive(name, name == "store" ? "2.1.0" : "1.0.0", docs: false));
            Assert.True(published.StatusCode == HttpStatusCode.Created, name + ": " + await published.Content.ReadAsStringAsync());
        }

        (JsonElement answer, HttpResponseMessage response) = await SuggestAsync(registry, "store");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("store", answer.GetProperty("query").GetString());

        // The search's own ranking (the exact name first), cut to the list's length.
        string api = await registry.Http.GetStringAsync("/api/v2/search?q=store");
        List<string> searched = JsonDocument.Parse(api).RootElement.EnumerateArray().Select(hit => hit.GetProperty("name").GetString()!).ToList();
        Assert.True(searched.Count > Pages.SuggestLimit, api);
        Assert.Equal(searched.Take(Pages.SuggestLimit), Names(answer));
        Assert.Equal("store", Names(answer)[0]);
        Assert.DoesNotContain("other", Names(answer));

        // What a card shows of each: its latest version and its description, and nothing more.
        JsonElement first = answer.GetProperty("hits")[0];
        Assert.Equal("2.1.0", first.GetProperty("version").GetString());
        Assert.Equal("A test package", first.GetProperty("description").GetString());
        Assert.Equal(["description", "name", "version"], first.EnumerateObject().Select(p => p.Name).Order());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyQueryHasNoSuggestion(string query)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", docs: false));
        (JsonElement answer, _) = await SuggestAsync(registry, query);
        Assert.Empty(Names(answer));
    }

    [Fact]
    public async Task ALongQueryIsCutAsTheSearchPageCutsIt()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        (JsonElement answer, _) = await SuggestAsync(registry, new string('a', 300));
        Assert.Equal(new string('a', 200), answer.GetProperty("query").GetString());
    }

    /// <summary>The query comes back in the answer: as a JSON string the browser never reads as a document.</summary>
    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("\"><img src=x onerror=alert(1)>")]
    [InlineData("</script><svg onload=alert(1)>&amp;")]
    public async Task TheQueryComesBackAsJsonNeverAsMarkup(string query)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        HttpResponseMessage response = await registry.Http.GetAsync("/search/suggest?q=" + Uri.EscapeDataString(query));
        string body = await response.Content.ReadAsStringAsync();
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.DoesNotContain("<", body);
        Assert.DoesNotContain(">", body);
        Assert.Equal(query, JsonDocument.Parse(body).RootElement.GetProperty("query").GetString());
    }

    /// <summary>
    /// The header's box on every page and the home page's box each name a hidden list of their own, which holds only
    /// its hidden model option, whose parts app.js finds by their data- attributes.
    /// </summary>
    [Fact]
    public async Task ThePagesCarryTheListsAndTheOptionsModel()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", docs: false));

        foreach ((string path, string[] boxes) in new[]
                 {
                     ("/", new[] { "site-search", "hero-search" }),
                     ("/search?q=greet", new[] { "site-search" }),
                     ("/packages/greet", new[] { "site-search" }),
                 })
        {
            string page = Markup.Bare(await registry.Http.GetStringAsync(path));
            List<string> named = SuggestInput().Matches(page).Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(boxes, named.Select(input => input[..input.IndexOf('"')]));
            foreach (string box in boxes)
            {
                Assert.Matches($"<input id=\"{box}\"[^>]* autocomplete=\"off\"[^>]* data-suggest=\"{box}-list\"", page);
                Assert.Contains($"<ul role=\"listbox\" aria-label=\"Suggestions\" id=\"{box}-list\" hidden=\"\">" +
                                "<li data-suggest-model=\"\" hidden=\"\"><a tabindex=\"-1\"><span><span data-name=\"\"></span>" +
                                "<span data-version=\"\"></span></span><span data-description=\"\"></span></a></li></ul>", page);
            }
            // No option is drawn on the server: only the script makes them, from what the reader typed.
            Assert.DoesNotContain("role=\"option\"", page);
        }
    }

    [GeneratedRegex("<input id=\"([^\"]*\"[^>]*) data-suggest=")]
    private static partial Regex SuggestInput();
}
