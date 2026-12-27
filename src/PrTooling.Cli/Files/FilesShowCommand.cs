using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PrTooling.Cli.Authoring;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;
using PrTooling.GitHub;
using PrTooling.Store;

namespace PrTooling.Cli.Files;

/// <summary>
/// <c>prtool files show --snapshot &lt;dir&gt; --path &lt;p&gt; [--side head|base] [--repo owner/name --sha &lt;sha&gt;] [--lines a-b] [--max-lines N] [--json]</c>:
/// prints a file's text with 1-based line numbers so an author (an agent that cannot read the snapshot files) can pick anchor
/// lines. It reads (a) a file the PR touched, from the author-visible partition, or (b) a cached context file. It never fetches
/// and never reads eval-only data. Text is untrusted: control and bidirectional characters are replaced, line structure is kept.
/// Lines are counted by the validator's own rule (<see cref="TextLines"/>), so the numbers agree with anchor checks.
/// Exit codes: 0 shown, 1 the file is not available (the message names the command that would make it available), 2 usage or a refused snapshot.
/// </summary>
internal static partial class FilesShowCommand
{
    public const string Name = "show";
    public const int DefaultMaxLines = 400;
    public const int LargestMaxLines = 2000;

    public static Command Create(CliHost host)
    {
        var snapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>)." };
        var path = new Option<string?>("--path") { Description = "Repository-relative path of the file." };
        var side = new Option<string?>("--side") { Description = "head (default) or base; for a file the PR touched." };
        var repo = new Option<string?>("--repo") { Description = "owner/name of a cached context file's repository (with --sha)." };
        var sha = new Option<string?>("--sha") { Description = "Full commit sha (40 or 64 lower-case hex) of the cached context file." };
        var lines = new Option<string?>("--lines") { Description = "Line range a-b (or one line a), 1-based and inclusive." };
        var maxLines = new Option<int?>("--max-lines") { Description = $"Most lines to print (default {DefaultMaxLines}, at most {LargestMaxLines})." };
        var json = new Option<bool>("--json") { Description = "Machine-readable output." };
        var command = new Command(Name, "Print a file's text with line numbers: a file the PR touched or a cached context file. Never fetches. Exit 0 ok, 1 not available, 2 usage.");
        command.Options.Add(snapshot);
        command.Options.Add(path);
        command.Options.Add(side);
        command.Options.Add(repo);
        command.Options.Add(sha);
        command.Options.Add(lines);
        command.Options.Add(maxLines);
        command.Options.Add(json);
        command.SetAction(parseResult => Run(
            host,
            new Args(
                parseResult.GetValue(snapshot),
                parseResult.GetValue(path),
                parseResult.GetValue(side),
                parseResult.GetValue(repo),
                parseResult.GetValue(sha),
                parseResult.GetValue(lines),
                parseResult.GetValue(maxLines),
                parseResult.GetValue(json)),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal sealed record Args(string? Snapshot, string? Path, string? Side, string? Repo, string? Sha, string? Lines, int? MaxLines, bool Json);

    internal static int Run(CliHost host, Args a, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(a.Snapshot) || string.IsNullOrEmpty(a.Path))
        {
            return Usage(error, "--snapshot <dir> and --path <p> are required.");
        }

        if (a.Side is not (null or "head" or "base"))
        {
            return Usage(error, "--side must be head or base.");
        }

        if (a.Sha is not null && a.Repo is null)
        {
            return Usage(error, "--sha needs --repo.");
        }

        if (a.Sha is not null && !FilesCommand.FullShaPattern().IsMatch(a.Sha))
        {
            return Usage(error, "--sha must be a full commit sha (40 or 64 lower-case hex characters).");
        }

        RepositoryName? repository = null;
        if (a.Repo is not null && !RepositoryName.TryParse(a.Repo, out repository))
        {
            return Usage(error, "--repo must be owner/name.");
        }

        int max = a.MaxLines ?? DefaultMaxLines;
        if (max is < 1 or > LargestMaxLines)
        {
            return Usage(error, $"--max-lines must be from 1 to {LargestMaxLines.ToString(CultureInfo.InvariantCulture)}.");
        }

        int from = 1;
        int? to = null;
        if (a.Lines is not null)
        {
            Match m = LinesPattern().Match(a.Lines);
            if (!m.Success)
            {
                return Usage(error, "--lines must be a-b or a single line number (1-based, a <= b).");
            }

            from = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            to = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : from;
            if (to < from)
            {
                return Usage(error, "--lines must be a-b or a single line number (1-based, a <= b).");
            }
        }

        try
        {
            IAuthorVisibleSnapshotReader reader = AuthoringInput.OpenReader(host, a.Snapshot);
            PrRef prRef = reader.PrRef;
            ContextFiles cache = ContextFiles.Open(FilesCommand.Absolute(host, a.Snapshot));
            bool prRepo = repository is null || (string.Equals(repository.Owner, prRef.Owner, StringComparison.OrdinalIgnoreCase) && string.Equals(repository.Repo, prRef.Repo, StringComparison.OrdinalIgnoreCase));
            bool defaultMode = prRepo && (a.Sha is null || string.Equals(a.Sha, prRef.HeadSha, StringComparison.Ordinal));
            string side = a.Side ?? "head";
            string echoPath = FilesCommand.Echo(a.Path);

            byte[]? content = null;
            string owner = prRef.Owner;
            string repoName = prRef.Repo;
            string sha;
            if (defaultMode)
            {
                if (RepoPath.IsValid(a.Path))
                {
                    content = reader.TryReadFile(side == "base" ? Side.Base : Side.Head, a.Path);
                }

                sha = side == "base" ? prRef.BaseSha : prRef.HeadSha;
                if (content is null && side == "head" && ContextPath.Check(a.Path) is null)
                {
                    content = cache.TryRead(prRef.Owner, prRef.Repo, prRef.HeadSha, a.Path);
                }

                if (content is null)
                {
                    error.WriteLine($"error: {echoPath} is not available on the {side} side: it is not a file this PR touched (or it was excluded) and it is not cached. If the PR did not change it: prtool files fetch --snapshot {FilesCommand.Echo(a.Snapshot)} {echoPath}");
                    return FilesCommand.RefusedExitCode;
                }
            }
            else
            {
                if (a.Side == "base")
                {
                    return Usage(error, "a context file has no base side; omit --side.");
                }

                if (a.Sha is null)
                {
                    return Usage(error, "--repo of another repository needs --sha.");
                }

                owner = repository!.Owner;
                repoName = repository.Repo;
                sha = a.Sha;
                side = "head";
                if (ContextPath.Check(a.Path) is null)
                {
                    content = cache.TryRead(owner, repoName, sha, a.Path);
                }

                if (content is null)
                {
                    error.WriteLine($"error: {echoPath} is not cached for {owner.ToLowerInvariant()}/{repoName.ToLowerInvariant()}@{sha}. Fetch it first: prtool files fetch --snapshot {FilesCommand.Echo(a.Snapshot)} --repo {owner}/{repoName} --ref {sha} {echoPath}");
                    return FilesCommand.RefusedExitCode;
                }
            }

            return Print(content, a, side, $"{owner.ToLowerInvariant()}/{repoName.ToLowerInvariant()}", sha, from, to, max, output, error);
        }
        catch (AuthoringInputException ex)
        {
            error.WriteLine(FilesCommand.Echo(ex.Message));
            return FilesCommand.UsageExitCode;
        }
        catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine($"error: {ex.GetType().Name} at {FilesCommand.Echo(a.Snapshot)}{AuthoringInput.Hint}");
            return FilesCommand.UsageExitCode;
        }
    }

