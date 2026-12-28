using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Cli.Authoring;
using PrTooling.Core.Editing;
using PrTooling.Core.Json;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;
using PrTooling.Store;

namespace PrTooling.Cli.Stories;

/// <summary>
/// <c>prtool story edit --story &lt;file&gt; --snapshot &lt;dir&gt; --ops &lt;file&gt; [--out &lt;file&gt;]</c>: applies a list of
/// group and metadata edit operations (<see cref="StoryEditor"/>) to a valid story and writes a NEW story file. The input
/// is never changed and an existing file is never overwritten; the default output is the next free
/// <c>&lt;story&gt;.edit-N.json</c> next to the input. The result is validated against the snapshot (which includes full
/// hunk coverage) before anything is written, so an edit can never produce an invalid or less-covering story.
/// Exit codes: 0 written, 1 the input or the edited story is not valid or an operation was refused, 2 usage or I/O error.
/// </summary>
internal static class StoryEditCommand
{
    public const string Name = "edit";
    public const int InvalidExitCode = 1;
    public const int UsageExitCode = 2;
    private const long MaxOpsBytes = 1024 * 1024;
    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static Command Create(CliHost host)
    {
        var story = new Option<string?>("--story") { Description = "PrStory JSON file to edit (not modified)." };
        var snapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>). Only the author-visible partition is read." };
        var ops = new Option<string?>("--ops") { Description = "JSON file holding an array of edit operations." };
        var outFile = new Option<string?>("--out") { Description = "New story file to write; must not exist. Default: <story>.edit-N.json." };
        var command = new Command(Name, "Apply group/metadata edit operations to a valid story and write a new, validated story. Exit 0 written, 1 refused or not valid, 2 usage or I/O error.");
        command.Options.Add(story);
        command.Options.Add(snapshot);
        command.Options.Add(ops);
        command.Options.Add(outFile);
        command.SetAction(parseResult => Run(
            host,
            parseResult.GetValue(story),
            parseResult.GetValue(snapshot),
            parseResult.GetValue(ops),
            parseResult.GetValue(outFile),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal static int Run(CliHost host, string? storyArgument, string? snapshotArgument, string? opsArgument, string? outArgument, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(storyArgument) || string.IsNullOrEmpty(snapshotArgument) || string.IsNullOrEmpty(opsArgument))
        {
            error.WriteLine("error: --story <file>, --snapshot <dir> and --ops <file> are required.");
            error.WriteLine("usage: prtool story edit --story <file> --snapshot <dir> --ops <file> [--out <file>]");
            return UsageExitCode;
        }

        if (OperatingSystem.IsWindows())
        {
            error.WriteLine("error: story edit supports macOS and Linux only (owner-only file modes).");
            return UsageExitCode;
        }

        try
        {
            string storyPath = Absolute(host, storyArgument);
            byte[]? opsBytes = UserFile.TryRead(Absolute(host, opsArgument), MaxOpsBytes);
            if (opsBytes is null)
            {
                error.WriteLine("error: the operations file is not a readable regular file within the size cap.");
                return UsageExitCode;
            }

            JsonNode? operations;
            try
            {
                operations = JsonNode.Parse(opsBytes, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
            }
            catch (JsonException)
            {
                error.WriteLine("error: the operations file is not valid JSON.");
                return UsageExitCode;
            }

            Outcome outcome = Execute(host, storyPath, Absolute(host, snapshotArgument), operations, outArgument is null ? null : Absolute(host, outArgument));
            foreach (string violation in outcome.Violations)
            {
                output.WriteLine(violation);
            }

            if (outcome.Error is not null)
            {
                error.WriteLine(outcome.Error);
                return outcome.ExitCode;
            }

            output.WriteLine(outcome.Target);
            error.WriteLine(outcome.Note);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or SnapshotException or AuthoringInputException)
        {
            error.WriteLine($"error: {ex.GetType().Name} editing the story.");
            return UsageExitCode;
        }
    }

    /// <summary>
    /// The result of <see cref="Execute"/>: <see cref="Target"/> and <see cref="Note"/> on success, otherwise <see cref="Error"/>
    /// (one line, no story content), <see cref="ExitCode"/> and, for a validation refusal, the validator's
    /// <see cref="Violations"/> (positions and codes only).
    /// </summary>
    internal sealed record Outcome(string? Target, string? Note, string? Error, int ExitCode, IReadOnlyList<string> Violations)
    {
        public static Outcome Refused(string error, int exitCode = InvalidExitCode, IReadOnlyList<string>? violations = null) => new(null, null, error, exitCode, violations ?? []);
    }

    /// <summary>
    /// Used by the command: validates the input story, applies the operations, validates the result against
    /// the snapshot, and writes a new owner-only file (never an overwrite). Paths are absolute.
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    internal static Outcome Execute(CliHost host, string storyPath, string snapshotPath, JsonNode? operations, string? outPath)
    {
        byte[]? storyBytes = UserFile.TryRead(storyPath, ValidateCommand.MaxDocumentBytes);
        if (storyBytes is null)
        {
            return Outcome.Refused("error: the story is not a readable regular file within the size cap.", UsageExitCode);
        }

        AuthoringInput input = AuthoringInput.Open(host, snapshotPath);
        ValidationResult before = StoryValidator.Instance.Validate(storyBytes, input.DiffBytes, input.Reader.PrRef, (side, path) => input.Reader.TryReadFile(side, path), input.ContextLookup);
        if (!before.IsValid)
        {
            return Refused(before, "the input story is not valid; fix it before editing.");
        }

        PrStory current = PrToolJson.ReadPrStory(storyBytes);
        StoryEditor.Result edited = StoryEditor.Apply(current, operations);
        if (edited.Story is null)
        {
            return Outcome.Refused(edited.Error + " (nothing was written)");
        }

        byte[] bytes = PrToolJson.WriteCanonical(edited.Story);
        ValidationResult after = StoryValidator.Instance.Validate(bytes, input.DiffBytes, input.Reader.PrRef, (side, path) => input.Reader.TryReadFile(side, path), input.ContextLookup);
        if (!after.IsValid)
        {
            return Refused(after, "the edited story is not valid, so nothing was written.");
        }

        (int moved, int reworded) = Summarise(current, edited.Story);
        string note = $"note: {edited.Story.Groups.Count} group(s), {edited.Story.Changes.Count} change(s) ({moved} moved to another group, {reworded} with a new class, reason or tags); all hunks still covered. The input story was not changed.";
        string? refusal = null;
        string? target = ChooseTarget(storyPath, outPath, m => refusal = m);
        if (target is null)
        {
            return Outcome.Refused(refusal!, UsageExitCode);
        }

        Write(target, bytes);
        return new Outcome(target, note, null, 0, []);
    }

    private static Outcome Refused(ValidationResult result, string message)
    {
        // A trail stop in a file that is not cached is the one refusal an agent can fix by itself: say how.
        // Only a stop whose ANCHOR (the origin or a step's anchor) points at a context file the cache lacks: fetching cannot help
        // an unknown commentId or groupId step, or a stop inside the diff.
        bool contextFile = result.Violations.Any(v =>
            v.Code == ViolationCodes.Anc2
            && v.Pointer.StartsWith("/tours/", StringComparison.Ordinal)
            && v.Pointer.Split('/').Any(seg => seg is "anchor" or "origin")
            && v.Message.Contains("context", StringComparison.Ordinal));
        string hint = contextFile
            ? "\nhint: a trail stop in a file the PR did not change needs the file cached first: fetch the file first: prtool files fetch --snapshot <dir> [--repo owner/name --ref <sha>] <path> (then check the line numbers with prtool files show)."
            : string.Empty;
        return Outcome.Refused($"{result.Violations.Count} violation(s): {message}{hint}", InvalidExitCode, [.. result.Violations.Select(v => v.ToString())]);
    }

    private static (int Moved, int Reworded) Summarise(PrStory before, PrStory after)
    {
        static Dictionary<string, string> Place(PrStory s)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (PrTooling.Core.Model.Group g in s.Groups)
            {
                foreach (string c in g.ChangeIds)
                {
                    map[c] = g.Id;
                }
            }

            foreach (string c in s.UngroupedChangeIds)
            {
                map[c] = string.Empty;
            }

            return map;
        }

        Dictionary<string, string> was = Place(before);
        Dictionary<string, string> now = Place(after);
        int moved = now.Count(p => was.TryGetValue(p.Key, out string? g) && g != p.Value);
        Dictionary<string, Change> old = before.Changes.ToDictionary(c => c.Id, StringComparer.Ordinal);
        int reworded = after.Changes.Count(c => old.TryGetValue(c.Id, out Change? o) && (o.Class != c.Class || o.Reason != c.Reason || !o.Tags.SequenceEqual(c.Tags, StringComparer.Ordinal)));
        return (moved, reworded);
    }

    private static string? ChooseTarget(string storyPath, string? outPath, Action<string> refuse)
    {
        string target;
        if (outPath is not null)
        {
            target = outPath;
        }
        else
        {
            // Editing an edit gives story.edit-2.json, not story.edit-1.edit-1.json: the numbered suffix is replaced.
            string name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(storyPath), @"\.edit-\d+$", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            string stem = Path.Combine(Path.GetDirectoryName(storyPath)!, name);
            int n = 1;
            do
            {
                target = $"{stem}.edit-{n++}.json";
            }
            while (File.Exists(target) || new FileInfo(target).LinkTarget is not null);
        }

        if (string.Equals(target, storyPath, StringComparison.Ordinal) || File.Exists(target) || new FileInfo(target).LinkTarget is not null)
        {
            refuse("error: refused: the output already exists (or is the input); an edit never overwrites a file. Give a new --out.");
            return null;
        }

        return target;
    }

    private static string Absolute(CliHost host, string path) =>
        Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, host.CurrentDirectory());

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void Write(string target, byte[] bytes)
    {
        // CreateNew: fails if the file appeared meanwhile; owner-only at creation.
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = OwnerReadWrite };
        using var stream = new FileStream(target, options);
        stream.Write(bytes);
    }
}
