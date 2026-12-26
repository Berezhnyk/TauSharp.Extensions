using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace TauSharp.Extensions.WebAccess.Pages;

/// <summary>
/// Writes HTML as Markdown for a model. It never leaves HTML in the text and does not escape characters, because nobody turns the
/// result back into a page. Tables that only arrange a page become plain lines.
/// </summary>
static partial class MarkdownWriter
{
    static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "body", "center", "dd", "details", "dialog", "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form",
        "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "legend", "li", "main", "nav", "ol", "p", "pre", "search", "section", "summary", "table", "ul",
    };

    public static string Write(IElement root) => string.Join("\n\n", Blocks(root));

    static bool IsBlock(INode node) => node is IElement e && (BlockTags.Contains(e.LocalName) || e.LocalName != "a" && e.Children.Any(IsBlock));

    /// <summary>The paragraphs, lists and other blocks in an element.</summary>
    static List<string> Blocks(INode parent)
    {
        List<string> blocks = [];
        var line = new StringBuilder();
        void Flush()
        {
            var text = line.ToString().Trim();
            if (text.Length > 0) blocks.Add(text);
            line.Clear();
        }
        foreach (var node in parent.ChildNodes)
        {
            if (!IsBlock(node)) { Inline(node, line); continue; }
            Flush();
            blocks.AddRange(Block((IElement)node));
        }
        Flush();
        return blocks;
    }

    static IEnumerable<string> Block(IElement e)
    {
        switch (e.LocalName)
        {
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                return OneLine(e) is { Length: > 0 } heading ? [new string('#', e.LocalName[1] - '0') + " " + heading] : [];
            case "dt":
                return OneLine(e) is { Length: > 0 } term ? [$"**{term}**"] : [];
            case "hr": return ["---"];
            case "pre": return Code(e);
            case "ul" or "ol": return List(e);
            case "blockquote": return Blocks(e) is { Count: > 0 } quote ? ["> " + string.Join("\n\n", quote).Replace("\n", "\n> ")] : [];
            case "table": return Table((IHtmlTableElement)e);
            default: return Blocks(e);
        }
    }

    static IEnumerable<string> Code(IElement pre)
    {
        var text = pre.TextContent.ReplaceLineEndings("\n").Trim('\n').TrimEnd();
        if (text.Trim().Length == 0) return [];
        var language = new[] { pre.QuerySelector("code"), pre, pre.ParentElement }.Select(e => Language().Match(e?.ClassName ?? "")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        var fence = new string('`', Math.Max(3, Ticks().Matches(text).Select(m => m.Length + 1).DefaultIfEmpty().Max()));
        return [$"{fence}{language}\n{text}\n{fence}"];
    }

    static IEnumerable<string> List(IElement list)
    {
        List<string> items = [];
        var number = list is IHtmlOrderedListElement ordered ? ordered.Start : 0;
        foreach (var child in list.Children)
        {
            var marker = list.LocalName == "ol" ? $"{number++}. " : "- ";
            var text = string.Join("\n", child.LocalName is "li" ? Blocks(child) : Block(child));
            if (text.Length > 0) items.Add(marker + text.Replace("\n", "\n" + new string(' ', marker.Length)));
        }
        return items.Count > 0 ? [string.Join("\n", items)] : [];
    }

    static IEnumerable<string> Table(IHtmlTableElement table)
    {
        List<string> blocks = [];
        if (table.Caption is { } caption && OneLine(caption) is { Length: > 0 } title) blocks.Add(title);
        var rows = table.Rows.ToList();
        if (table.GetAttribute("role") is "presentation" or "none" || rows.All(r => r.Cells.Length < 2) || table.ParentElement?.Closest("td") is not null && table.QuerySelector("th") is null || table.QuerySelector("table, pre, h1, h2, h3") is not null)
        {
            // Rows of plain text stay together, as in a list of headlines.
            var lines = new List<string>();
            foreach (var cells in rows.Select(r => r.Cells.Select(Blocks).Where(c => c.Count > 0).ToList()))
                if (cells.All(c => c.Count == 1 && !c[0].Contains('\n'))) { if (cells.Count > 0) lines.Add(string.Join(' ', cells.Select(c => c[0]))); }
                else
                {
                    if (lines.Count > 0) blocks.Add(string.Join('\n', lines));
                    lines.Clear();
                    blocks.AddRange(cells.SelectMany(c => c));
                }
            if (lines.Count > 0) blocks.Add(string.Join('\n', lines));
            return blocks;
        }

        // A cell that spans rows is repeated in each of them, so that every line can be understood alone.
        List<List<string>> grid = [];
        Dictionary<int, (string Text, int Rows)> spanning = [];
        foreach (var row in rows)
        {
            List<string> cells = [];
            void FillSpans()
            {
                while (spanning.TryGetValue(cells.Count, out var s))
                {
                    if (s.Rows > 1) spanning[cells.Count] = (s.Text, s.Rows - 1); else spanning.Remove(cells.Count);
                    cells.Add(s.Text);
                }
            }
            foreach (var cell in row.Cells)
            {
                FillSpans();
                var text = OneLine(cell).Replace("|", "\\|");
                for (var i = 0; i < Math.Clamp(cell.ColumnSpan, 1, 50); i++)
                {
                    var part = i == 0 ? text : "";
                    if (cell.RowSpan > 1) spanning[cells.Count] = (part, Math.Min(cell.RowSpan, 1000) - 1);
                    cells.Add(part);
                }
            }
            FillSpans();
            if (cells.Any(c => c.Length > 0)) grid.Add(cells);
        }
        if (grid.Count == 0) return blocks;
        var width = grid.Max(r => r.Count);
        var written = grid.Select(r => "| " + string.Join(" | ", r.Concat(Enumerable.Repeat("", width - r.Count))) + " |").ToList();
        written.Insert(1, "|" + string.Concat(Enumerable.Repeat(" --- |", width)));
        blocks.Add(string.Join('\n', written));
        return blocks;
    }

    /// <summary>Everything in an element on one line.</summary>
    static string OneLine(IElement e) => Spaces().Replace(string.Join(' ', Blocks(e).Select(b => b.TrimStart('#'))), " ").Trim();

    static void Inline(INode node, StringBuilder to)
    {
        if (node is IText text) { Append(to, Spaces().Replace(text.Data, " ")); return; }
        if (node is not IElement e) return;
        switch (e.LocalName)
        {
            case "br": TrimEnd(to); to.Append('\n'); break;
            case "wbr": break;
            case "b" or "strong": Around(e, "**", to); break;
            case "i" or "em": Around(e, "*", to); break;
            case "del" or "s": Around(e, "~~", to); break;
            case "code" or "kbd" or "samp" or "tt":
                var code = Spaces().Replace(e.TextContent, " ").Trim();
                if (code.Length > 0) Append(to, code.Contains('`') ? $"`` {code} ``" : $"`{code}`");
                break;
            case "a" when e.GetAttribute("href") is { Length: > 0 } href:
                // A link around headings and paragraphs is written on one line.
                if (OneLine(e) is { Length: > 0 } label) Append(to, label == href ? href : $"[{label}]({href})");
                break;
            case "math":
                var formula = e.QuerySelector("annotation[encoding='application/x-tex']")?.TextContent ?? e.TextContent;
                if (Spaces().Replace(formula, " ").Trim() is { Length: > 0 } f) Append(to, $"${f}$");
                break;
            default:
                foreach (var child in e.ChildNodes) Inline(child, to);
                break;
        }
    }

    static void Around(IElement e, string mark, StringBuilder to)
    {
        var inner = new StringBuilder();
        foreach (var child in e.ChildNodes) Inline(child, inner);
        var text = inner.ToString();
        if (text.Trim() is not { Length: > 0 } words) { Append(to, text); return; }
        if (char.IsWhiteSpace(text[0])) Append(to, " ");
        to.Append(mark).Append(words).Append(mark);
        if (char.IsWhiteSpace(text[^1])) to.Append(' ');
    }

    /// <summary>Adds text without a second space in a row.</summary>
    static void Append(StringBuilder to, string text) => to.Append(to.Length > 0 && char.IsWhiteSpace(to[^1]) ? text.AsSpan().TrimStart(' ') : text);

    static void TrimEnd(StringBuilder text) { while (text.Length > 0 && text[^1] == ' ') text.Length--; }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex("`+")] private static partial Regex Ticks();
    [GeneratedRegex(@"(?:^|\s)(?:language|lang|highlight-source|brush:)[-\s]*([\w+#]+)")] private static partial Regex Language();
}
