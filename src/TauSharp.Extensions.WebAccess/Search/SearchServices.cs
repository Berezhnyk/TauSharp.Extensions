using TauSharp.Ai;

namespace TauSharp.Extensions.WebAccess.Search;

/// <summary>Chooses the service for a search from the user's settings and keys.</summary>
sealed class SearchServices(HttpClient http, Func<string, string?>? environment = null)
{
    readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    /// <summary>Where the key of a service is kept in the user's credentials.</summary>
    public static string CredentialId(SearchService service) => "web-search:" + service.ToString().ToLowerInvariant();

    /// <summary>The environment variable that can hold the key of a service.</summary>
    public static string Variable(SearchService service) => service.ToString().ToUpperInvariant() + "_API_KEY";

    /// <summary>The key that the user entered, else the one in <c>EXA_API_KEY</c> or <c>BRAVE_API_KEY</c>.</summary>
    public string? Key(SearchService service, ICredentialStore credentials)
    {
        var key = credentials.Get(CredentialId(service))?.Key is { } stored ? ConfigValue.Resolve(stored) : _environment(Variable(service));
        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }

    /// <summary>
    /// The services to try, in this order. Exa without an account is only used when the user chose it or set up nothing else, so
    /// that searches meant for the user's own server never go to another company.
    /// </summary>
    public IReadOnlyList<ISearchService> For(WebAccessConfig config, ICredentialStore credentials)
    {
        ISearchService? Exa() => Key(SearchService.Exa, credentials) is { } key ? new ExaSearch(http, key) : null;
        ISearchService? Brave() => Key(SearchService.Brave, credentials) is { } key ? new BraveSearch(http, key) : null;
        ISearchService? Searxng() => string.IsNullOrWhiteSpace(config.SearxngUrl) ? null : new SearxngSearch(http, config.SearxngUrl.Trim());
        switch (config.Search)
        {
            case SearchService.Exa: return [Exa() ?? new ExaFreeSearch(http)];
            case SearchService.Brave: return [Brave() ?? throw new WebAccessException("Brave Search needs a key. It is set in the settings, under Web access.")];
            case SearchService.Searxng: return [Searxng() ?? throw new WebAccessException("The address of the SearXNG server is missing. It is set in the settings, under Web access.")];
            default:
                List<ISearchService> found = [.. new[] { Searxng(), Brave(), Exa() }.OfType<ISearchService>()];
                return found.Count > 0 ? found : [new ExaFreeSearch(http)];
        }
    }

    /// <summary>Searches with the first service that answers.</summary>
    public async Task<(string Service, IReadOnlyList<SearchResult> Results)> SearchAsync(WebAccessConfig config, ICredentialStore credentials, SearchRequest request, CancellationToken ct)
    {
        List<string> failures = [];
        foreach (var service in For(config, credentials))
            try { return (service.Name, await service.SearchAsync(request, ct)); }
            catch (WebAccessException e) { failures.Add(e.Message); }
        throw new WebAccessException(string.Join("\n", failures));
    }
}
