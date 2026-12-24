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
            FileInfo storyInfo = new(storyPath);
            if (!storyInfo.Exists || storyInfo.Length > ValidateCommand.MaxDocumentBytes)
            {
                error.WriteLine($"error: the story is not a readable file within the size cap: {storyArgument}");
                return UsageExitCode;
            }

            byte[] document = File.ReadAllBytes(storyPath);
            AuthoringInput input = AuthoringInput.Open(host, snapshotArgument);

            ValidationResult result = StoryValidator.Instance.Validate(document, input.DiffBytes, input.Reader.PrRef, (side, path) => input.Reader.TryReadFile(side, path));
            if (!result.IsValid)
            {
                foreach (Violation violation in result.Violations)
                {
                    output.WriteLine(violation.ToString());
                }

                error.WriteLine($"{result.Violations.Count} violation(s): the story is not valid, so it was not rendered. Run prtool validate and prtool coverage.");
                return InvalidExitCode;
            }

            string[] lines = input.DiffLines();
            IReadOnlyList<HunkInfo> units = HunkCatalog.Build(input.Diff, lines);
            (string title, string? body, List<ShowCommand.CommitView> commits) = ShowCommand.Read(input.Reader);
            JsonNode story = JsonNode.Parse(document)!;

            string html = StoryHtml.Build(story, units, lines, title, body, commits);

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
        catch (AuthoringInputException ex)
        {
            error.WriteLine(ex.Message);
            return UsageExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or SnapshotException)
        {
            error.WriteLine($"error: {ex.GetType().Name} rendering the story.");
            return UsageExitCode;
        }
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
