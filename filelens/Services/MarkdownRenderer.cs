using System.Text;
using System.Text.RegularExpressions;

namespace filelens.Services;

/// <summary>
/// Converts GitHub-flavoured Markdown into HTML for the WebView2-rendered
/// document preview. Deliberately self-contained: headings, emphasis, lists,
/// task lists, fenced and inline code, tables, blockquotes, rules, links,
/// images and autolinks are supported without a third-party parser.
/// </summary>
public static class MarkdownRenderer
{
    public static string ToHtml(string markdown, string title)
    {
        var body = Convert(markdown);
        var escapedTitle = System.Net.WebUtility.HtmlEncode(title);

        return $@"<!DOCTYPE html>
<html><head><meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1"">
<title>{escapedTitle}</title>
<style>
  :root {{
    --fg: #1f2328; --muted: #59636e; --bg: #ffffff;
    --card: #f6f8fa; --border: #d1d9e0; --link: #0969da; --code-bg: #eff1f3;
  }}
  @media (prefers-color-scheme: dark) {{
    :root {{
      --fg: #e6edf3; --muted: #9198a1; --bg: #0d1117;
      --card: #151b23; --border: #3d444d; --link: #4493f8; --code-bg: #262c36;
    }}
  }}
  * {{ box-sizing: border-box; }}
  html, body {{ margin:0; padding:0; background:var(--bg); }}
  body {{
    color: var(--fg);
    font: 15px/1.7 ""Segoe UI"", ""Microsoft YaHei UI"", system-ui, sans-serif;
    padding: 28px 32px 64px;
    max-width: 860px;
    margin: 0 auto;
    word-wrap: break-word;
  }}
  h1,h2,h3,h4,h5,h6 {{ line-height:1.3; margin:1.6em 0 .6em; font-weight:600; }}
  h1 {{ font-size:1.9em; border-bottom:1px solid var(--border); padding-bottom:.3em; }}
  h2 {{ font-size:1.5em; border-bottom:1px solid var(--border); padding-bottom:.25em; }}
  h3 {{ font-size:1.25em; }}
  h4 {{ font-size:1.05em; }}
  p, ul, ol, blockquote, table, pre {{ margin:0 0 1em; }}
  a {{ color:var(--link); text-decoration:none; }}
  a:hover {{ text-decoration:underline; }}
  code {{
    font-family: ""Cascadia Mono"", Consolas, monospace;
    font-size:.88em; background:var(--code-bg);
    padding:.18em .4em; border-radius:5px;
  }}
  pre {{
    background:var(--card); border:1px solid var(--border);
    border-radius:8px; padding:14px 16px; overflow-x:auto;
  }}
  pre code {{ background:none; padding:0; font-size:.86em; }}
  blockquote {{
    border-left:4px solid var(--border);
    color:var(--muted); padding:.2em 0 .2em 16px; margin-left:0;
  }}
  ul, ol {{ padding-left:1.7em; }}
  li {{ margin:.28em 0; }}
  li > input[type=checkbox] {{ margin-right:.5em; }}
  table {{ border-collapse:collapse; width:auto; display:block; overflow-x:auto; }}
  th, td {{ border:1px solid var(--border); padding:7px 13px; }}
  th {{ background:var(--card); font-weight:600; }}
  tr:nth-child(even) td {{ background:color-mix(in srgb, var(--card) 55%, transparent); }}
  hr {{ border:0; border-top:1px solid var(--border); margin:1.8em 0; }}
  img {{ max-width:100%; height:auto; border-radius:6px; }}
  .task {{ list-style:none; margin-left:-1.3em; }}
</style></head>
<body>{body}</body></html>";
    }

    private static string Convert(string markdown)
    {
        // Normalise line endings and expand tabs for stable parsing.
        var text = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
        var lines = text.Split('\n');

        var html = new StringBuilder();
        var paragraph = new List<string>();
        var listStack = new List<(bool Ordered, int Indent)>();
        bool inFence = false;
        string fenceLang = "";
        var fenceBody = new StringBuilder();
        var tableLines = new List<string>();
        var quoteLines = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            var joined = string.Join("\n", paragraph);
            html.Append("<p>").Append(Inline(joined, false)).Append("</p>\n");
            paragraph.Clear();
        }

