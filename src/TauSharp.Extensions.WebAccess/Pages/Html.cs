using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using ReverseMarkdown;
using SmartReader;

namespace TauSharp.Extensions.WebAccess.Pages;

/// <summary>Turns HTML into Markdown.</summary>
static partial class Html
{
    /// <summary>Not text, or not visible on the page. Hidden text can also be meant to mislead agents.</summary>
    const string Invisible = "script, style, noscript, template, svg, canvas, iframe, object, embed, link, meta, button, input, select, textarea, [hidden], [aria-hidden=true], [style*='display:none' i], [style*='display: none' i], [style*='visibility:hidden' i], [style*='visibility: hidden' i]";

    static readonly Config Markdown = new() { Flavor = Config.MarkdownFlavor.GitHub, CommonMarkUseHtmlInlineTags = false, Formatting = { RemoveComments = true, OutputLineEnding = "\n" }, Tags = { Unknown = Config.UnknownTagsOption.Bypass } };

    public static Page Read(Uri url, string html, bool full)
    {
        var document = new HtmlParser().ParseDocument(html);
        FlattenCode(document);
        var title = document.Title?.Trim();
        var hasScripts = document.Scripts.Length > 0;
        // SmartReader looks for the title and dates in elements that are removed here.
        using var reader = full ? null : new Reader(url.AbsoluteUri, (IHtmlDocument)document.Clone()) { ContinueIfNotReadable = false, KeepClasses = true };
        var article = reader?.GetArticle();
        Clean(document, url);
        var all = Words(document.Body);

        string? note = null;
        IElement? body = document.Body;
        if (article is { IsReadable: true, Content.Length: > 0 })
        {
            var main = new HtmlParser().ParseDocument(article.Content);
            Clean(main, url);
            var words = Words(main.Body);
            // The main text of a list or a start page is a guess that leaves out most of it.
            if (words >= 50 && words * 5 >= all)
            {
                body = main.Body;
                if (words * 2 < all) note = "This is only the main text of the page. Set full to true to get everything on it.";
            }
            if (!string.IsNullOrWhiteSpace(article.Title)) title = article.Title.Trim();
        }
        var text = body is null ? "" : Tidy(new Converter(Markdown).Convert(body.InnerHtml));
        if (all < 30 && hasScripts) note = "The page has almost no text without JavaScript, which web_fetch does not run.";
        return new(url.AbsoluteUri, string.IsNullOrEmpty(title) ? null : title, text, note);
    }

    static int Words(IElement? e) => e is null ? 0 : Word().Count(e.TextContent);

    /// <summary>Leaves only text in blocks of code. Highlighters put words into buttons and other elements that would be removed.</summary>
    static void FlattenCode(IHtmlDocument document)
    {
        foreach (var block in document.QuerySelectorAll("pre").SelectMany(p => p.QuerySelectorAll("code") is { Length: > 0 } codes ? codes.AsEnumerable() : [p]).ToList())
        {
            foreach (var e in block.QuerySelectorAll("script, style, svg, [hidden], [aria-hidden=true]")) e.Remove();
            foreach (var e in block.QuerySelectorAll("br")) e.Replace(document.CreateTextNode("\n"));
            foreach (var line in block.QuerySelectorAll("div, li, p").Where(l => !l.TextContent.EndsWith('\n'))) line.AppendChild(document.CreateTextNode("\n"));
            block.TextContent = block.TextContent;
        }
    }

    static void Clean(IHtmlDocument document, Uri url)
    {
        foreach (var e in document.QuerySelectorAll(Invisible)) e.Remove();
        var address = document.QuerySelector("base[href]")?.GetAttribute("href") is { } b && Uri.TryCreate(url, b, out var found) ? found : url;
        foreach (var a in document.QuerySelectorAll("a[href]"))
        {
            // Links within the page and script links lead nowhere from here.
            if (a.GetAttribute("href") is { } href && !href.StartsWith('#') && Uri.TryCreate(address, href, out var to) && to.Scheme is "http" or "https" or "mailto" && Words(a) > 0) a.SetAttribute("href", to.AbsoluteUri);
            else a.Replace([.. a.ChildNodes]);
        }
        foreach (var image in document.QuerySelectorAll("img"))
            if (image.GetAttribute("alt")?.Trim() is { Length: > 0 } alt) image.Replace(document.CreateTextNode($"[Image: {alt}]"));
            else image.Remove();
    }

    /// <summary>Removes empty lines, and outside of code the escapes that only a Markdown viewer needs. They would end up in names such as <c>my_name</c>.</summary>
    static string Tidy(string markdown) => EmptyLines().Replace(LineEnds().Replace(
        Escapes().Replace(markdown.ReplaceLineEndings("\n"), m => m.Value[0] switch { '`' => m.Value, '\\' => m.Value[1..], _ => WebUtility.HtmlDecode(m.Value) }), "\n"), "\n\n").Trim();

    [GeneratedRegex(@"```[\s\S]*?\n[ \t]*```|`[^`\n]*`|\\[][_*!.+#()~-]|&(?:amp|lt|gt|quot);")] private static partial Regex Escapes();
    [GeneratedRegex(@"\w+")] private static partial Regex Word();
    [GeneratedRegex(@"[ \t]+\n")] private static partial Regex LineEnds();
    [GeneratedRegex(@"\n{3,}")] private static partial Regex EmptyLines();
}
