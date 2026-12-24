using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Authoring;

namespace PrTooling.Cli.Stories;

/// <summary>
/// Builds the one-file review page for a PrStory: the story view (groups in order, each change as its hunk)
/// and the plain files view of the same diff, toggled with CSS only. There is no script: the toggle, the
/// collapsing and the navigation are radio buttons, details elements and anchors, and the page's
/// Content-Security-Policy forbids script, network and every other resource. Every piece of text from the
/// story, the PR and the diff is HTML-encoded, and control and bidirectional-override characters are
/// replaced first. Pure: it reads nothing and writes nothing.
/// </summary>
internal static class StoryHtml
{
    private const string ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";

    public static string Build(
        JsonNode story,
        IReadOnlyList<HunkInfo> units,
        string[] lines,
        string prTitle,
        string? prBody,
        IReadOnlyList<ShowCommand.CommitView> commits)
    {
        JsonNode prRef = story["prRef"]!;
        string reference = $"{Text(prRef["owner"])}/{Text(prRef["repo"])}#{prRef["number"]!.GetValue<int>().ToString(CultureInfo.InvariantCulture)}";
        JsonNode producer = story["producer"]!;

        var unitIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < units.Count; i++)
        {
            unitIndex[units[i].Id] = i;
        }

        var changes = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (JsonNode? c in story["changes"]!.AsArray())
        {
            changes[c!["id"]!.GetValue<string>()] = c;
        }

        List<JsonNode> groups = [.. story["groups"]!.AsArray().Select(g => g!)];
        var indexOf = new Dictionary<JsonNode, int>();
        for (int i = 0; i < groups.Count; i++)
        {
            indexOf[groups[i]] = i;
        }

        ILookup<string?, JsonNode> children = groups.ToLookup(g => g["parentId"]?.GetValue<string>(), StringComparer.Ordinal);

        int Count(JsonNode g) => g["changeIds"]!.AsArray().Count + children[g["id"]!.GetValue<string>()].Sum(Count);

        var main = new StringBuilder();
        var storyRail = new StringBuilder();
        int s = 0;
        var usedPerUnit = new Dictionary<int, int>();

        void Walk(string? parentId, int depth)
        {
            foreach (JsonNode g in children[parentId].OrderBy(x => x["order"]!.GetValue<int>()))
            {
                int gi = indexOf[g];
                int level = Math.Min(depth, 3) + 2;
                string? why = g["rationale"]?.GetValue<string>() ?? g["summary"]?.GetValue<string>();
                main.Append(CultureInfo.InvariantCulture, $"<section class=\"item gh\" id=\"g{gi}\" style=\"--s:{s++}\"><h{level}>{Esc(g["title"]!.GetValue<string>())}</h{level}>");
                if (!string.IsNullOrWhiteSpace(why))
                {
                    main.Append(CultureInfo.InvariantCulture, $"<p class=\"why\">{Esc(why)}</p>");
                }

                main.Append("</section>\n");

                storyRail.Append(CultureInfo.InvariantCulture, $"<li><a href=\"#g{gi}\">{Esc(g["title"]!.GetValue<string>())}</a> <span class=\"n\">{Count(g).ToString(CultureInfo.InvariantCulture)}</span>");
                bool hasChildren = children[g["id"]!.GetValue<string>()].Any();
                if (hasChildren)
                {
                    storyRail.Append("<ul>");
                }

                foreach (JsonNode? idNode in g["changeIds"]!.AsArray())
                {
                    JsonNode change = changes[idNode!.GetValue<string>()];
                    string hunkRef = change["hunkRef"]!.GetValue<string>();
                    if (!unitIndex.TryGetValue(hunkRef, out int ui))
                    {
                        continue;
                    }

                    int k = usedPerUnit.GetValueOrDefault(ui);
                    usedPerUnit[ui] = k + 1;
                    main.Append(Card(change, units[ui], lines, s++, (ui * 1000) + 1 + k));
                }

                Walk(g["id"]!.GetValue<string>(), depth + 1);
                if (hasChildren)
                {
                    storyRail.Append("</ul>");
                }

                storyRail.Append("</li>");
            }
        }

        Walk(null, 0);

        // Files view: a header before the first unit of each file, in diff order.
        var fileRail = new StringBuilder();
        string? currentFile = null;
        int fileNo = 0;
        for (int i = 0; i < units.Count; i++)
        {
            HunkInfo u = units[i];
            if (!string.Equals(u.FileId, currentFile, StringComparison.Ordinal))
            {
                currentFile = u.FileId;
                fileNo++;
                string shown = u.Kind == "rename" && u.OldPath != u.NewPath ? $"{u.OldPath} → {u.NewPath}" : u.Path;
                int hunkCount = units.Count(x => x.FileId == u.FileId);
                main.Append(CultureInfo.InvariantCulture, $"<div class=\"item fh\" id=\"f{fileNo}\" style=\"--f:{i * 1000}\"><span class=\"path\">{Esc(shown)}</span> <span class=\"badge\">{Esc(u.Kind)}</span></div>\n");
                fileRail.Append(CultureInfo.InvariantCulture, $"<li><a href=\"#f{fileNo}\">{Esc(shown)}</a> <span class=\"n\">{hunkCount.ToString(CultureInfo.InvariantCulture)}</span></li>");
            }
        }

