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

        // File numbers in diff order, used by the files view, the file tree and the category view.
        var fileNoOf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (HunkInfo u in units)
        {
            if (!fileNoOf.ContainsKey(u.FileId))
            {
                fileNoOf[u.FileId] = fileNoOf.Count + 1;
            }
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
        var catCards = new List<(int Rank, int Unit)>();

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
                    main.Append(CultureInfo.InvariantCulture, $"<div class=\"why md\">{MarkdownLite.Render(why)}</div>");
                }

                main.Append("</section>\n");

                bool hasChildren = children[g["id"]!.GetValue<string>()].Any();
                string link = string.Create(CultureInfo.InvariantCulture, $"<a href=\"#g{gi}\">{Esc(g["title"]!.GetValue<string>())}</a> <span class=\"n\">{Count(g)}</span>");
                storyRail.Append(hasChildren ? $"<li><details open><summary>{link}</summary><ul>" : $"<li>{link}");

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
                    int rank = ClassRank(change, out _);
                    catCards.Add((rank, ui));
                    main.Append(Card(change, units[ui], lines, s++, (ui * 1000) + 1 + k, (rank * RankSpan) + (ui * 1000) + 1 + k));
                }

                Walk(g["id"]!.GetValue<string>(), depth + 1);
                storyRail.Append(hasChildren ? "</ul></details></li>" : "</li>");
            }
        }

        Walk(null, 0);

        // Files view: a header before the first unit of each file, in diff order; and the file tree.
        var tree = new DirNode(string.Empty);
        string? currentFile = null;
        for (int i = 0; i < units.Count; i++)
        {
            HunkInfo u = units[i];
            if (string.Equals(u.FileId, currentFile, StringComparison.Ordinal))
            {
                continue;
            }

            currentFile = u.FileId;
            int fileNo = fileNoOf[u.FileId];
            string shown = ShownPath(u);
            main.Append(CultureInfo.InvariantCulture, $"<div class=\"item fh\" id=\"f{fileNo}\" style=\"--f:{i * 1000}\"><span class=\"path\">{Esc(shown)}</span> <span class=\"badge\">{Esc(u.Kind)}</span></div>\n");
            tree.Add(u.Path, fileNo, u.Kind, units.Count(x => x.FileId == u.FileId));
        }

        // Category view: trivial first (so it can be cleared), then supporting, then significant.
        // A change with no class counts as significant (schema README consumer rule).
        var catRail = new StringBuilder();
        for (int rank = 0; rank < ClassNames.Length; rank++)
        {
            List<(int Rank, int Unit)> inClass = [.. catCards.Where(c => c.Rank == rank).OrderBy(c => c.Unit)];
            main.Append(CultureInfo.InvariantCulture, $"<section class=\"item cch\" id=\"c-{ClassNames[rank]}\" style=\"--c:{rank * RankSpan}\"><h2><span class=\"cls {ClassNames[rank]}\">{ClassTitles[rank]}</span> <span class=\"n\">{inClass.Count}</span></h2></section>\n");
            catRail.Append(CultureInfo.InvariantCulture, $"<li><details{(rank == 0 ? " open" : string.Empty)}><summary><a href=\"#c-{ClassNames[rank]}\">{ClassTitles[rank]}</a> <span class=\"n\">{inClass.Count}</span></summary><ul>");
            string? lastFile = null;
            foreach ((int _, int unit) in inClass)
            {
                HunkInfo u = units[unit];
                if (string.Equals(u.FileId, lastFile, StringComparison.Ordinal))
                {
                    continue;
                }

                lastFile = u.FileId;
                int fileNo = fileNoOf[u.FileId];
                int inFile = inClass.Count(c => units[c.Unit].FileId == u.FileId);
                main.Append(CultureInfo.InvariantCulture, $"<div class=\"item cfh\" id=\"c-{ClassNames[rank]}-{fileNo}\" style=\"--c:{(rank * RankSpan) + (unit * 1000)}\"><span class=\"path\">{Esc(ShownPath(u))}</span></div>\n");
                catRail.Append(CultureInfo.InvariantCulture, $"<li><a href=\"#c-{ClassNames[rank]}-{fileNo}\">{Esc(ShownPath(u))}</a> <span class=\"n\">{inFile}</span></li>");
            }

            catRail.Append("</ul></details></li>");
        }

        var fileRail = new StringBuilder();
        tree.Render(fileRail, openAll: fileNoOf.Count <= 40);

        var page = new StringBuilder();
        page.Append("<!doctype html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">\n");
        page.Append(CultureInfo.InvariantCulture, $"<meta http-equiv=\"Content-Security-Policy\" content=\"{ContentSecurityPolicy}\">\n");
        page.Append("<meta name=\"referrer\" content=\"no-referrer\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">\n");
        page.Append(CultureInfo.InvariantCulture, $"<title>{Esc(reference)}: story</title>\n<style>{Css}</style></head>\n<body>\n");
        page.Append("<input type=\"radio\" name=\"view\" id=\"v-story\" class=\"sr\" checked><input type=\"radio\" name=\"view\" id=\"v-files\" class=\"sr\"><input type=\"radio\" name=\"view\" id=\"v-cat\" class=\"sr\">\n");
        page.Append("<header><div class=\"top\"><div><h1>").Append(Esc(prTitle)).Append("</h1><div class=\"meta\">")
            .Append(Esc(reference)).Append(" · ")
            .Append(Esc(Text(producer["kind"]))).Append(' ').Append(Esc(Text(producer["model"]))).Append(' ').Append(Esc(Text(producer["promptVersion"])))
            .Append(" · ").Append(groups.Count.ToString(CultureInfo.InvariantCulture)).Append(" groups, ")
            .Append(changes.Count.ToString(CultureInfo.InvariantCulture)).Append(" changes, ")
            .Append(units.Count.ToString(CultureInfo.InvariantCulture)).Append(" units</div></div>\n");
        page.Append("<div class=\"toggle\"><label for=\"v-story\">Story</label><label for=\"v-files\">Files</label><label for=\"v-cat\">Category</label></div></div>\n");
        page.Append("<div class=\"warn\">Contains source code from the snapshot. A local file: keep it local.</div>\n");
        page.Append("<details class=\"pr\"><summary>PR description and commits before the first review</summary>");
        page.Append("<div class=\"prbody md\">").Append(string.IsNullOrWhiteSpace(prBody) ? "<p>(no description)</p>" : MarkdownLite.Render(prBody)).Append("</div>");
        foreach (ShowCommand.CommitView c in commits)
        {
            page.Append("<div class=\"commit\"><code>").Append(Esc(c.Sha.Length >= 7 ? c.Sha[..7] : c.Sha)).Append("</code><pre class=\"prose\">").Append(Esc(c.Message)).Append("</pre></div>");
        }

        page.Append("</details></header>\n<div class=\"layout\">\n");
        page.Append("<nav class=\"rail rail-story\"><ul>").Append(storyRail).Append("</ul></nav>\n");
        page.Append("<nav class=\"rail rail-files\"><ul class=\"tree\">").Append(fileRail).Append("</ul></nav>\n");
        page.Append("<nav class=\"rail rail-cat\"><ul>").Append(catRail).Append("</ul></nav>\n");
        page.Append("<main>\n").Append(main).Append("</main>\n</div>\n</body></html>\n");
        return page.ToString();
    }

    private static string Card(JsonNode change, HunkInfo unit, string[] lines, int s, int f, int c)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<details open class=\"item card\" style=\"--s:{s};--f:{f};--c:{c}\"><summary>");
        string shown = ShownPath(unit);
        int rank = ClassRank(change, out bool unclassified);
        sb.Append("<span class=\"cls ").Append(ClassNames[rank]).Append("\">").Append(ClassNames[rank]).Append(unclassified ? " (unclassified)" : string.Empty).Append("</span> ");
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
            sb.Append("<div class=\"reason md\">").Append(MarkdownLite.Render(reason)).Append("</div>");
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
            sb.Append("<span class=\"l ").Append(cls).Append("\">").Append(Esc(line)).Append("</span>");
        }

        sb.Append("</pre></details>\n");
        return sb.ToString();
    }

    private const int RankSpan = 100_000_000;
    private static readonly string[] ClassNames = ["trivial", "supporting", "significant"];
    private static readonly string[] ClassTitles = ["Trivial", "Supporting", "Significant"];

    /// <summary>0 trivial, 1 supporting, 2 significant. No class counts as significant (schema README consumer rule).</summary>
    private static int ClassRank(JsonNode change, out bool unclassified)
    {
        string? name = change["class"]?.GetValue<string>();
        int rank = Array.IndexOf(ClassNames, name);
        unclassified = rank < 0;
        return rank < 0 ? 2 : rank;
    }

    private static string ShownPath(HunkInfo u) => u.Kind == "rename" && u.OldPath != u.NewPath ? $"{u.OldPath} → {u.NewPath}" : u.Path;

    /// <summary>A directory in the file tree. Single-child chains collapse into one row (a/b/c).</summary>
    private sealed class DirNode(string name)
    {
        private readonly SortedDictionary<string, DirNode> _dirs = new(StringComparer.Ordinal);
        private readonly List<(int FileNo, string Name, string Kind, int Units)> _files = [];

        public string Name { get; } = name;

        public int Total => _files.Count + _dirs.Values.Sum(d => d.Total);

        public void Add(string path, int fileNo, string kind, int units)
        {
            string[] parts = path.Split('/');
            DirNode node = this;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (!node._dirs.TryGetValue(parts[i], out DirNode? next))
                {
                    next = new DirNode(parts[i]);
                    node._dirs[parts[i]] = next;
                }

                node = next;
            }

            node._files.Add((fileNo, parts[^1], kind, units));
        }

        public void Render(StringBuilder sb, bool openAll) => RenderChildren(sb, openAll, depth: 0);

        private void RenderChildren(StringBuilder sb, bool openAll, int depth)
        {
            foreach (DirNode dir in _dirs.Values)
            {
                DirNode node = dir;
                string label = dir.Name;
                while (node._files.Count == 0 && node._dirs.Count == 1)
                {
                    node = node._dirs.Values.First();
                    label += "/" + node.Name;
                }

                sb.Append(CultureInfo.InvariantCulture, $"<li><details{(openAll || depth < 1 ? " open" : string.Empty)}><summary><span class=\"dir\">{Esc(label)}</span> <span class=\"n\">{node.Total}</span></summary><ul>");
                node.RenderChildren(sb, openAll, depth + 1);
                sb.Append("</ul></details></li>");
            }

            foreach ((int fileNo, string name, string kind, int units) in _files.OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<li><a href=\"#f{fileNo}\">{Esc(name)}</a> <span class=\"badge\">{Esc(kind)}</span> <span class=\"n\">{units}</span></li>");
            }
        }
    }

    private static string Text(JsonNode? node) => node?.ToString() ?? string.Empty;

    internal static string Esc(string text) => WebUtility.HtmlEncode(ShowCommand.Clean(text));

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
#v-story:checked ~ header label[for=v-story],#v-files:checked ~ header label[for=v-files],#v-cat:checked ~ header label[for=v-cat]{background:var(--acc);color:#fff}
.warn{font-size:12px;color:var(--mut);margin-top:4px}
details.pr{font-size:12px;margin-top:4px}details.pr summary{cursor:pointer}
.prose{white-space:pre-wrap;word-break:break-word;font:12px/1.4 ui-monospace,monospace;margin:6px 0;max-height:240px;overflow:auto}
.layout{display:grid;grid-template-columns:320px minmax(0,1fr);align-items:start}
.rail{position:sticky;top:96px;max-height:calc(100vh - 100px);overflow:auto;background:var(--rail);border-right:1px solid var(--line);padding:8px 12px;grid-column:1;grid-row:1}
.rail ul{list-style:none;margin:0;padding-left:12px}.rail>ul{padding-left:0}.rail li{margin:3px 0}.rail a{color:var(--fg);text-decoration:none}.rail a:hover{color:var(--acc)}
.n{color:var(--mut);font-size:11px}
.rail-files,.rail-cat{display:none}
#v-files:checked ~ .layout .rail-story,#v-cat:checked ~ .layout .rail-story{display:none}
#v-files:checked ~ .layout .rail-files,#v-cat:checked ~ .layout .rail-cat{display:block}
.rail summary{cursor:pointer;list-style:revert}.rail details>ul{margin-left:4px;border-left:1px solid var(--line)}
.rail .dir{font-weight:600}.rail .badge{margin-left:4px}.rail li{white-space:nowrap}
main{grid-column:2;grid-row:1;display:flex;flex-direction:column;padding:8px 16px 80px;min-width:0}
.item{order:var(--s,0)}#v-files:checked ~ .layout .item{order:var(--f,0)}#v-cat:checked ~ .layout .item{order:var(--c,0)}
.fh,.cch,.cfh{display:none}
#v-files:checked ~ .layout .fh{display:block}#v-cat:checked ~ .layout .cch,#v-cat:checked ~ .layout .cfh{display:block}
#v-files:checked ~ .layout .gh,#v-cat:checked ~ .layout .gh{display:none}
.cch{margin:22px 0 4px;scroll-margin-top:100px}.cch h2{margin:0;font-size:20px}.cfh{margin:12px 0 2px;font-weight:600;scroll-margin-top:100px}
.cls{font-size:11px;border-radius:10px;padding:1px 8px;font-weight:600;text-transform:uppercase;letter-spacing:.03em}
.cls.trivial{background:#eaeef2;color:#57606a}.cls.supporting{background:#ddf4ff;color:#0550ae}.cls.significant{background:#fff1e5;color:#bc4c00}
@media (prefers-color-scheme:dark){.cls.trivial{background:#30363d;color:#c9d1d9}.cls.supporting{background:#102a43;color:#79c0ff}.cls.significant{background:#3d2300;color:#ffa657}}
.gh{margin:20px 0 4px;scroll-margin-top:100px}.gh h2,.gh h3,.gh h4,.gh h5{margin:0}.gh h2{font-size:20px}.gh h3{font-size:17px}.gh h4,.gh h5{font-size:15px}
.why{margin:2px 0 6px;color:var(--mut)}
.fh{margin:18px 0 4px;font-weight:600;scroll-margin-top:100px;word-break:break-all}
.card{border:1px solid var(--line);border-radius:6px;margin:6px 0;background:var(--bg)}
.card summary{cursor:pointer;padding:6px 10px;background:var(--rail);border-radius:6px;display:flex;flex-wrap:wrap;gap:8px;align-items:baseline}
.path{font-family:ui-monospace,monospace;font-size:12px;word-break:break-all}
.badge,.tag{font-size:11px;border:1px solid var(--line);border-radius:10px;padding:0 7px;color:var(--mut)}
.rng{font:11px ui-monospace,monospace;color:var(--mut)}.cnt b{font:11px ui-monospace,monospace}.p{color:#1a7f37}.m{color:#cf222e}
.reason{margin:6px 10px;color:var(--mut)}.reason p{margin:2px 0}
.md p{margin:4px 0}.md ul,.md ol{margin:4px 0;padding-left:22px}.md code{font:12px ui-monospace,monospace;background:var(--rail);border-radius:4px;padding:0 4px}
.md pre.code{font:12px/1.4 ui-monospace,monospace;background:var(--rail);padding:8px;border-radius:6px;overflow:auto;white-space:pre}
.md blockquote{margin:4px 0;padding-left:10px;border-left:3px solid var(--line);color:var(--mut)}.md h3,.md h4,.md h5,.md h6{margin:8px 0 2px;font-size:14px}.md a{color:var(--acc)}
.prbody{max-height:300px;overflow:auto;margin:6px 0}
.diff{margin:0;padding:4px 0;overflow:auto;font:12px/1.4 ui-monospace,monospace}
.l{display:block;min-height:1.4em;padding:0 10px;white-space:pre;min-width:max-content}.a{background:var(--add)}.d{background:var(--del)}.h{background:var(--hunk);color:var(--mut)}.m{color:var(--mut)}
""";
}
