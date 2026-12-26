using TauSharp.Ai;

namespace TauSharp.Extensions.WebAccess.Search;

/// <summary>The user's own SearXNG server. See https://docs.searxng.org/dev/search_api.html.</summary>
sealed class SearxngSearch(HttpClient http, string address) : SearchServiceBase(http)
{
    public override string Name => "SearXNG";
    protected override string Refused => "SearXNG refused the search. Its settings.yml must list json under search.formats.";

    protected override async Task<IEnumerable<SearchResult>> FindAsync(SearchRequest request, CancellationToken ct)
    {
        if (!Uri.TryCreate(address.TrimEnd('/') + "/search", UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new WebAccessException($"The address of SearXNG is not valid: {address}");
        var query = $"?format=json&q={Uri.EscapeDataString(request.WithSites)}";
        if (request.Recency is { } r) query += "&time_range=" + r.ToString().ToLowerInvariant();
        return Items(Parse(await SendAsync(new(HttpMethod.Get, url + query), ct)).Get("results"))
            .Select(r => new SearchResult(r.Get("title").Str() ?? "", r.Get("url").Str() ?? "", r.Get("content").Str() ?? "", r.Get("publishedDate").Str()));
    }
}