        void CloseLists(int toIndent = -1)
        {
            while (listStack.Count > 0 && listStack[^1].Indent > toIndent)
            {
                html.Append(listStack[^1].Ordered ? "</ol>\n" : "</ul>\n");
                listStack.RemoveAt(listStack.Count - 1);
            }
        }

        void FlushTable()
        {
            if (tableLines.Count < 2) { tableLines.Clear(); return; }
            var rows = tableLines.Select(SplitRow).ToList();
            var align = rows[1].Select(a =>
                a.StartsWith(":") && a.EndsWith(":") ? "center"
                : a.EndsWith(":") ? "right"
                : a.StartsWith(":") ? "left" : "").ToList();
            if (rows[0].Count != align.Count) { tableLines.Clear(); return; }

            html.Append("<table>\n<thead><tr>");
            for (int i = 0; i < rows[0].Count; i++)
                html.Append($"<th{(align[i].Length > 0 ? $" style=\"text-align:{align[i]}\"" : "")}>")
                    .Append(Inline(rows[0][i], true)).Append("</th>");
            html.Append("</tr></thead>\n<tbody>\n");
            foreach (var row in rows.Skip(2))
            {
                html.Append("<tr>");
                for (int i = 0; i < rows[0].Count; i++)
                {
                    var cell = i < row.Count ? row[i] : "";
                    html.Append($"<td{(align[i].Length > 0 ? $" style=\"text-align:{align[i]}\"" : "")}>")
                        .Append(Inline(cell, true)).Append("</td>");
                }
                html.Append("</tr>\n");
            }
            html.Append("</tbody></table>\n");
            tableLines.Clear();
        }

        void FlushQuote()
        {
            if (quoteLines.Count == 0) return;
            var inner = Convert(string.Join("\n", quoteLines));
            html.Append("<blockquote>\n").Append(inner).Append("</blockquote>\n");
            quoteLines.Clear();
        }

        for (int idx = 0; idx < lines.Length; idx++)
        {
            var raw = lines[idx];
            var line = raw.TrimEnd();

            // Fenced code block boundaries (``` or ~~~).
            var fenceMatch = Regex.Match(line, @"^\s{0,3}(```+|~~~+)\s*([\w+-]*)");
            if (fenceMatch.Success)
            {
                if (!inFence)
                {
                    FlushParagraph(); FlushTable(); FlushQuote(); CloseLists();
                    inFence = true;
                    fenceLang = fenceMatch.Groups[2].Value;
                    fenceBody.Clear();
                }
                else
                {
                    inFence = false;
                    var cls = fenceLang.Length > 0 ? $" class=\"language-{fenceLang}\"" : "";
                    html.Append($"<pre><code{cls}>")
                        .Append(System.Net.WebUtility.HtmlEncode(fenceBody.ToString().TrimEnd('\n')))
                        .Append("</code></pre>\n");
                }
                continue;
            }
            if (inFence) { fenceBody.Append(raw).Append('\n'); continue; }

            // Blank line closes any open block.
            if (line.Trim().Length == 0)
            {
                FlushParagraph(); FlushTable(); FlushQuote(); CloseLists();
                continue;
            }

            // Setext heading underline for the previous paragraph line.
            if (paragraph.Count > 0 && Regex.IsMatch(line, @"^ {0,3}(=+|-{2,})\s*$") && tableLines.Count == 0)
            {
                var level = line.TrimStart()[0] == '=' ? 1 : 2;
                var content = string.Join(" ", paragraph);
                paragraph.Clear();
                html.Append($"<h{level}>{Inline(content.Trim(), false)}</h{level}>\n");
                continue;
            }

            // ATX headings.
            var atx = Regex.Match(line, @"^ {0,3}(#{1,6})\s+(.*?)\s*#*\s*$");
            if (atx.Success)
            {
                FlushParagraph(); FlushTable(); FlushQuote(); CloseLists();
                int level = atx.Groups[1].Length;
                html.Append($"<h{level}>{Inline(atx.Groups[2].Value, false)}</h{level}>\n");
                continue;
            }

            // Horizontal rule.
            if (Regex.IsMatch(line, @"^ {0,3}((\*\s*){3,}|(-\s*){3,}|(_\s*){3,})$"))
            {
                FlushParagraph(); FlushTable(); FlushQuote(); CloseLists();
                html.Append("<hr>\n");
                continue;
            }

            // Blockquote.
            var quote = Regex.Match(line, @"^\s{0,3}>\s?(.*)$");
            if (quote.Success)
            {
                FlushParagraph(); FlushTable(); CloseLists();
                quoteLines.Add(quote.Groups[1].Value);
                continue;
            }
            if (quoteLines.Count > 0) FlushQuote();

            // Table rows: a header row followed by a delimiter row.
            if (line.Contains('|'))
            {
                bool isDelimiter = Regex.IsMatch(line, @"^\s*\|?[\s:\-|]+\|?\s*$") && line.Contains('-');
                if (isDelimiter || tableLines.Count > 0)
                {
                    if (tableLines.Count == 0) { FlushParagraph(); CloseLists(); }
                    tableLines.Add(line);
                    continue;
                }
            }
            else if (tableLines.Count > 0) FlushTable();

            // List items.
            var listItem = Regex.Match(line, @"^(\s*)([-*+]|\d{1,9}[.)])\s+(.*)$");
            if (listItem.Success)
            {
                FlushParagraph(); FlushTable();
                int indent = listItem.Groups[1].Length;
                bool ordered = char.IsDigit(listItem.Groups[2].Value[0]);
                var content = listItem.Groups[3].Value;

                while (listStack.Count > 0 && indent < listStack[^1].Indent) CloseLists(indent);

                if (listStack.Count == 0 || indent > listStack[^1].Indent)
                {
                    html.Append(ordered ? "<ol>\n" : "<ul>\n");
                    listStack.Add((ordered, indent));
                }
                else if (listStack[^1].Ordered != ordered)
                {
                    CloseLists(indent);
                    html.Append(ordered ? "<ol>\n" : "<ul>\n");
                    listStack.Add((ordered, indent));
                }

                // Task list checkboxes.
                var task = Regex.Match(content, @"^\[([ xX])\]\s+(.*)$");
                if (task.Success)
                {
                    bool done = task.Groups[1].Value != " ";
                    html.Append("<li class=\"task\"><input type=\"checkbox\" disabled")
                        .Append(done ? " checked" : "")
                        .Append('>').Append(Inline(task.Groups[2].Value, true)).Append("</li>\n");
                }
                else
                {
                    html.Append("<li>").Append(Inline(content, true)).Append("</li>\n");
                }
                continue;
            }

            if (listStack.Count > 0 && !line.StartsWith("  "))
            {
                // Continuation text of the previous list item.
                if (line.Trim().Length > 0 && !Regex.IsMatch(line, @"^\s{2,}"))
                    CloseLists();
            }

            paragraph.Add(line.Trim());
        }

        if (inFence)
        {
            var cls = fenceLang.Length > 0 ? $" class=\"language-{fenceLang}\"" : "";
            html.Append($"<pre><code{cls}>")
                .Append(System.Net.WebUtility.HtmlEncode(fenceBody.ToString().TrimEnd('\n')))
                .Append("</code></pre>\n");
        }
        FlushParagraph(); FlushTable(); FlushQuote(); CloseLists();

        return html.ToString();
    }

    private static List<string> SplitRow(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|')) trimmed = trimmed[..^1];
        return trimmed.Split('|').Select(c => c.Trim()).ToList();
    }

    /// <summary>Applies inline formatting (also used for table cells).</summary>
    private static string Inline(string text, bool inTableCell)
    {
        var sb = new StringBuilder();
        int i = 0;

        while (i < text.Length)
        {
            char c = text[i];

            // Inline code spans win over all other inline syntax.
            if (c == '`')
            {
                int run = 0;
                while (i + run < text.Length && text[i + run] == '`') run++;
                var ticks = new string('`', run);
                int close = text.IndexOf(ticks, i + run, StringComparison.Ordinal);
                if (close > 0)
                {
                    var code = text.Substring(i + run, close - i - run).Trim();
                    sb.Append("<code>").Append(System.Net.WebUtility.HtmlEncode(code)).Append("</code>");
                    i = close + run;
                    continue;
                }
                sb.Append(ticks);
                i += run;
                continue;
            }

            // Backslash escapes.
            if (c == '\\' && i + 1 < text.Length && "\\`*_{}[]()#+-.!|~<>".Contains(text[i + 1]))
            {
                sb.Append(System.Net.WebUtility.HtmlEncode(text[i + 1].ToString()));
                i += 2;
                continue;
            }

            // Images: ![alt](src)
            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[')
            {
                var m = Regex.Match(text[i..], @"^!\[([^\]]*)\]\(([^)\s]+)(?:\s+""([^""]*)"")?\)");
                if (m.Success)
                {
                    var alt = System.Net.WebUtility.HtmlEncode(m.Groups[1].Value);
                    var src = m.Groups[2].Value;
                    var titleAttr = m.Groups[3].Success
                        ? $" title=\"{System.Net.WebUtility.HtmlEncode(m.Groups[3].Value)}\"" : "";
                    sb.Append($"<img src=\"{System.Net.WebUtility.HtmlEncode(src)}\" alt=\"{alt}\"{titleAttr}>");
                    i += m.Length;
                    continue;
                }
            }

            // Links: [text](url)
            if (c == '[')
            {
                var m = Regex.Match(text[i..], @"^\[([^\]]*)\]\(([^)\s]+)(?:\s+""([^""]*)"")?\)");
                if (m.Success)
                {
                    var label = Inline(m.Groups[1].Value, inTableCell);
                    var href = System.Net.WebUtility.HtmlEncode(m.Groups[2].Value);
                    var titleAttr = m.Groups[3].Success
                        ? $" title=\"{System.Net.WebUtility.HtmlEncode(m.Groups[3].Value)}\"" : "";
                    sb.Append($"<a href=\"{href}\"{titleAttr}>{label}</a>");
                    i += m.Length;
                    continue;
                }
            }

            // Autolinks: <https://...>
            if (c == '<')
            {
                var m = Regex.Match(text[i..], @"^<(https?://[^>\s]+)>");
                if (m.Success)
                {
                    var url = System.Net.WebUtility.HtmlEncode(m.Groups[1].Value);
                    sb.Append($"<a href=\"{url}\">{url}</a>");
                    i += m.Length;
                    continue;
                }
            }

            // Bold / italic delimiters.
            if (c is '*' or '_')
            {
                char d = c;
                bool doubleDelim = i + 1 < text.Length && text[i + 1] == d;
                var marker = doubleDelim ? new string(d, 2) : d.ToString();
                if (!inTableCell || d == '*')
                {
                    int close = text.IndexOf(marker, i + marker.Length, StringComparison.Ordinal);
                    if (close > i + marker.Length)
                    {
                        var inner = text.Substring(i + marker.Length, close - i - marker.Length);
                        var tag = doubleDelim ? "strong" : "em";
                        sb.Append($"<{tag}>").Append(Inline(inner, inTableCell)).Append($"</{tag}>");
                        i = close + marker.Length;
                        continue;
                    }
                }
            }

            // Strikethrough.
            if (c == '~' && i + 1 < text.Length && text[i + 1] == '~')
            {
                int close = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    var inner = text.Substring(i + 2, close - i - 2);
                    sb.Append("<del>").Append(Inline(inner, inTableCell)).Append("</del>");
                    i = close + 2;
                    continue;
                }
            }

            // Hard line break: two trailing spaces already handled by newline.
            if (c == '\n')
            {
                sb.Append("<br>");
                i++;
                continue;
            }

            sb.Append(System.Net.WebUtility.HtmlEncode(c.ToString()));
            i++;
        }

        return sb.ToString();
    }
}