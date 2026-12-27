using System.CommandLine;
using PrTooling.Core.Validation;
using PrTooling.Store;

namespace PrTooling.Cli;

/// <summary>
/// <c>prtool validate</c> (M0-plan WI-04): validates a PrStory or a ReviewState with the Core validator
/// (README §9).
/// <list type="bullet">
/// <item><c>--story &lt;file&gt; --snapshot &lt;dir&gt;</c>: the diff, the file lookup and the manifest
/// prRef come from the snapshot through <see cref="IAuthorVisibleSnapshotReader"/>, so INV-DIFF-3 is
/// checked. <c>--story &lt;file&gt; --diff &lt;file&gt;</c>: bare diff input; INV-DIFF-3 is not
/// checked, and the output says so.</item>
/// <item><c>--review-state &lt;file&gt;</c> with optional <c>--snapshot</c> or <c>--diff</c>; without
/// either, INV-RS-3 is not checked.</item>
/// </list>
/// Violations go to standard output as <c>code pointer message</c>, one per line, in README §9.4
/// order. They carry no file content: messages name positions, refs and counts only.
/// Exit codes: 0 valid, 1 violations, 2 usage or I/O error (including a refused or missing snapshot, an
/// input that is not a regular file within the size cap, and any unexpected exception: an internal fault
/// exits 2 with only the exception type, never 1, so "violations found" is never a crash).
/// Only this command wires Store to the validator; Core never references Store.
/// </summary>
internal static class ValidateCommand
{
    public const string Name = "validate";
    public const int ViolationsExitCode = 1;
    public const int UsageExitCode = 2;

    /// <summary>Refuse documents and diffs larger than this rather than reading them into memory.</summary>
    internal const long MaxDocumentBytes = 32L * 1024 * 1024;
    internal const long MaxDiffBytes = 128L * 1024 * 1024;

    public static Command Create(CliHost host)
    {
        var story = new Option<string?>("--story") { Description = "PrStory JSON file to validate." };
        var reviewState = new Option<string?>("--review-state") { Description = "ReviewState JSON file to validate." };
        var snapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>): supplies the diff, file contents and the prRef for INV-DIFF-3." };
        var diff = new Option<string?>("--diff") { Description = "Bare unified diff file, instead of a snapshot. INV-DIFF-3 is then not checked." };

        var requireClass = new Option<bool>("--require-class") { Description = "With --story: also fail when any change has no class (trivial, supporting or significant). The retro-author needs this; the schema does not." };

