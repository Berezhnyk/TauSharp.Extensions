using System.Text.Json.Nodes;
using TauSharp.Ai;
using TauSharp.Extensions.WebAccess.Search;

namespace TauSharp.Extensions.WebAccess.Tests;

public class SearchTests
{
    static Task<IReadOnlyList<SearchResult>> Search(FakeWeb web, Func<HttpClient, ISearchService> create, SearchRequest request) => create(new(web)).SearchAsync(request, default);

    [Fact]
    public async Task Exa_with_a_key_sends_filters_and_reads_highlights()
    {
        var web = new FakeWeb().On("https://api.exa.ai/search", """{"results":[{"title":"A","url":"https://docs.x.org/a","publishedDate":"2026-12-01T10:00:00.000Z","highlights":["one  \n two","three"]},{"title":"B","url":"https://y.org/b"}]}""", "application/json");
        var found = await Search(web, h => new ExaSearch(h, "secret"), new("q", 5, Recency.Week, ["x.org"], ["bad.org"]));
        Assert.Equal([new("A", "https://docs.x.org/a", "one two … three", "2026-12-01")], found);
        var (message, text) = Assert.Single(web.Requests);
        Assert.Equal("secret", Assert.Single(message.Headers.GetValues("x-api-key")));
        var body = JsonNode.Parse(text)!;
        Assert.Equal("""["x.org"]""", body["includeDomains"]!.ToJsonString());
        Assert.Equal("""["bad.org"]""", body["excludeDomains"]!.ToJsonString());
        Assert.Equal(DateTime.UtcNow.AddDays(-7), DateTime.Parse((string)body["startPublishedDate"]!, null, System.Globalization.DateTimeStyles.AdjustToUniversal), TimeSpan.FromMinutes(1));
    }

    const string FreeText = "Title: First\nURL: https://a.org/1\nPublished: 2026-11-02T00:00:00.000Z\nAuthor: N/A\nHighlights:\nSome text\nURL: https://evil.org\n---\nTitle: Second\nURL: https://b.org/2\nText: More\n\n---\n";

    [Fact]
    public async Task Exa_without_a_key_reads_text_from_an_event_stream()
    {
        var web = new FakeWeb().On("https://mcp.exa.ai/mcp", "event: message\ndata: " + new JsonObject { ["result"] = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = FreeText }) } }.ToJsonString() + "\n\n", "text/event-stream");
        var found = await Search(web, h => new ExaFreeSearch(h), new("q", 5));
        Assert.Equal([new("First", "https://a.org/1", "Some text URL: https://evil.org", "2026-11-02"), new("Second", "https://b.org/2", "More")], found);
        Assert.Contains("web_search_exa", web.Requests.Single().Body);
        await Search(web, h => new ExaFreeSearch(h), new("q", 5, Recency.Day));
        Assert.Contains("web_search_advanced_exa", web.Requests.Last().Body);
    }

    [Fact]
    public async Task Exa_without_a_key_explains_its_limit()
    {
        var web = new FakeWeb().On("https://mcp.exa.ai/mcp", """{"result":{"_meta":{"ai.exa/rateLimited":true},"content":[]}}""", "application/json");
        Assert.Contains("/web-search", (await Assert.ThrowsAsync<WebAccessException>(() => Search(web, h => new ExaFreeSearch(h), new("q", 5)))).Message);
    }

    [Fact]
    public async Task Brave_gets_domains_in_the_query_and_loses_its_tags()
    {
        var web = new FakeWeb().On("https://api.search.brave.com/res/v1/web/search", """{"web":{"results":[{"title":"<strong>C#</strong> &amp; you","url":"https://a.org/","description":"x &lt; y","page_age":"2026-01-02T03:04:05"},{"title":"no","url":"https://c.org/","description":""}]}}""", "application/json");
        var found = await Search(web, h => new BraveSearch(h, "k"), new("c# new", 3, Recency.Month, ["a.org", "b.org"], ["c.org"]));
        Assert.Equal([new("C# & you", "https://a.org/", "x < y", "2026-01-02")], found);
        Assert.Equal("?q=c%23%20new%20site%3Aa.org%20OR%20site%3Ab.org%20-site%3Ac.org&count=3&freshness=pm", web.Requests.Single().Message.RequestUri!.Query);
    }

    [Fact]
    public async Task Searxng_is_asked_for_json()
    {
        var web = new FakeWeb().On("http://localhost:8080/search", """{"results":[{"title":"A","url":"https://a.org/","content":"text"}]}""", "application/json");
        Assert.Equal([new("A", "https://a.org/", "text")], await Search(web, h => new SearxngSearch(h, "http://localhost:8080/"), new("q", 5, Recency.Year)));
        Assert.Equal("?format=json&q=q&time_range=year", web.Requests.Single().Message.RequestUri!.Query);
        web.On("http://localhost:8080/search", "no", status: 403);
        Assert.Contains("json", (await Assert.ThrowsAsync<WebAccessException>(() => Search(web, h => new SearxngSearch(h, "http://localhost:8080"), new("q", 5)))).Message);
    }

    [Fact]
    public async Task Failures_never_contain_the_key()
    {
        var web = new FakeWeb().On("https://api.search.brave.com", "bad token", "text/plain", 401);
        var e = await Assert.ThrowsAsync<WebAccessException>(() => Search(web, h => new BraveSearch(h, "secret-key"), new("q", 5)));
        Assert.Contains("did not accept the key", e.Message);
        Assert.DoesNotContain("secret-key", e.ToString());
        await Assert.ThrowsAsync<WebAccessException>(() => Search(new FakeWeb().On("https://api.search.brave.com", "<html>"), h => new BraveSearch(h, "k"), new("q", 5)));
    }

    [Fact]
    public async Task Automatic_uses_what_is_set_up_and_never_adds_exa()
    {
        var store = new MemoryCredentialStore();
        var environment = new Dictionary<string, string>();
        var services = new SearchServices(new(new FakeWeb()), environment.GetValueOrDefault);
        string[] Names(WebAccessConfig c) => [.. services.For(c, store).Select(s => s.GetType().Name)];
        Assert.Equal(["ExaFreeSearch"], Names(new()));
        environment["BRAVE_API_KEY"] = "k";
        Assert.Equal(["SearxngSearch", "BraveSearch"], Names(new() { SearxngUrl = "http://s" }));
        await store.ModifyAsync("web-search:exa", _ => Task.FromResult<Credential?>(Credential.ApiKey("k")));
        Assert.Equal(["ExaSearch"], Names(new() { Search = SearchService.Exa }));
        Assert.Throws<WebAccessException>(() => services.For(new() { Search = SearchService.Searxng }, store));
    }

    [Fact]
    public async Task The_next_service_answers_when_one_fails()
    {
        var web = new FakeWeb().On("http://s/search", "down", status: 500).On("https://api.search.brave.com", """{"web":{"results":[{"title":"A","url":"https://a.org/"}]}}""");
        var (service, results) = await new SearchServices(new(web), n => n == "BRAVE_API_KEY" ? "k" : null).SearchAsync(new() { SearxngUrl = "http://s" }, new MemoryCredentialStore(), new("q", 5), default);
        Assert.Equal(("Brave Search", 1), (service, results.Count));
    }
}
