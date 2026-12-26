using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TauSharp.Ai;

namespace TauSharp.Extensions.WebAccess.Search;

public enum Recency { Day, Week, Month, Year }

/// <param name="Only">Domains that results must come from. Empty allows all.</param>
/// <param name="Without">Domains to leave out.</param>
public sealed record SearchRequest(string Query, int Count, Recency? Recency = null, IReadOnlyList<string>? Only = null, IReadOnlyList<string>? Without = null)
{
    public IReadOnlyList<string> Only { get; init; } = Only ?? [];
    public IReadOnlyList<string> Without { get; init; } = Without ?? [];

    /// <summary>The query with <c>site:</c> filters, for services that have no parameter for domains.</summary>
    internal string WithSites => string.Join(' ', new[] { Query, string.Join(" OR ", Only.Select(d => "site:" + d)) }.Concat(Without.Select(d => "-site:" + d)).Where(p => p.Length > 0));

    internal bool Accepts(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https"
        && (Only.Count == 0 || Only.Any(d => IsIn(u.Host, d))) && !Without.Any(d => IsIn(u.Host, d));

    static bool IsIn(string host, string domain) => host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
}

public sealed record SearchResult(string Title, string Url, string Snippet, string? Date = null);

/// <summary>A failure that the model and the user should read as it is.</summary>
public sealed class WebAccessException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One search service.</summary>
interface ISearchService
{
    string Name { get; }
    Task<IReadOnlyList<SearchResult>> SearchAsync(SearchRequest request, CancellationToken ct);
}

/// <summary>What the services have in common: sending the request, reading JSON and cleaning up results.</summary>
abstract partial class SearchServiceBase(HttpClient http) : ISearchService
{
    const int SnippetLength = 600;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public abstract string Name { get; }
    protected abstract Task<IEnumerable<SearchResult>> FindAsync(SearchRequest request, CancellationToken ct);

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(SearchRequest request, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            return [.. (await FindAsync(request, limit.Token)).Where(r => request.Accepts(r.Url)).DistinctBy(r => r.Url).Take(request.Count).Select(Clean)];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new WebAccessException($"{Name} did not answer within {Timeout.TotalSeconds:0} seconds."); }
        catch (HttpRequestException e) { throw new WebAccessException($"{Name} cannot be reached: {e.Message}", e); }
        catch (JsonException e) { throw new WebAccessException($"{Name} sent an answer that is not valid: {e.Message}", e); }
    }

    protected async Task<string> SendAsync(HttpRequestMessage message, CancellationToken ct)
    {
        using (message)
        {
            using var response = await http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return body;
            throw new WebAccessException((int)response.StatusCode switch
            {
                401 or 403 => Refused,
                429 => LimitReached,
                var status => $"{Name} answered with HTTP {status}: {Shorten(OneLine(body), 300)}",
            });
        }
    }

    protected virtual string Refused => $"{Name} did not accept the key. The user can enter another one with /web-search.";
    protected virtual string LimitReached => $"{Name} allows no more searches for now. Try again later.";

    protected static JsonNode? Parse(string json) => JsonNode.Parse(json);
    protected static IEnumerable<JsonNode> Items(JsonNode? list) => (list as JsonArray)?.OfType<JsonNode>() ?? [];

    static SearchResult Clean(SearchResult r)
    {
        var title = OneLine(r.Title);
        return r with { Title = title.Length > 0 && title != "N/A" ? title : new Uri(r.Url).Host, Snippet = Shorten(OneLine(r.Snippet), SnippetLength), Date = Day(r.Date) };
    }

    static string? Day(string? date) => date is { Length: >= 10 } && DateOnly.TryParseExact(date[..10], "yyyy-MM-dd", out _) ? date[..10] : null;
    internal static string OneLine(string text) => Spaces().Replace(text, " ").Trim();
    internal static string Shorten(string text, int length)
    {
        if (text.Length <= length) return text;
        var end = text.LastIndexOf(' ', length - 1);
        return text[..(end > length / 2 ? end : length)] + "…";
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
