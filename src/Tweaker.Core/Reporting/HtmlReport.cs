using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Tweaker.Core.Model;

namespace Tweaker.Core.Reporting;

/// <summary>
/// A self-contained HTML page (no scripts, no external CSS/fonts, no network) built from the Markdown report,
/// so both formats always say the same thing. Only the Markdown subset MarkdownReport emits is supported.
/// </summary>
public static partial class HtmlReport
{
    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex UnescapedPipe();

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"^\[(STOP|CRITICAL|WARNING|INFO)\]\s*")]
    private static partial Regex SeverityTag();

    [GeneratedRegex(@"^(https?://\S+)$")]
    private static partial Regex BareUrl();

    [GeneratedRegex(@"^\d+\.\s")]
    private static partial Regex OrderedItem();

    public static string Render(SystemInventory inv, HealthReport health, IReadOnlyList<Tweaker.Core.Tweaks.ChangeRecord>? changes = null) =>
        FromMarkdown(MarkdownReport.Render(inv, health, changes));

    public static string FromMarkdown(string markdown)
    {
        var body = new StringBuilder();
        var lines = markdown.Replace("\r", "").Split('\n');
        string? openList = null;
        var inQuote = false;

        void CloseBlocks()
        {
            if (openList is not null) { body.Append("</").Append(openList).Append(">\n"); openList = null; }
            if (inQuote) { body.Append("</div>\n"); inQuote = false; }
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            if (line.StartsWith("| ", StringComparison.Ordinal))
            {
                CloseBlocks();
                var rows = new List<string>();
                while (i < lines.Length && lines[i].StartsWith('|')) rows.Add(lines[i++]);
                i--;
                RenderTable(body, rows);
                continue;
            }

            if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                if (openList is not null) { body.Append("</").Append(openList).Append(">\n"); openList = null; }
                if (!inQuote) { body.Append("<div class=\"gate\" role=\"alert\">\n"); inQuote = true; }
                body.Append("<p>").Append(Inline(line[2..])).Append("</p>\n");
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal) || OrderedItem().IsMatch(line))
            {
                var kind = line.StartsWith("- ", StringComparison.Ordinal) ? "ul" : "ol";
                if (inQuote) { body.Append("</div>\n"); inQuote = false; }
                if (openList != kind)
                {
                    if (openList is not null) body.Append("</").Append(openList).Append(">\n");
                    body.Append('<').Append(kind).Append(">\n");
                    openList = kind;
                }
                var text = kind == "ul" ? line[2..] : line[(line.IndexOf(". ", StringComparison.Ordinal) + 2)..];
                body.Append("<li>").Append(Inline(text)).Append("</li>\n");
                continue;
            }

            CloseBlocks();
            if (line.Length == 0) continue;

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                var title = line[4..];
                var tag = SeverityTag().Match(title);
                if (tag.Success)
                {
                    var sev = tag.Groups[1].Value;
                    body.Append("<h3><span class=\"sev sev-").Append(sev.ToLowerInvariant()).Append("\">").Append(sev)
                        .Append("</span> ").Append(Inline(title[tag.Length..])).Append("</h3>\n");
                }
                else body.Append("<h3>").Append(Inline(title)).Append("</h3>\n");
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal)) body.Append("<h2>").Append(Inline(line[3..])).Append("</h2>\n");
            else if (line.StartsWith("# ", StringComparison.Ordinal)) body.Append("<h1>").Append(Inline(line[2..])).Append("</h1>\n");
            else body.Append("<p>").Append(Inline(line)).Append("</p>\n");
        }
        CloseBlocks();

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <title>Port of Tweaks Util — system health report</title>
            <style>
            :root { color-scheme: light dark; --fg:#1b1b1f; --bg:#ffffff; --muted:#5c5f66; --line:#d9dbe0; --panel:#f5f6f8;
                    --stop:#b3261e; --crit:#c2410c; --warn:#a16207; --info:#2563eb; }
            @media (prefers-color-scheme: dark) { :root { --fg:#e6e6ea; --bg:#16171a; --muted:#a0a3ab; --line:#33353b; --panel:#1f2125;
                    --stop:#f2766d; --crit:#fb923c; --warn:#facc15; --info:#7aa7ff; } }
            body { font: 15px/1.5 "Segoe UI", system-ui, sans-serif; color: var(--fg); background: var(--bg); max-width: 1000px; margin: 2rem auto; padding: 0 1.25rem; }
            h1 { font-size: 1.6rem; margin-bottom: .25rem; } h2 { margin-top: 2rem; border-bottom: 1px solid var(--line); padding-bottom: .25rem; }
            h3 { font-size: 1.05rem; margin: 1.5rem 0 .4rem; }
            .gate { border: 2px solid var(--stop); background: var(--panel); border-radius: 8px; padding: .5rem 1rem; margin: 1rem 0; }
            .gate p:first-child { color: var(--stop); font-size: 1.1rem; }
            .sev { display: inline-block; font-size: .72rem; font-weight: 700; letter-spacing: .04em; padding: .1rem .45rem; border-radius: 4px; border: 1px solid currentColor; vertical-align: middle; }
            .sev-stop { color: var(--stop); } .sev-critical { color: var(--crit); } .sev-warning { color: var(--warn); } .sev-info { color: var(--info); }
            table { border-collapse: collapse; width: 100%; margin: .5rem 0 1rem; font-size: .9rem; }
            th, td { border: 1px solid var(--line); padding: .35rem .55rem; text-align: left; vertical-align: top; overflow-wrap: anywhere; }
            th { background: var(--panel); }
            code { font-family: Consolas, monospace; }
            a { color: var(--info); }
            p, li { max-width: 75ch; }
            </style>
            </head>
            <body>
            {{body}}</body>
            </html>
            """;
    }

    private static void RenderTable(StringBuilder sb, List<string> rows)
    {
        sb.Append("<table>\n");
        var header = true;
        foreach (var row in rows)
        {
            var trimmed = row.Trim();
            if (trimmed.StartsWith("|---", StringComparison.Ordinal)) continue;
            var cells = UnescapedPipe().Split(trimmed.Trim('|'));
            sb.Append("<tr>");
            foreach (var c in cells)
            {
                var tag = header ? "th" : "td";
                sb.Append('<').Append(tag).Append('>').Append(Inline(c.Trim().Replace("\\|", "|"))).Append("</").Append(tag).Append('>');
            }
            sb.Append("</tr>\n");
            header = false;
        }
        sb.Append("</table>\n");
    }

    /// <summary>Escape everything, then re-enable only the markup the Markdown report produces.</summary>
    private static string Inline(string text)
    {
        if (BareUrl().Match(text.Trim()) is { Success: true } url)
        {
            var u = WebUtility.HtmlEncode(url.Groups[1].Value);
            return $"<a href=\"{u}\" rel=\"noopener noreferrer\">{u}</a>";
        }
        var s = WebUtility.HtmlEncode(text).Replace("&lt;br&gt;", "<br>");
        s = Bold().Replace(s, "<strong>$1</strong>");
        return s.Replace("\n", "<br>");
    }
}