    private static int Print(byte[] content, Args a, string side, string repo, string sha, int from, int? requestedTo, int max, TextWriter output, TextWriter error)
    {
        long total = TextLines.Count(content);
        string[] all = Encoding.UTF8.GetString(content).Split('\n');
        int lineCount = (int)total;
        if (all.Length > lineCount)
        {
            all = all[..lineCount];
        }

        if (lineCount > 0 && from > lineCount)
        {
            error.WriteLine($"error: --lines starts at {from.ToString(CultureInfo.InvariantCulture)}, after the last line ({lineCount.ToString(CultureInfo.InvariantCulture)}).");
            return FilesCommand.UsageExitCode;
        }

        int wanted = Math.Min(requestedTo ?? int.MaxValue, lineCount);
        int last = lineCount == 0 ? 0 : (int)Math.Min(wanted, (long)from + max - 1);
        int first = lineCount == 0 ? 1 : from;

        var shown = new List<(int N, string Text)>();
        for (int n = first; n <= last; n++)
        {
            string text = all[n - 1];
            if (text.EndsWith('\r'))
            {
                text = text[..^1];
            }

            shown.Add((n, Sanitise(text)));
        }

        if (a.Json)
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream))
            {
                w.WriteStartObject();
                w.WriteString("path", a.Path);
                w.WriteString("side", side);
                w.WriteString("repo", repo);
                w.WriteString("sha", sha);
                w.WriteNumber("totalLines", total);
                w.WriteNumber("from", first);
                w.WriteNumber("to", last);
                w.WriteStartArray("lines");
                foreach ((int n, string text) in shown)
                {
                    w.WriteStartObject();
                    w.WriteNumber("n", n);
                    w.WriteString("text", text);
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            output.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
            return 0;
        }

        int width = Math.Max(4, last.ToString(CultureInfo.InvariantCulture).Length);
        foreach ((int n, string text) in shown)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{n.ToString(CultureInfo.InvariantCulture).PadLeft(width)} | {text}"));
        }

        if (lineCount == 0)
        {
            output.WriteLine("(the file is empty: 0 lines)");
        }
        else if (last < (requestedTo is null ? lineCount : wanted))
        {
            int next = last + 1;
            int end = requestedTo is null ? lineCount : wanted;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[lines {next}-{end} of {lineCount} not shown ({max} lines per call, at most {LargestMaxLines}): use --lines {next}-{Math.Min((long)end, (long)next + max - 1)}]"));
        }

        return 0;
    }

    /// <summary>
    /// One line of untrusted file text: control (except tab), bidirectional and Unicode line-break characters become U+FFFD,
    /// so a line can never carry an escape sequence, reorder what follows or start a line of its own. (Not <c>Echo</c>, which
    /// would turn U+2028 into an escaped newline: the file's line numbering is by LF only.)
    /// </summary>
    private static string Sanitise(string line)
    {
        var sb = new StringBuilder(line.Length);
        foreach (char ch in line)
        {
            bool control = char.IsControl(ch) && ch != '\t';
            bool bidi = ch is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u061C';
            sb.Append(control || bidi || ch is '\u2028' or '\u2029' ? '\uFFFD' : ch);
        }

        return sb.ToString();
    }

    private static int Usage(TextWriter error, string message)
    {
        error.WriteLine("error: " + message);
        error.WriteLine("usage: prtool files show --snapshot <dir> --path <p> [--side head|base] [--repo owner/name --sha <sha>] [--lines a-b] [--max-lines N] [--json]");
        return FilesCommand.UsageExitCode;
    }

    [GeneratedRegex(@"\A([1-9][0-9]{0,8})(?:-([1-9][0-9]{0,8}))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex LinesPattern();
}