        var command = new Command(Name, "Validate a PrStory or ReviewState against the schema and every INV-* rule. Exit 0 valid, 1 violations, 2 usage, I/O or internal error.");
        command.Options.Add(story);
        command.Options.Add(reviewState);
        command.Options.Add(snapshot);
        command.Options.Add(diff);
        command.Options.Add(requireClass);
        command.SetAction(parseResult => Run(
            host,
            new Request(parseResult.GetValue(story), parseResult.GetValue(reviewState), parseResult.GetValue(snapshot), parseResult.GetValue(diff), parseResult.GetValue(requireClass)),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal sealed record Request(string? Story, string? ReviewState, string? Snapshot, string? Diff, bool RequireClass = false);

    internal static int Run(CliHost host, Request request, TextWriter output, TextWriter error)
    {
        if ((request.Story is null) == (request.ReviewState is null))
        {
            return Usage(error, "give exactly one of --story or --review-state.");
        }

        if (request.RequireClass && request.Story is null)
        {
            return Usage(error, "--require-class applies to --story only.");
        }

        if (request.Snapshot is not null && request.Diff is not null)
        {
            return Usage(error, "give --snapshot or --diff, not both.");
        }

        if (request.Story is not null && request.Snapshot is null && request.Diff is null)
        {
            return Usage(error, "--story needs --snapshot <dir> or --diff <file>.");
        }

        try
        {
            byte[] document = ReadFile(host, (request.Story ?? request.ReviewState)!, MaxDocumentBytes);
            IAuthorVisibleSnapshotReader? reader = request.Snapshot is null ? null : AuthorVisibleSnapshot.Open(Absolute(host, request.Snapshot));
            // Not a conditional expression: "c ? bytes : null" converts a null byte[] to an empty,
            // non-null ReadOnlyMemory, which would mean "an empty diff" rather than "no diff".
            ReadOnlyMemory<byte>? diff = null;
            if (reader is not null)
            {
                diff = reader.ReadDiff();
            }
            else if (request.Diff is not null)
            {
                diff = ReadFile(host, request.Diff, MaxDiffBytes);
            }
            FileContentLookup? files = reader is null ? null : (side, path) => reader.TryReadFile(side, path);
            Func<string, string, string, string, byte[]?>? contextFiles = request.Snapshot is null ? null : ContextFiles.Open(Absolute(host, request.Snapshot)).TryRead;

            ValidationResult result = request.Story is not null
                ? StoryValidator.Instance.Validate(document, diff!.Value, reader?.PrRef, files, contextFiles)
                : ReviewStateValidator.Instance.Validate(document, diff, files);

            foreach (Violation violation in result.Violations)
            {
                output.WriteLine(violation.ToString());
            }

            // Profile check, only on a document the validator accepted (so the shape is known): a change with no class.
            int unclassified = 0;
            if (request.RequireClass && result.IsValid)
            {
                System.Text.Json.Nodes.JsonArray changes = System.Text.Json.Nodes.JsonNode.Parse(document)!["changes"]!.AsArray();
                for (int i = 0; i < changes.Count; i++)
                {
                    if (changes[i]!["class"] is null)
                    {
                        unclassified++;
                        output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"PROFILE-CLASS /changes/{i}/class missing: set trivial, supporting or significant."));
                    }
                }
            }

            // Every bare --diff story run, valid or not: the result never covers the snapshot binding.
            if (request.Story is not null && reader is null)
            {
                error.WriteLine("note: INV-DIFF-3 was not checked (bare --diff input, no snapshot prRef).");
            }

            if (request.ReviewState is not null && diff is null)
            {
                error.WriteLine("note: INV-RS-3 was not checked (no --snapshot or --diff).");
            }

            if (result.IsValid && unclassified == 0)
            {
                output.WriteLine("ok: valid");
                return 0;
            }

            error.WriteLine($"{result.Violations.Count + unclassified} violation(s).");
            return ViolationsExitCode;
        }
        catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // ArgumentException: a path the OS refuses to name, such as one containing NUL.
            error.WriteLine("error: " + ex.Message);
            return UsageExitCode;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An internal fault. The type only: an unexpected exception's message is not known to be content-free.
            error.WriteLine($"error: internal error ({ex.GetType().Name}); the input was not validated.");
            return UsageExitCode;
        }
    }

    private static int Usage(TextWriter error, string message)
    {
        error.WriteLine("error: " + message);
        error.WriteLine("usage: prtool validate (--story <file> | --review-state <file>) [--snapshot <dir> | --diff <file>]");
        return UsageExitCode;
    }

    private static string Absolute(CliHost host, string path) =>
        Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, host.CurrentDirectory());

    // A regular file of at most maxBytes. A pipe or FIFO is refused because it cannot seek; a device that
    // can seek but reports a length its reads do not match (/dev/zero reports 0 and never ends) is
    // refused by reading one byte past the reported length. A file that grows while it is read is
    // refused the same way.
    private static byte[] ReadFile(CliHost host, string path, long maxBytes)
    {
        string full = Absolute(host, path);
        using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!stream.CanSeek || stream.Length > maxBytes)
        {
            throw new IOException($"{full} is not a regular file of at most {maxBytes} bytes.");
        }

        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() >= 0)
        {
            throw new IOException($"{full} is not a regular file of at most {maxBytes} bytes (it has more bytes than its length).");
        }

        return bytes;
    }
}