        var page = new StringBuilder();
        page.Append("<!doctype html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">\n");
        page.Append(CultureInfo.InvariantCulture, $"<meta http-equiv=\"Content-Security-Policy\" content=\"{ContentSecurityPolicy}\">\n");
        page.Append("<meta name=\"referrer\" content=\"no-referrer\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">\n");
        page.Append(CultureInfo.InvariantCulture, $"<title>{Esc(reference)}: story</title>\n<style>{Css}</style></head>\n<body>\n");
        page.Append("<input type=\"radio\" name=\"view\" id=\"v-story\" class=\"sr\" checked><input type=\"radio\" name=\"view\" id=\"v-files\" class=\"sr\">\n");
        page.Append("<header><div class=\"top\"><div><h1>").Append(Esc(prTitle)).Append("</h1><div class=\"meta\">")
            .Append(Esc(reference)).Append(" · ")
            .Append(Esc(Text(producer["kind"]))).Append(' ').Append(Esc(Text(producer["model"]))).Append(' ').Append(Esc(Text(producer["promptVersion"])))
            .Append(" · ").Append(groups.Count.ToString(CultureInfo.InvariantCulture)).Append(" groups, ")
            .Append(changes.Count.ToString(CultureInfo.InvariantCulture)).Append(" changes, ")
            .Append(units.Count.ToString(CultureInfo.InvariantCulture)).Append(" units</div></div>\n");
        page.Append("<div class=\"toggle\"><label for=\"v-story\">Story</label><label for=\"v-files\">Files</label></div></div>\n");
        page.Append("<div class=\"warn\">Contains source code from the snapshot. A local file: keep it local.</div>\n");
        page.Append("<details class=\"pr\"><summary>PR description and commits before the first review</summary>");
        page.Append("<pre class=\"prose\">").Append(Esc(string.IsNullOrWhiteSpace(prBody) ? "(no description)" : prBody)).Append("</pre>");
        foreach (ShowCommand.CommitView c in commits)
        {
            page.Append("<div class=\"commit\"><code>").Append(Esc(c.Sha.Length >= 7 ? c.Sha[..7] : c.Sha)).Append("</code><pre class=\"prose\">").Append(Esc(c.Message)).Append("</pre></div>");
        }

        page.Append("</details></header>\n<div class=\"layout\">\n");
        page.Append("<nav class=\"rail rail-story\"><ul>").Append(storyRail).Append("</ul></nav>\n");
        page.Append("<nav class=\"rail rail-files\"><ul>").Append(fileRail).Append("</ul></nav>\n");
        page.Append("<main>\n").Append(main).Append("</main>\n</div>\n</body></html>\n");
        return page.ToString();
    }

    private static string Card(JsonNode change, HunkInfo unit, string[] lines, int s, int f)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<details open class=\"item card\" style=\"--s:{s};--f:{f}\"><summary>");
        string shown = unit.Kind == "rename" && unit.OldPath != unit.NewPath ? $"{unit.OldPath} → {unit.NewPath}" : unit.Path;
        sb.Append("<span class=\"path\">").Append(Esc(shown)).Append("</span> <span class=\"badge\">").Append(Esc(unit.Kind)).Append("</span>");
        if (unit.Unit == "hunk")
        {
            sb.Append(" <span class=\"rng\">").Append(Esc(HunkCatalog.Range(unit.Old, '-') + " " + HunkCatalog.Range(unit.New, '+'))).Append("</span>")
              .Append(" <span class=\"cnt\"><b class=\"p\">+").Append(unit.Added.ToString(CultureInfo.InvariantCulture)).Append("</b> <b class=\"m\">-").Append(unit.Removed.ToString(CultureInfo.InvariantCulture)).Append("</b></span>");
        }

        foreach (JsonNode? tag in change["tags"]?.AsArray() ?? [])
        {
            sb.Append(" <span class=\"tag\">").Append(Esc(Text(tag))).Append("</span>");
        }

        sb.Append("</summary>");
        string? reason = change["reason"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(reason))
        {
            sb.Append("<p class=\"reason\">").Append(Esc(reason)).Append("</p>");
        }

        if (change["selection"] is JsonArray selection && selection.Count > 0)
        {
            string parts = string.Join(", ", selection.Select(r => $"{Text(r!["side"])} {Text(r["startLine"])}–{Text(r["endLine"])}"));
            sb.Append("<p class=\"reason\">Part of this hunk: ").Append(Esc(parts)).Append("</p>");
        }

