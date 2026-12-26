using System.Net;
using System.Text.RegularExpressions;
using TauSharp.Ai;

namespace TauSharp.Extensions.WebAccess.Search;

/// <summary>Brave Search. See https://api-dashboard.search.brave.com/app/documentation.</summary>
sealed partial class BraveSearch(HttpClient http, string key) : SearchServiceBase(http)
{
    public override string Name => "Brave Search";

    protected override async Task<IEnumerable<SearchResult>> FindAsync(SearchRequest request, CancellationToken ct)
    {
        var url = $"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(request.WithSites)}&count={request.Count}";
        if (request.Recency is { } r) url += "&freshness=" + (r switch { Recency.Day => "pd", Recency.Week => "pw", Recency.Month => "pm", _ => "py" });
        var message = new HttpRequestMessage(HttpMethod.Get, url);
        message.Headers.Add("X-Subscription-Token", key);
        message.Headers.Accept.ParseAdd("application/json");
        return Items(Parse(await SendAsync(message, ct)).Get("web").Get("results"))
            .Select(r => new SearchResult(Plain(r.Get("title").Str()), r.Get("url").Str() ?? "", Plain(r.Get("description").Str()), r.Get("page_age").Str()));
    }

    /// <summary>Brave marks the words of the query with tags and escapes the rest.</summary>
    static string Plain(string? html) => WebUtility.HtmlDecode(Tags().Replace(html ?? "", ""));

    [GeneratedRegex("<[^>]*>")] private static partial Regex Tags();
}
