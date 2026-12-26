using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using TauSharp.Extensions.WebAccess.Search;

namespace TauSharp.Extensions.WebAccess.Pages;

/// <param name="Url">Where the page is after redirects.</param>
/// <param name="Note">Something the model should know about the text, such as that it is only a part of the page.</param>
public sealed record Page(string Url, string? Title, string Text, string? Note = null);

/// <summary>Downloads pages and turns them into text.</summary>
sealed partial class PageReader : IDisposable
{
    const int MaxBytes = 10 * 1024 * 1024, MaxRedirects = 8, KeptPages = 20;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30), KeepFor = TimeSpan.FromMinutes(15);

    readonly NetworkGuard _guard;
    readonly IWebProxy _proxy;
    readonly HttpClient _http;
    readonly ConcurrentDictionary<(string Url, bool Full), (DateTime Read, Page Page)> _pages = [];

    static PageReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public PageReader(NetworkGuard guard, HttpMessageHandler? handler = null, IWebProxy? proxy = null)
    {
        (_guard, _proxy) = (guard, proxy ?? HttpClient.DefaultProxy);
        _http = new(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, Proxy = _proxy, AutomaticDecompression = DecompressionMethods.All, ConnectCallback = guard.ConnectAsync,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2), ConnectTimeout = TimeSpan.FromSeconds(15),
        }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; TauSharp-WebAccess/1.0; +https://github.com/Berezhnyk/TauSharp.Extensions)");
        // Some sites have a version for agents and send it to those who ask for Markdown.
        _http.DefaultRequestHeaders.Accept.ParseAdd("text/markdown, text/html;q=0.9, application/xhtml+xml;q=0.9, */*;q=0.5");
        _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en, *;q=0.5");
    }

    /// <param name="full">Everything on the page instead of its main text.</param>
    public async Task<Page> ReadAsync(string address, bool full, CancellationToken ct)
    {
        var url = Address(address);
        // The rest of a long page comes from memory, so that the parts fit together.
        var key = (url.AbsoluteUri, full);
        if (_pages.TryGetValue(key, out var kept) && DateTime.UtcNow - kept.Read < KeepFor) return kept.Page;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        Page page;
        try
        {
            var (from, type, charset, bytes) = await DownloadAsync(url, limit.Token);
            page = await Task.Run(() => Convert(from, type, charset, bytes, full, limit.Token), limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new WebAccessException($"{url.Host} did not answer within {Timeout.TotalSeconds:0} seconds."); }
        catch (Exception e) when (e is HttpRequestException { InnerException: WebAccessException }) { throw e.InnerException!; }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new WebAccessException($"{url} cannot be read: {e.Message}", e); }
        _pages[key] = (DateTime.UtcNow, page);
        foreach (var old in _pages.OrderByDescending(p => p.Value.Read).Skip(KeptPages)) _pages.TryRemove(old.Key, out _);
        return page;
    }

    internal static Uri Address(string address)
    {
        address = address.Trim();
        if (!address.Contains("://")) address = "https://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Host.Length == 0) throw new WebAccessException($"This is not a web address: {address}");
        // The page of a file on GitHub is mostly buttons; the file itself is what is wanted.
        if (url.Host == "github.com" && GitHubFile().Match(url.AbsolutePath) is { Success: true } m) url = new($"https://raw.githubusercontent.com/{m.Groups[1].Value}/{m.Groups[2].Value}");
        return new UriBuilder(url) { Fragment = "", UserName = "", Password = "" }.Uri;
    }

    async Task<(Uri Url, string? Type, string? Charset, byte[] Bytes)> DownloadAsync(Uri url, CancellationToken ct)
    {
        for (var i = 0; i <= MaxRedirects; i++)
        {
            await _guard.CheckAsync(url, _proxy.IsBypassed(url) || _proxy.GetProxy(url) is not { } proxy || proxy == url ? null : proxy, ct);
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } next)
            {
                url = new(url, next);
                continue;
            }
            if (!response.IsSuccessStatusCode)
                throw new WebAccessException($"{url} answered with HTTP {(int)response.StatusCode} {response.ReasonPhrase}." + ((int)response.StatusCode is 401 or 403 or 429 or 503 ? " The site may require a sign-in or refuse programs." : ""));
            var type = response.Content.Headers.ContentType;
            return (url, type?.MediaType?.ToLowerInvariant(), type?.CharSet?.Trim('"', '\''), await BodyAsync(response, url, ct));
        }
        throw new WebAccessException($"{url} redirects too often.");
    }

    static async Task<byte[]> BodyAsync(HttpResponseMessage response, Uri url, CancellationToken ct)
    {
        var tooLarge = new WebAccessException($"{url} is larger than {MaxBytes / 1024 / 1024} MB. Download it with another tool if it is needed.");
        if (response.Content.Headers.ContentLength > MaxBytes) throw tooLarge;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var body = new MemoryStream();
        var buffer = new byte[81920];
        for (int n; (n = await stream.ReadAsync(buffer, ct)) > 0;)
        {
            body.Write(buffer, 0, n);
            if (body.Length > MaxBytes) throw tooLarge;
        }
        return body.ToArray();
    }

    static Page Convert(Uri url, string? type, string? charset, byte[] bytes, bool full, CancellationToken ct)
    {
        if (type == "application/pdf" || bytes.AsSpan().StartsWith("%PDF-"u8)) return Pdf.Read(url, bytes, ct);
        var isText = type is null or "application/octet-stream" ? !bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).Contains((byte)0)
            : type.StartsWith("text/") || TextType().IsMatch(type);
        if (!isText) throw new WebAccessException($"{url} is not text but {type ?? "a binary file"}. Download it with another tool if it is needed.");
        var isHtml = type is "text/html" or "application/xhtml+xml";
        var text = Decode(bytes, charset, isHtml);
        return isHtml || type is null && HtmlStart().IsMatch(text) ? Html.Read(url, text, full)
            : new(url.AbsoluteUri, null, (type == "text/markdown" || url.AbsolutePath.EndsWith(".md") ? FullLinks(text, url) : text).ReplaceLineEndings("\n").Trim());
    }

    /// <summary>Completes the links of a Markdown file, so that they can be followed.</summary>
    internal static string FullLinks(string markdown, Uri url) => RelativeLink().Replace(markdown, m => m.Groups[1].Success && Uri.TryCreate(url, m.Groups[1].Value, out var to) ? $"]({to.AbsoluteUri}{m.Groups[2].Value})" : m.Value);

    /// <summary>The encoding comes from the first bytes, the server or the page, in this order.</summary>
    internal static string Decode(byte[] bytes, string? charset, bool isHtml)
    {
        if (isHtml && charset is null && Charset().Match(Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 4096))) is { Success: true } m) charset = m.Groups[1].Value;
        Encoding encoding;
        try { encoding = charset is null ? Encoding.UTF8 : Encoding.GetEncoding(charset); }
        catch (ArgumentException) { encoding = Encoding.UTF8; }
        using var reader = new StreamReader(new MemoryStream(bytes), encoding, true);
        return reader.ReadToEnd();
    }

    public void Dispose() => _http.Dispose();

    [GeneratedRegex(@"^/([^/]+/[^/]+)/(?:blob|raw)/(.+)$")] private static partial Regex GitHubFile();
    [GeneratedRegex(@"^application/(.+\+)?(json|xml|yaml|x-yaml|toml|javascript|ecmascript|x-javascript|x-sh|sql|graphql|x-ndjson|rtf)$")] private static partial Regex TextType();
    [GeneratedRegex(@"\A\s*(<!doctype html|<html)", RegexOptions.IgnoreCase)] private static partial Regex HtmlStart();
    // Code comes first, so that it stays as it is.
    [GeneratedRegex(@"```[\s\S]*?```|`[^`\n]*`|\]\((?!#|[a-zA-Z][\w+.-]*:)([^()\s]+)( +""[^""\n]*"")?\)")] private static partial Regex RelativeLink();
    [GeneratedRegex(@"<meta[^>]+charset\s*=\s*[""']?\s*([\w-]+)", RegexOptions.IgnoreCase)] private static partial Regex Charset();
}
