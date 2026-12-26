using TauSharp.Extensions.WebAccess.Pages;
using TauSharp.Extensions.WebAccess.Search;

namespace TauSharp.Extensions.WebAccess.Tests;

/// <summary>Asks the real services and sites. Off unless <c>WEB_ACCESS_LIVE</c> is set, because their answers change.</summary>
public class LiveTests(ITestOutputHelper output)
{
    static void OnlyLive() => Assert.SkipUnless(Environment.GetEnvironmentVariable("WEB_ACCESS_LIVE") is { Length: > 0 }, "WEB_ACCESS_LIVE is not set.");

    [Theory]
    [InlineData(null, null), InlineData(Recency.Month, null), InlineData(null, "learn.microsoft.com")]
    public async Task Exa_answers_without_an_account(Recency? recency, string? domain)
    {
        OnlyLive();
        var found = await new ExaFreeSearch(new()).SearchAsync(new("latest .NET release", 5, recency, domain is null ? [] : [domain]), default);
        foreach (var r in found) output.WriteLine($"{r.Title} | {r.Url} | {r.Date} | {r.Snippet}");
        Assert.NotEmpty(found);
        Assert.All(found, r => Assert.NotEmpty(r.Snippet));
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Markdown", "John Gruber")]
    [InlineData("https://learn.microsoft.com/en-us/dotnet/csharp/tour-of-csharp/", "C#")]
    [InlineData("https://news.ycombinator.com/", "comments")]
    [InlineData("https://github.com/Berezhnyk/TauSharp", "TauSharp")]
    [InlineData("https://github.com/Berezhnyk/TauSharp/blob/main/README.md", "TauSharp")]
    [InlineData("https://arxiv.org/pdf/1706.03762", "Attention")]
    [InlineData("https://stackoverflow.com/questions/11227809/why-is-processing-a-sorted-array-faster-than-processing-an-unsorted-array", "branch")]
    [InlineData("https://www.heise.de/", "heise")]
    public async Task Sites_can_be_read(string url, string expected)
    {
        OnlyLive();
        using var reader = new PageReader(new(() => []));
        var page = await reader.ReadAsync(url, false, default);
        output.WriteLine($"{page.Title} | {page.Url} | {page.Text.Length} characters | {page.Note}\n{page.Text[..Math.Min(1500, page.Text.Length)]}");
        Assert.Contains(expected, page.Title + page.Text, StringComparison.OrdinalIgnoreCase);
    }
}
