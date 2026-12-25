using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PrTooling.Cli.Authoring;

/// <summary>
/// <c>prtool show --snapshot &lt;dir&gt; [--json]</c>: the PR's title, body and the commits made before
/// the first review, read only from the author-visible partition. The retro-author's source of intent
/// (instruction file step 1). Review comments, reviews and later commits are eval-only and cannot be
/// reached from here. Errors name the error class and the path, never content.
/// The text is untrusted PR content: in text mode control characters (escape sequences) and bidirectional
/// overrides are replaced so it cannot drive the terminal; JSON mode escapes them.
/// Exit codes: 0 shown, 2 usage or I/O error.
/// </summary>
internal static class ShowCommand
{
    public const string Name = "show";
    public const int UsageExitCode = 2;

    public static Command Create(CliHost host)
    {
        var snapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>). Only the author-visible partition is read." };
        var json = new Option<bool>("--json") { Description = "Machine-readable output." };
        var command = new Command(Name, "Print the PR title, body and the commits made before the first review. Exit 0 ok, 2 usage or I/O error.");
        command.Options.Add(snapshot);
        command.Options.Add(json);
        command.SetAction(parseResult => Run(
            host,
            parseResult.GetValue(snapshot),
            parseResult.GetValue(json),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal static int Run(CliHost host, string? snapshot, bool asJson, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(snapshot))
        {
            error.WriteLine("error: --snapshot <dir> is required.");
            error.WriteLine("usage: prtool show --snapshot <dir> [--json]");
            return UsageExitCode;
        }

        try
        {
            Store.IAuthorVisibleSnapshotReader reader = AuthoringInput.OpenReader(host, snapshot);
            PrTooling.Core.Model.PrRef pr = reader.PrRef;
            (string title, string? body, List<CommitView> commits) = Read(reader);

            if (asJson)
            {
                output.WriteLine(HunksCommand.Json(w =>
                {
                    w.WriteStartObject();
                    w.WriteStartObject("prRef");
                    w.WriteString("owner", pr.Owner);
                    w.WriteString("repo", pr.Repo);
                    w.WriteNumber("number", pr.Number);
                    w.WriteString("baseSha", pr.BaseSha);
                    w.WriteString("headSha", pr.HeadSha);
                    w.WriteEndObject();
                    w.WriteString("title", title);
                    if (body is null)
                    {
                        w.WriteNull("body");
                    }
                    else
                    {
                        w.WriteString("body", body);
                    }

                    w.WriteStartArray("commits");
                    foreach (CommitView c in commits)
                    {
                        w.WriteStartObject();
                        w.WriteString("sha", c.Sha);
                        w.WriteString("message", c.Message);
                        w.WriteString("authorDate", c.AuthorDate);
                        w.WriteEndObject();
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                }));
                return 0;
            }

            output.WriteLine($"PR: {pr.Owner}/{pr.Repo}#{pr.Number.ToString(CultureInfo.InvariantCulture)}");
            output.WriteLine($"Title: {Clean(title)}");
            output.WriteLine();
            output.WriteLine("Body:");
            output.WriteLine(string.IsNullOrWhiteSpace(body) ? "  (no description)" : Indent(Clean(body)));
            output.WriteLine();
            output.WriteLine($"Commits before the first review ({commits.Count.ToString(CultureInfo.InvariantCulture)}):");
            foreach (CommitView c in commits)
            {
                output.WriteLine($"  {(c.Sha.Length >= 7 ? c.Sha[..7] : c.Sha)}  {c.AuthorDate}");
                output.WriteLine(Indent(Clean(c.Message), "      "));
            }

            return 0;
        }
        catch (AuthoringInputException ex)
        {
            error.WriteLine(ex.Message);
            return UsageExitCode;
        }
        catch (Exception ex) when (ex is Store.SnapshotException or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            error.WriteLine($"error: {ex.GetType().Name} at {snapshot}{AuthoringInput.Hint}");
            return UsageExitCode;
        }
    }

    internal sealed record CommitView(string Sha, string Message, string AuthorDate);

    internal static (string Title, string? Body, List<CommitView> Commits) Read(Store.IAuthorVisibleSnapshotReader reader)
    {
        JsonNode pr = JsonNode.Parse(reader.ReadPullRequest().Span.ToArray())!;
        string title = pr["title"]?.GetValue<string>() ?? string.Empty;
        string? body = pr["body"]?.GetValue<string>();

        var commits = new List<CommitView>();
        foreach (JsonNode? c in JsonNode.Parse(reader.ReadCommits().Span.ToArray())!.AsArray())
        {
            commits.Add(new CommitView(
                c!["sha"]!.GetValue<string>(),
                c["commit"]!["message"]!.GetValue<string>(),
                c["commit"]!["author"]?["date"]?.GetValue<string>() ?? string.Empty));
        }

        return (title, body, commits);
    }

    private static string Indent(string text, string prefix = "  ") =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Length == 0 ? string.Empty : prefix + l));

    /// <summary>
    /// Replaces control characters (except LF and TAB) and bidirectional controls with U+FFFD, so untrusted
    /// text cannot carry terminal escape sequences or reorder what the reader sees.
    /// </summary>
    internal static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char ch in text.ReplaceLineEndings("\n"))
        {
            bool control = char.IsControl(ch) && ch is not ('\n' or '\t');
            bool bidi = ch is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u061C';
            sb.Append(control || bidi ? '\uFFFD' : ch);
        }

        return sb.ToString();
    }
}