        sb.Append("<pre class=\"diff\">");
        bool hunk = unit.Unit == "hunk";
        foreach (string raw in HunkCatalog.Text(unit, lines).Split('\n'))
        {
            string line = raw.EndsWith('\r') ? raw[..^1] : raw;
            string cls = !hunk ? "m" : line.StartsWith("@@", StringComparison.Ordinal) ? "h" : line.StartsWith('+') ? "a" : line.StartsWith('-') ? "d" : "c";
            sb.Append("<span class=\"l ").Append(cls).Append("\">").Append(Esc(line)).Append("</span>\n");
        }

        sb.Append("</pre></details>\n");
        return sb.ToString();
    }

    private static string Text(JsonNode? node) => node?.ToString() ?? string.Empty;

    private static string Esc(string text) => WebUtility.HtmlEncode(ShowCommand.Clean(text));

    private const string Css = """
:root{color-scheme:light dark;--bg:#fff;--fg:#1f2328;--mut:#656d76;--line:#d0d7de;--rail:#f6f8fa;--add:#e6ffec;--del:#ffebe9;--hunk:#ddf4ff;--acc:#0969da}
@media (prefers-color-scheme:dark){:root{--bg:#0d1117;--fg:#e6edf3;--mut:#8d96a0;--line:#30363d;--rail:#161b22;--add:#12261e;--del:#2d1517;--hunk:#102a43;--acc:#58a6ff}}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.45 system-ui,sans-serif}
.sr{position:absolute;opacity:0;pointer-events:none}
header{position:sticky;top:0;z-index:5;background:var(--bg);border-bottom:1px solid var(--line);padding:8px 16px}
.top{display:flex;justify-content:space-between;gap:16px;align-items:flex-start}
h1{font-size:18px;margin:0}.meta{color:var(--mut);font-size:12px}
.toggle{display:flex;border:1px solid var(--line);border-radius:6px;overflow:hidden;flex:none}
.toggle label{padding:4px 14px;cursor:pointer;font-weight:600}
#v-story:checked ~ header label[for=v-story],#v-files:checked ~ header label[for=v-files]{background:var(--acc);color:#fff}
.warn{font-size:12px;color:var(--mut);margin-top:4px}
details.pr{font-size:12px;margin-top:4px}details.pr summary{cursor:pointer}
.prose{white-space:pre-wrap;word-break:break-word;font:12px/1.4 ui-monospace,monospace;margin:6px 0;max-height:240px;overflow:auto}
.layout{display:grid;grid-template-columns:320px minmax(0,1fr);align-items:start}
.rail{position:sticky;top:96px;max-height:calc(100vh - 100px);overflow:auto;background:var(--rail);border-right:1px solid var(--line);padding:8px 12px;grid-column:1;grid-row:1}
.rail ul{list-style:none;margin:0;padding-left:12px}.rail>ul{padding-left:0}.rail li{margin:3px 0}.rail a{color:var(--fg);text-decoration:none}.rail a:hover{color:var(--acc)}
.n{color:var(--mut);font-size:11px}
.rail-files{display:none}
#v-files:checked ~ .layout .rail-story{display:none}#v-files:checked ~ .layout .rail-files{display:block}
main{grid-column:2;grid-row:1;display:flex;flex-direction:column;padding:8px 16px 80px;min-width:0}
.item{order:var(--s,0)}#v-files:checked ~ .layout .item{order:var(--f,0)}
.fh{display:none}#v-files:checked ~ .layout .fh{display:block}#v-files:checked ~ .layout .gh{display:none}
.gh{margin:20px 0 4px;scroll-margin-top:100px}.gh h2,.gh h3,.gh h4,.gh h5{margin:0}.gh h2{font-size:20px}.gh h3{font-size:17px}.gh h4,.gh h5{font-size:15px}
.why{margin:2px 0 6px;color:var(--mut)}
.fh{margin:18px 0 4px;font-weight:600;scroll-margin-top:100px;word-break:break-all}
.card{border:1px solid var(--line);border-radius:6px;margin:6px 0;background:var(--bg)}
.card summary{cursor:pointer;padding:6px 10px;background:var(--rail);border-radius:6px;display:flex;flex-wrap:wrap;gap:8px;align-items:baseline}
.path{font-family:ui-monospace,monospace;font-size:12px;word-break:break-all}
.badge,.tag{font-size:11px;border:1px solid var(--line);border-radius:10px;padding:0 7px;color:var(--mut)}
.rng{font:11px ui-monospace,monospace;color:var(--mut)}.cnt b{font:11px ui-monospace,monospace}.p{color:#1a7f37}.m{color:#cf222e}
.reason{margin:6px 10px;color:var(--mut)}
.diff{margin:0;padding:4px 0;overflow:auto;font:12px/1.4 ui-monospace,monospace}
.l{display:block;padding:0 10px;white-space:pre;min-width:max-content}.a{background:var(--add)}.d{background:var(--del)}.h{background:var(--hunk);color:var(--mut)}.m{color:var(--mut)}
""";
}
