using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PrTooling.Core.Diff;
using PrTooling.Core.Validation;

namespace PrTooling.Cli.Authoring;

/// <summary>
/// <c>prtool coverage --story &lt;file&gt; --snapshot &lt;dir&gt; [--json]</c>: a friendly view of the
/// validator's coverage findings (INV-COV-1 uncovered, INV-COV-2 double-covered, INV-GRP-8 a change
/// in no group). It runs <see cref="StoryValidator"/> and groups its violations by hunk; it has no
/// coverage rules of its own. If an earlier stage fails (schema, version, diff binding), coverage
/// was not evaluated and those violations are reported instead.
/// Exit codes: 0 fully covered, 1 not (or not evaluated), 2 usage or I/O error.
/// </summary>
internal static partial class CoverageCommand
{
    public const string Name = "coverage";
    public const int NotCoveredExitCode = 1;
    public const int UsageExitCode = 2;

    private static readonly HashSet<string> BlockingCodes =
    [
        ViolationCodes.Schema, ViolationCodes.Ver1, ViolationCodes.Diff1, ViolationCodes.Diff2, ViolationCodes.Diff3,
    ];

    public static Command Create(CliHost host)
    {
        var story = new Option<string?>("--story") { Description = "PrStory JSON file." };
        var snapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>). Only the author-visible partition is read." };
        var json = new Option<bool>("--json") { Description = "Machine-readable output." };
        var command = new Command(Name, "Report uncovered and double-covered hunks of a PrStory (from the validator). Exit 0 fully covered, 1 not, 2 usage or I/O error.");
        command.Options.Add(story);
        command.Options.Add(snapshot);
        command.Options.Add(json);
        command.SetAction(parseResult => Run(
            host,
            parseResult.GetValue(story),
            parseResult.GetValue(snapshot),
            parseResult.GetValue(json),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal sealed record Uncovered(string Id, string Path, string Unit, int UncoveredUnits, int TotalUnits);

    internal sealed record DoubleCovered(string Id, string Path, string Unit, int Units, IReadOnlyList<int> Changes);

    internal sealed record Report(
        bool Evaluated,
        int HunkTotal,
        IReadOnlyList<Uncovered> Uncovered,
        IReadOnlyList<DoubleCovered> DoubleCovered,
        IReadOnlyList<Violation> Unplaced,
        IReadOnlyList<Violation> Blocking,
        IReadOnlyList<Violation> Other)
    {
        public bool FullyCovered => Evaluated && Uncovered.Count == 0 && DoubleCovered.Count == 0 && Unplaced.Count == 0;
    }

    internal static int Run(CliHost host, string? storyPath, string? snapshot, bool asJson, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(storyPath) || string.IsNullOrEmpty(snapshot))
        {
            error.WriteLine("error: --story <file> and --snapshot <dir> are required.");
            error.WriteLine("usage: prtool coverage --story <file> --snapshot <dir> [--json]");
            return UsageExitCode;
        }

        try
        {
            AuthoringInput input = AuthoringInput.Open(host, snapshot);
            byte[] story = ReadStory(host, storyPath);
            ValidationResult result = StoryValidator.Instance.Validate(
                story,
                input.DiffBytes,
                input.Reader.PrRef,
                (side, path) => input.Reader.TryReadFile(side, path),
                input.ContextLookup);
            Report report = Build(input.Diff, result);

            if (asJson)
            {
                output.WriteLine(HunksCommand.Json(w => WriteJson(w, report)));
            }
            else
            {
                WriteText(output, report);
            }

            return report.FullyCovered ? 0 : NotCoveredExitCode;
        }
        catch (AuthoringInputException ex)
        {
            error.WriteLine(ex.Message);
            return UsageExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Store.SnapshotException)
        {
            error.WriteLine($"error: {ex.GetType().Name} at {storyPath}");
            return UsageExitCode;
        }
    }

    /// <summary>Groups the validator's violations into the coverage report. Pure; the diff only supplies paths and unit counts.</summary>
    internal static Report Build(ParsedDiff diff, ValidationResult result)
    {
        var unitCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (LineUnit unit in diff.LineUnits)
        {
            unitCounts[unit.HunkRef] = unitCounts.GetValueOrDefault(unit.HunkRef) + 1;
        }

        foreach (FileUnit unit in diff.FileUnits)
        {
            unitCounts[unit.FileRef] = 1;
        }

        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DiffFileEntry file in diff.Files)
        {
            string path = file.NewPath == DiffRefs.DevNull ? file.OldPath : file.NewPath;
            if (file.HasFileUnit)
            {
                paths[file.FileRef] = path;
            }

            foreach (DiffHunk hunk in file.Hunks)
            {
                paths[hunk.Ref] = path;
            }
        }

        Violation[] blocking = [.. result.Violations.Where(v => BlockingCodes.Contains(v.Code))];
        if (blocking.Length > 0)
        {
            return new Report(false, unitCounts.Count, [], [], [], blocking, []);
        }

        var uncovered = new Dictionary<string, int>(StringComparer.Ordinal);
        var doubled = new Dictionary<string, (int Units, SortedSet<int> Changes)>(StringComparer.Ordinal);
        var unplaced = new List<Violation>();
        var other = new List<Violation>();
        foreach (Violation v in result.Violations)
        {
            Match unit = UnitPattern().Match(v.Message);
            if (v.Code == ViolationCodes.Cov1 && unit.Success)
            {
                uncovered[unit.Groups["id"].Value] = uncovered.GetValueOrDefault(unit.Groups["id"].Value) + 1;
            }
            else if (v.Code == ViolationCodes.Cov2 && unit.Success)
            {
                string id = unit.Groups["id"].Value;
                (int units, SortedSet<int> changes) = doubled.TryGetValue(id, out var existing) ? existing : (0, []);
                foreach (Match index in ChangePattern().Matches(v.Pointer + " " + v.Message))
                {
                    changes.Add(int.Parse(index.Groups["n"].Value, CultureInfo.InvariantCulture));
                }

                doubled[id] = (units + 1, changes);
            }
            else if (v.Code == ViolationCodes.Grp8)
            {
                unplaced.Add(v);
            }
            else
            {
                other.Add(v);
            }
        }

        return new Report(
            true,
            unitCounts.Count,
            [.. uncovered.Select(kv => new Uncovered(kv.Key, paths.GetValueOrDefault(kv.Key, string.Empty), UnitName(kv.Key), kv.Value, unitCounts.GetValueOrDefault(kv.Key)))],
            [.. doubled.Select(kv => new DoubleCovered(kv.Key, paths.GetValueOrDefault(kv.Key, string.Empty), UnitName(kv.Key), kv.Value.Units, [.. kv.Value.Changes]))],
            unplaced,
            [],
            other);
    }

