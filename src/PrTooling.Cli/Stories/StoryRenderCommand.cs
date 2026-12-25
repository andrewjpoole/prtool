using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Cli.Authoring;
using PrTooling.Core.Validation;
using PrTooling.Store;

namespace PrTooling.Cli.Stories;

/// <summary>
/// <c>prtool story render --story &lt;file&gt; --snapshot &lt;dir&gt; [--out &lt;file&gt;]</c>: writes one
/// self-contained HTML page of a valid PrStory over the snapshot's author-visible diff, with a story view and
/// a plain files view of the same hunks (see <see cref="StoryHtml"/>). The story must validate first, so
/// every change resolves to a hunk. The page holds source code from the snapshot, so it is written owner-only
/// (0600), next to the story by default (the gitignored stories folder), and a symbolic link as the target is
/// refused. It reads the author-visible partition only. Exit codes: 0 written, 1 the story is not valid,
/// 2 usage or I/O error.
/// </summary>
internal static class StoryRenderCommand
{
    public const string Name = "render";
    public const int InvalidExitCode = 1;
    public const int UsageExitCode = 2;
    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static Command Create(CliHost host)
    {
        var story = new Option<string?>("--story") { Description = "PrStory JSON file to render." };
        var snapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>). Only the author-visible partition is read." };
        var outFile = new Option<string?>("--out") { Description = "HTML file to write. Default: the story file with the extension .html." };
        var command = new Command(Name, "Render a valid PrStory as one HTML page (story view and files view). Exit 0 written, 1 story not valid, 2 usage or I/O error.");
        command.Options.Add(story);
        command.Options.Add(snapshot);
        command.Options.Add(outFile);
        command.SetAction(parseResult => Run(
            host,
            parseResult.GetValue(story),
            parseResult.GetValue(snapshot),
            parseResult.GetValue(outFile),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal static int Run(CliHost host, string? storyArgument, string? snapshotArgument, string? outArgument, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(storyArgument) || string.IsNullOrEmpty(snapshotArgument))
        {
            error.WriteLine("error: --story <file> and --snapshot <dir> are required.");
            error.WriteLine("usage: prtool story render --story <file> --snapshot <dir> [--out <file>]");
            return UsageExitCode;
        }

        if (OperatingSystem.IsWindows())
        {
            error.WriteLine("error: story render supports macOS and Linux only (owner-only file modes).");
            return UsageExitCode;
        }

        try
        {
            string storyPath = Absolute(host, storyArgument);
            Outcome outcome = Build(host, storyPath, Absolute(host, snapshotArgument), snapshotArgument);
            if (outcome.Error is not null)
            {
                error.WriteLine(outcome.Error);
                return UsageExitCode;
            }

            if (outcome.Html is null)
            {
                foreach (string violation in outcome.Violations)
                {
                    output.WriteLine(violation);
                }

                error.WriteLine($"{outcome.Violations.Count} violation(s): the story is not valid, so it was not rendered. Run prtool validate and prtool coverage.");
                return InvalidExitCode;
            }

            string html = outcome.Html;

            string target = outArgument is null ? Path.ChangeExtension(storyPath, ".html") : Absolute(host, outArgument);
            if (string.Equals(target, storyPath, StringComparison.Ordinal))
            {
                error.WriteLine("error: the output would overwrite the story; give --out <file>.html.");
                return UsageExitCode;
            }

            if (new FileInfo(target).LinkTarget is not null)
            {
                error.WriteLine($"error: refused: {target} is a symbolic link; nothing was written.");
                return UsageExitCode;
            }

            Write(target, html);
            output.WriteLine(target);
            error.WriteLine("note: the page contains source code from the snapshot; keep it local.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or SnapshotException)
        {
            error.WriteLine($"error: {ex.GetType().Name} rendering the story.");
            return UsageExitCode;
        }
    }

    /// <summary>
    /// The result of building one page. <see cref="Html"/> is set when the story is valid; otherwise
    /// <see cref="Violations"/> lists the validator's lines (positions and codes, no content), or
    /// <see cref="Error"/> is a one-line refusal that names the error class and the path only.
    /// </summary>
    internal sealed record Outcome(string? Html, IReadOnlyList<string> Violations, string? Error);

    /// <summary>A story that validated against its snapshot, with everything the page and the review scopes need.</summary>
    internal sealed record Prepared(JsonNode Story, IReadOnlyList<HunkInfo> Units, string[] Lines, string Title, string? Body, IReadOnlyList<ShowCommand.CommitView> Commits)
    {
        public string Fingerprint => Story["diffFingerprint"]!.GetValue<string>();
    }

    /// <summary>The result of <see cref="Load"/>: <see cref="Value"/> when valid, otherwise violations or an error line.</summary>
    internal sealed record Loaded(Prepared? Value, IReadOnlyList<string> Violations, string? Error);

    /// <summary>
    /// Validates the story against the snapshot and reads what a page needs. Shared by <c>story render</c> and
    /// <c>serve</c>. Paths are absolute. Reads the author-visible partition only.
    /// </summary>
    internal static Loaded Load(CliHost host, string storyPath, string snapshotPath, string snapshotLabel)
    {
        try
        {
            FileInfo storyInfo = new(storyPath);
            if (!storyInfo.Exists || storyInfo.Length > ValidateCommand.MaxDocumentBytes)
            {
                return new Loaded(null, [], "error: the story is not a readable file within the size cap.");
            }

            return LoadBytes(host, File.ReadAllBytes(storyPath), snapshotPath, snapshotLabel);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new Loaded(null, [], $"error: {ex.GetType().Name} rendering the story.");
        }
    }

    /// <summary><see cref="Load"/> for a story already in memory (the editor's preview).</summary>
    internal static Loaded LoadBytes(CliHost host, byte[] document, string snapshotPath, string snapshotLabel)
    {
        try
        {
            AuthoringInput input = AuthoringInput.Open(host, snapshotPath);

            ValidationResult result = StoryValidator.Instance.Validate(document, input.DiffBytes, input.Reader.PrRef, (side, path) => input.Reader.TryReadFile(side, path));
            if (!result.IsValid)
            {
                return new Loaded(null, [.. result.Violations.Select(v => v.ToString())], null);
            }

            string[] lines = input.DiffLines();
            IReadOnlyList<HunkInfo> units = HunkCatalog.Build(input.Diff, lines);
            (string title, string? body, List<ShowCommand.CommitView> commits) = ShowCommand.Read(input.Reader);
            return new Loaded(new Prepared(JsonNode.Parse(document)!, units, lines, title, body, commits), [], null);
        }
        catch (AuthoringInputException ex)
        {
            return new Loaded(null, [], ex.Message.Replace(snapshotPath, snapshotLabel, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or SnapshotException)
        {
            return new Loaded(null, [], $"error: {ex.GetType().Name} rendering the story.");
        }
    }

    /// <summary>The static page (no review marking), for <c>story render</c>.</summary>
    internal static Outcome Build(CliHost host, string storyPath, string snapshotPath, string snapshotLabel)
    {
        Loaded loaded = Load(host, storyPath, snapshotPath, snapshotLabel);
        return loaded.Value is { } p
            ? new Outcome(StoryHtml.Build(p.Story, p.Units, p.Lines, p.Title, p.Body, p.Commits), [], null)
            : new Outcome(null, loaded.Violations, loaded.Error);
    }

    private static string Absolute(CliHost host, string path) =>
        Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, host.CurrentDirectory());

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void Write(string target, string html)
    {
        // Created owner-only at creation time (no window with a wider mode); an existing file keeps being replaced in place.
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = OwnerReadWrite,
        };
        using var stream = new FileStream(target, options);
        stream.Write(Encoding.UTF8.GetBytes(html));
        if ((File.GetUnixFileMode(target) & ~OwnerReadWrite) != 0)
        {
            File.SetUnixFileMode(target, OwnerReadWrite);
        }
    }
}
