using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using PrTooling.Cli.Authoring;

namespace PrTooling.Cli.Stories;

/// <summary>
/// A small, dependency-free Markdown subset for PR bodies, rationales and reasons: ATX headings, paragraphs,
/// bullet and numbered lists, block quotes, fenced code, rules, and inline code, bold, italic and
/// <c>https</c> links. Everything is cleaned and HTML-encoded before any markup is added, so raw HTML in the
/// input is shown as text and can never become an element. Anything outside the subset (tables, nested lists,
/// images, reference links) shows as plain text. Pure.
/// </summary>
internal static partial class MarkdownLite
{
    public static string Render(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        string[] lines = ShowCommand.Clean(markdown).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? list = null;
        bool quote = false;

        void FlushParagraph()
        {
            if (paragraph.Count > 0)
            {
                html.Append("<p>").Append(Inline(string.Join("\n", paragraph))).Append("</p>");
                paragraph.Clear();
            }
        }

        void CloseList()
        {
            if (list is not null)
            {
                html.Append("</").Append(list).Append('>');
                list = null;
            }
        }

        void CloseQuote()
        {
            if (quote)
            {
                html.Append("</blockquote>");
                quote = false;
            }
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.TrimStart();

            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                FlushParagraph();
                CloseList();
                CloseQuote();
                string fence = trimmed[..3];
                var code = new StringBuilder();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith(fence, StringComparison.Ordinal); i++)
                {
                    code.Append(lines[i]).Append('\n');
                }

                html.Append("<pre class=\"code\">").Append(WebUtility.HtmlEncode(code.ToString())).Append("</pre>");
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                FlushParagraph();
                CloseList();
                CloseQuote();
                continue;
            }

            Match heading = HeadingPattern().Match(line);
            if (heading.Success)
            {
                FlushParagraph();
                CloseList();
                CloseQuote();
                int level = Math.Min(heading.Groups[1].Length + 2, 6);
                html.Append(System.Globalization.CultureInfo.InvariantCulture, $"<h{level} class=\"md\">{Inline(heading.Groups[2].Value)}</h{level}>");
                continue;
            }

            if (RulePattern().IsMatch(line))
            {
                FlushParagraph();
                CloseList();
                CloseQuote();
                html.Append("<hr>");
                continue;
            }

            Match item = ListPattern().Match(line);
            if (item.Success)
            {
                FlushParagraph();
                CloseQuote();
                string kind = char.IsDigit(item.Groups[2].Value[0]) ? "ol" : "ul";
                if (list != kind)
                {
                    CloseList();
                    html.Append('<').Append(kind).Append('>');
                    list = kind;
                }

                html.Append("<li>").Append(Inline(item.Groups[3].Value)).Append("</li>");
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                CloseList();
                if (!quote)
                {
                    html.Append("<blockquote>");
                    quote = true;
                }

                html.Append(Inline(trimmed.TrimStart('>').TrimStart())).Append("<br>");
                continue;
            }

            CloseList();
            CloseQuote();
            paragraph.Add(line.Trim());
        }

        FlushParagraph();
        CloseList();
        CloseQuote();
        return html.ToString();
    }

    private static string Inline(string text)
    {
        // Code spans first, so nothing inside them is touched; they come back as placeholders.
        var spans = new List<string>();
        string withoutCode = CodeSpanPattern().Replace(text, m =>
        {
            spans.Add("<code>" + WebUtility.HtmlEncode(m.Groups[1].Value) + "</code>");
            return "\u0001" + (spans.Count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\u0002";
        });

        string encoded = WebUtility.HtmlEncode(withoutCode);
        encoded = LinkPattern().Replace(encoded, m => $"<a href=\"{m.Groups[2].Value}\" rel=\"noreferrer noopener\">{m.Groups[1].Value}</a>");
        encoded = BoldPattern().Replace(encoded, "<strong>$1</strong>");
        encoded = ItalicPattern().Replace(encoded, "$1<em>$2</em>");
        encoded = encoded.Replace("\n", "<br>", StringComparison.Ordinal);
        return PlaceholderPattern().Replace(encoded, m => spans[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)]);
    }

    [GeneratedRegex(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$")]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$")]
    private static partial Regex RulePattern();

    [GeneratedRegex(@"^(\s{0,3})([-*+]|\d{1,9}[.)])\s+(.*)$")]
    private static partial Regex ListPattern();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex CodeSpanPattern();

    // Input is already HTML-encoded, so a URL cannot contain a raw quote or angle bracket.
    [GeneratedRegex(@"\[([^\]\n]+)\]\((https://[^\s()""<>]+)\)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"\*\*(?=\S)(.+?)(?<=\S)\*\*")]
    private static partial Regex BoldPattern();

    [GeneratedRegex(@"(^|[^\w*])\*(?=\S)([^*\n]+?)(?<=\S)\*(?!\w)")]
    private static partial Regex ItalicPattern();

    [GeneratedRegex("\u0001(\\d+)\u0002")]
    private static partial Regex PlaceholderPattern();
}
