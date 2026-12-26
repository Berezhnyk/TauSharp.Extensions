using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TauSharp.Ai;

namespace TauSharp.Extensions.WebAccess.Search;

/// <summary>Exa with an API key. See https://docs.exa.ai.</summary>
sealed class ExaSearch(HttpClient http, string key) : SearchServiceBase(http)
{
    public override string Name => "Exa";

    protected override async Task<IEnumerable<SearchResult>> FindAsync(SearchRequest request, CancellationToken ct)
    {
        var body = Arguments(request);
        body["contents"] = new JsonObject { ["highlights"] = true };
        var message = new HttpRequestMessage(HttpMethod.Post, "https://api.exa.ai/search") { Content = JsonContent.Create(body) };
        message.Headers.Add("x-api-key", key);
        return Read(Parse(await SendAsync(message, ct)));
    }

    internal static JsonObject Arguments(SearchRequest request)
    {
        var o = new JsonObject { ["query"] = request.Query, ["type"] = "auto", ["numResults"] = request.Count };
        if (request.Only.Count > 0) o["includeDomains"] = new JsonArray([.. request.Only.Select(d => (JsonNode)d!)]);
        if (request.Without.Count > 0) o["excludeDomains"] = new JsonArray([.. request.Without.Select(d => (JsonNode)d!)]);
        if (request.Recency is { } r)
            o["startPublishedDate"] = DateTime.UtcNow.AddDays(-(r switch { Recency.Day => 1, Recency.Week => 7, Recency.Month => 31, _ => 366 })).ToString("yyyy-MM-ddTHH:mm:ss.000Z");
        return o;
    }

    internal static IEnumerable<SearchResult> Read(JsonNode? answer) => Items(answer.Get("results")).Select(r =>
    {
        var highlights = string.Join(" … ", Items(r.Get("highlights")).Select(h => h.Str()).OfType<string>());
        return new SearchResult(r.Get("title").Str() ?? "", r.Get("url").Str() ?? "", highlights.Length > 0 ? highlights : r.Get("text").Str() ?? "", r.Get("publishedDate").Str());
    });
}

/// <summary>Exa's public MCP server, which answers a limited number of searches without a key.</summary>
sealed partial class ExaFreeSearch(HttpClient http) : SearchServiceBase(http)
{
    const string Basic = "web_search_exa", Filtered = "web_search_advanced_exa";

    public override string Name => "Exa";
    protected override string Refused => LimitReached;
    protected override string LimitReached => "Exa allows no more searches without an account for now. The user can set up a key or another search service with /web-search.";

    protected override async Task<IEnumerable<SearchResult>> FindAsync(SearchRequest request, CancellationToken ct)
    {
        // Only the advanced tool knows dates and domains.
        return request.Recency is null && request.Only.Count == 0 && request.Without.Count == 0
            ? await CallAsync(Basic, new() { ["query"] = request.Query, ["numResults"] = request.Count }, ct)
            : await CallAsync(Filtered, ExaSearch.Arguments(request), ct);
    }

    async Task<IEnumerable<SearchResult>> CallAsync(string tool, JsonObject arguments, CancellationToken ct)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"https://mcp.exa.ai/mcp?tools={tool}")
        {
            Content = JsonContent.Create(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments } }),
        };
        message.Headers.Accept.ParseAdd("application/json");
        message.Headers.Accept.ParseAdd("text/event-stream");
        var answer = Answer(await SendAsync(message, ct)) ?? throw new WebAccessException("Exa sent an empty answer.");
        if (answer.Get("error") is { } error) throw new WebAccessException($"Exa reports an error: {error.Get("message").Str()}");
        var result = answer.Get("result");
        if (result.Get("_meta").Get("ai.exa/rateLimited").Bool() == true) throw new WebAccessException(LimitReached);
        var text = string.Join("\n", Items(result.Get("content")).Select(c => c.Get("text").Str()).OfType<string>());
        if (result.Get("isError").Bool() == true) throw new WebAccessException($"Exa reports an error: {Shorten(OneLine(text), 300)}");
        return ReadText(text);
    }

    /// <summary>The answer is a JSON object, or a stream of events that has it as data.</summary>
    static JsonNode? Answer(string body)
    {
        if (body.TrimStart().StartsWith('{')) return Parse(body);
        return body.Split('\n').Where(l => l.StartsWith("data:")).Select(l => l[5..].Trim()).Where(d => d.StartsWith('{')).Select(Parse)
            .FirstOrDefault(m => m.Get("result") is not null || m.Get("error") is not null);
    }

    /// <summary>The advanced tool answers with the JSON of the API, the basic one with blocks of text that start with <c>Title:</c>.</summary>
    internal static IEnumerable<SearchResult> ReadText(string text)
    {
        if (text.TrimStart().StartsWith('{')) return ExaSearch.Read(Parse(text));
        return Blocks().Split(text).Select(block =>
        {
            var body = Body().Match(block);
            // A line "URL:" in the text of the page is not the address of the result.
            var head = body.Success ? block[..body.Index] : block;
            string Field(string name) => Regex.Match(head, $@"^{name}: *(.*?)\r?$", RegexOptions.Multiline).Groups[1].Value;
            return new SearchResult(Field("Title"), Field("URL"), body.Success ? Rule().Replace(block[(body.Index + body.Length)..], "") : "", Field("Published(?: Date)?"));
        }).Where(r => r.Url.Length > 0).ToList();
    }

    [GeneratedRegex(@"^(?=Title: )", RegexOptions.Multiline)] private static partial Regex Blocks();
    [GeneratedRegex(@"^(?:Text|Highlights):", RegexOptions.Multiline)] private static partial Regex Body();
    [GeneratedRegex(@"\n---\s*\z")] private static partial Regex Rule();
}