    private static string UnitName(string id) => id.StartsWith(DiffRefs.FileRefPrefix, StringComparison.Ordinal) ? "file" : "hunk";

    private static byte[] ReadStory(CliHost host, string path)
    {
        string full = Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, host.CurrentDirectory());
        using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!stream.CanSeek || stream.Length > ValidateCommand.MaxDocumentBytes)
        {
            throw new IOException("not a regular file within the size cap");
        }

        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static void WriteText(TextWriter output, Report r)
    {
        if (!r.Evaluated)
        {
            output.WriteLine("coverage not evaluated: the story fails an earlier validation stage. Fix these first:");
            foreach (Violation v in r.Blocking)
            {
                output.WriteLine("  " + v);
            }

            return;
        }

        int bad = r.Uncovered.Select(u => u.Id).Union(r.DoubleCovered.Select(d => d.Id)).Count();
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{r.HunkTotal - bad} of {r.HunkTotal} units fully covered; {r.Uncovered.Count} uncovered, {r.DoubleCovered.Count} double-covered, {r.Unplaced.Count} change(s) in no group."));
        if (r.Uncovered.Count > 0)
        {
            output.WriteLine("uncovered:");
            foreach (Uncovered u in r.Uncovered)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {u.Id}\t{u.Path}\t{u.UncoveredUnits} of {u.TotalUnits} line units"));
            }
        }

        if (r.DoubleCovered.Count > 0)
        {
            output.WriteLine("double-covered:");
            foreach (DoubleCovered d in r.DoubleCovered)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {d.Id}\t{d.Path}\t{d.Units} line units; changes {string.Join(", ", d.Changes)}"));
            }
        }

        foreach (Violation v in r.Unplaced)
        {
            output.WriteLine("unplaced: " + v);
        }

        if (r.Other.Count > 0)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"note: {r.Other.Count} other validator violation(s); run prtool validate for them."));
        }
    }

    private static void WriteJson(Utf8JsonWriter w, Report r)
    {
        w.WriteStartObject();
        w.WriteBoolean("covered", r.FullyCovered);
        w.WriteBoolean("evaluated", r.Evaluated);
        w.WriteNumber("units", r.HunkTotal);
        w.WriteNumber("uncoveredCount", r.Uncovered.Count);
        w.WriteNumber("doubleCoveredCount", r.DoubleCovered.Count);
        w.WriteStartArray("uncovered");
        foreach (Uncovered u in r.Uncovered)
        {
            w.WriteStartObject();
            w.WriteString("id", u.Id);
            w.WriteString("unit", u.Unit);
            w.WriteString("path", u.Path);
            w.WriteNumber("uncoveredLineUnits", u.UncoveredUnits);
            w.WriteNumber("totalLineUnits", u.TotalUnits);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("doubleCovered");
        foreach (DoubleCovered d in r.DoubleCovered)
        {
            w.WriteStartObject();
            w.WriteString("id", d.Id);
            w.WriteString("unit", d.Unit);
            w.WriteString("path", d.Path);
            w.WriteNumber("lineUnits", d.Units);
            w.WriteStartArray("changeIndexes");
            foreach (int c in d.Changes)
            {
                w.WriteNumberValue(c);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        w.WriteEndArray();
        WriteViolations(w, "unplaced", r.Unplaced);
        WriteViolations(w, "blocking", r.Blocking);
        WriteViolations(w, "otherViolations", r.Other);
        w.WriteEndObject();
    }

    private static void WriteViolations(Utf8JsonWriter w, string name, IReadOnlyList<Violation> violations)
    {
        w.WriteStartArray(name);
        foreach (Violation v in violations)
        {
            w.WriteStartObject();
            w.WriteString("code", v.Code);
            w.WriteString("pointer", v.Pointer);
            w.WriteString("message", v.Message);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    [GeneratedRegex(@"(?:line unit \((?<id>h1-[0-9a-f]{16}), |file unit (?<id>f1-[0-9a-f]{16}))", RegexOptions.CultureInvariant)]
    private static partial Regex UnitPattern();

    [GeneratedRegex(@"/changes/(?<n>[0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ChangePattern();
}
