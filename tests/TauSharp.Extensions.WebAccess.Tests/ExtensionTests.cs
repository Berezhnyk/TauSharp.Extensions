using TauSharp.Ai;
using TauSharp.Extensibility;
using TauSharp.Extensions.WebAccess.Pages;
using TauSharp.Extensions.WebAccess.Search;

namespace TauSharp.Extensions.WebAccess.Tests;

/// <summary>The extension in a session of TauSharp.</summary>
public class ExtensionTests
{
    const string Results = """{"web":{"results":[{"title":"A","url":"https://a.org/","description":"text","page_age":"2026-01-02T00:00:00"},{"title":"B","url":"https://b.org/"}]}}""";

    [Fact]
    public async Task The_model_searches_with_the_chosen_service()
    {
        var web = new FakeWeb().On("https://api.search.brave.com", Results, "application/json");
        await using var s = await Session.StartAsync(web);
        await s.Credentials.ModifyAsync("web-search:brave", _ => Task.FromResult<Credential?>(Credential.ApiKey("k")));
        var result = await s.CallAsync("web_search", """{"query":"q","count":2,"domains":["https://a.org/docs","-c.org"],"recency":"day"}""");
        Assert.False(result.IsError, result.AllText());
        Assert.Equal("1. A\n   https://a.org/\n   2026-01-02\n   text", result.AllText());
        Assert.Contains("site%3Aa.org%20-site%3Ac.org", web.Requests.Single().Message.RequestUri!.Query);
    }

    [Fact]
    public async Task The_model_reads_a_long_page_in_parts()
    {
        var lines = string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"line {i}"));
        var web = new FakeWeb().On("https://93.184.215.14/", lines, "text/plain");
        await using var s = await Session.StartAsync(pages: web);
        var first = (await s.CallAsync("web_fetch", """{"url":"https://93.184.215.14/"}""")).AllText();
        var offset = System.Text.RegularExpressions.Regex.Match(first, @"Set offset to (\d+)").Groups[1].Value;
        var second = (await s.CallAsync("web_fetch", $$"""{"url":"https://93.184.215.14/","offset":{{offset}}}""")).AllText();
        Assert.Equal(lines, first[(first.IndexOf("\n\n") + 2)..] + second[(second.IndexOf("\n\n") + 2)..]);
        Assert.Single(web.Requests);
    }

    [Fact]
    public async Task A_blocked_address_is_an_error_for_the_model()
    {
        await using var s = await Session.StartAsync();
        var result = await s.CallAsync("web_fetch", """{"url":"http://localhost:8080/"}""");
        Assert.True(result.IsError);
        Assert.Contains("in the settings, under Web access", result.AllText());
    }

    [Fact]
    public async Task The_command_saves_a_key_and_tries_it()
    {
        var web = new FakeWeb().On("https://api.search.brave.com", Results, "application/json");
        await using var s = await Session.StartAsync(web);
        var (ui, fake) = FakeUI.Create("Brave Search, with an API key", " key ");
        s.Runtime.UI = ui;
        await s.Runtime.Session.PromptAsync("/web-search");
        Assert.Equal(["Web searches now use Brave Search. A test search worked."], fake.Notifications);
        Assert.True(fake.AskedSecretly);
        Assert.Equal("key", s.Credentials.Get("web-search:brave")?.Key);
        Assert.Equal(SearchService.Brave, WebAccessConfig.Load(s.AgentDir).Search);
        Assert.DoesNotContain("key", File.ReadAllText(WebAccessConfig.FileIn(s.AgentDir)));
    }

    [Fact]
    public async Task Cancelling_the_command_changes_nothing()
    {
        await using var s = await Session.StartAsync();
        (s.Runtime.UI, _) = FakeUI.Create("SearXNG, your own server", null);
        await s.Runtime.Session.PromptAsync("/web-search");
        Assert.False(File.Exists(WebAccessConfig.FileIn(s.AgentDir)));
    }

    [Fact]
    public async Task The_settings_page_sets_up_a_service_and_tests_it()
    {
        var web = new FakeWeb().On("https://api.search.brave.com", Results, "application/json");
        await using var s = await Session.StartAsync(web);
        var page = s.Runtime.Session.Extensions.SettingsPages.Single();
        T Field<T>(string id) where T : SettingsField => (T)page.Read().Single(f => f.Id == id);
        Assert.Equal(["search", "searxng", "Brave", "Exa", "test", "allowedHosts"], page.Read().Select(f => f.Id));

        await Field<ChoiceField>("search").Save("Brave", default);
        Assert.Equal(["search", "Brave", "test", "allowedHosts"], page.Read().Select(f => f.Id));
        Assert.Contains("needs a key", (await Assert.ThrowsAsync<WebAccessException>(() => Field<ButtonField>("test").Run(default))).Message);
        await Field<SecretField>("Brave").Save("key", default);
        Assert.True(Field<SecretField>("Brave").IsSet);
        Assert.Equal("Brave Search works.", await Field<ButtonField>("test").Run(default));
        await Field<SecretField>("Brave").Save(null, default);
        Assert.Null(s.Credentials.Get("web-search:brave"));

        await Field<ChoiceField>("search").Save("Searxng", default);
        await Assert.ThrowsAsync<WebAccessException>(async () => await Field<TextField>("searxng").Save("localhost:8080", default));
        await Field<TextField>("searxng").Save("http://localhost:8080", default);
        await Field<ListField>("allowedHosts").Save(["localhost"], default);
        var config = WebAccessConfig.Load(s.AgentDir);
        Assert.Equal((SearchService.Searxng, "http://localhost:8080"), (config.Search, config.SearxngUrl));
        Assert.Equal(["localhost"], config.AllowedHosts);
    }

    [Fact]
    public void Parts_never_split_a_character()
    {
        var page = new Page("https://a.org/", null, new string('a', WebAccessExtension.PartLength - 1) + "😀😀");
        var text = ((TextContent)WebAccessExtension.Show(page, 0).Content[0]).Text;
        Assert.EndsWith("a", text);
        Assert.EndsWith("\n\n😀😀", ((TextContent)WebAccessExtension.Show(page, WebAccessExtension.PartLength - 1).Content[0]).Text);
    }
}
