using TauSharp.Extensions.WebAccess.Search;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace TauSharp.Extensions.WebAccess.Pages;

static class Pdf
{
    public static Page Read(Uri url, byte[] bytes, CancellationToken ct)
    {
        try
        {
            using var document = PdfDocument.Open(bytes);
            List<string> pages = [];
            foreach (var page in document.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                var text = ContentOrderTextExtractor.GetText(page).ReplaceLineEndings("\n").Trim();
                if (text.Length > 0) pages.Add($"[Page {page.Number}]\n{text}");
            }
            if (pages.Count == 0) throw new WebAccessException($"{url} is a PDF without text, probably a scan.");
            return new(url.AbsoluteUri, string.IsNullOrWhiteSpace(document.Information.Title) ? null : document.Information.Title.Trim(), string.Join("\n\n", pages));
        }
        catch (Exception e) when (e is not (WebAccessException or OperationCanceledException)) { throw new WebAccessException($"{url} is a PDF that cannot be read: {e.Message}", e); }
    }
}
