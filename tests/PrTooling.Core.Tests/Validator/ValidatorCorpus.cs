using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrTooling.Core.Tests.Validator;

/// <summary>Which document a case validates.</summary>
internal enum CaseDocumentKind
{
    Story,
    ReviewState,
}

/// <summary>One case directory under fixtures/synthetic/validator/ (layout in that directory's README.md).</summary>
internal sealed class ValidatorCase
{
    public required string Name { get; init; }

    public required string Directory { get; init; }

    public required CaseDocumentKind Kind { get; init; }

    public required string Description { get; init; }

    public required IReadOnlyList<string> Exercises { get; init; }

    public required IReadOnlyList<ExpectedViolation> ExpectedViolations { get; init; }

    public bool IsPositive => ExpectedViolations.Count == 0;

    public string DocumentPath => Path.Combine(Directory, Kind == CaseDocumentKind.Story ? ValidatorCorpus.StoryFile : ValidatorCorpus.ReviewStateFile);

    public string DiffPath => Path.Combine(Directory, ValidatorCorpus.DiffFile);

    public string SnapshotPath => Path.Combine(Directory, ValidatorCorpus.SnapshotFile);

    public string FilesDirectory => Path.Combine(Directory, ValidatorCorpus.FilesDirectoryName);

    public override string ToString() => Name;
}

/// <summary>Loads the WI-10 validator case corpus and the INV-* code list from the schema README.</summary>
internal static partial class ValidatorCorpus
{
    public const string StoryFile = "story.json";
    public const string ReviewStateFile = "reviewstate.json";
    public const string DiffFile = "diff.patch";
    public const string ExpectedFile = "expected.json";
    public const string CaseFile = "case.json";
    public const string SnapshotFile = "snapshot.json";
    public const string FilesDirectoryName = "files";

    public static string RepoRoot { get; } = FindRoot();

    public static string CasesRoot => Path.Combine(RepoRoot, "fixtures", "synthetic", "validator");

    public static string SchemaReadme => Path.Combine(RepoRoot, "docs", "schema", "README.md");

    /// <summary>Every case directory name, sorted ordinally.</summary>
    public static IReadOnlyList<string> CaseNames { get; } =
        System.IO.Directory.EnumerateDirectories(CasesRoot)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Every validator code named in docs/schema/README.md: INV-SCHEMA plus each INV-AREA-N.
    /// Read from the README so a new invariant without cases fails the coverage test.
    /// </summary>
    public static IReadOnlySet<string> DocumentedCodes { get; } =
        CodePattern().Matches(File.ReadAllText(SchemaReadme))
            .Select(m => m.Value)
            .ToHashSet(StringComparer.Ordinal);

    public static ValidatorCase Load(string name)
    {
        string directory = Path.Combine(CasesRoot, name);
        bool hasStory = File.Exists(Path.Combine(directory, StoryFile));
        bool hasReviewState = File.Exists(Path.Combine(directory, ReviewStateFile));
        if (hasStory == hasReviewState)
        {
            throw new InvalidDataException($"{name}: needs exactly one of {StoryFile} or {ReviewStateFile}.");
        }

        using JsonDocument meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, CaseFile)));
        using JsonDocument expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, ExpectedFile)));

        string[] exercises = meta.RootElement.TryGetProperty("exercises", out JsonElement ex)
            ? ex.EnumerateArray().Select(e => e.GetString() ?? throw new InvalidDataException($"{name}: null in exercises.")).ToArray()
            : [];

        ExpectedViolation[] violations = expected.RootElement.GetProperty("violations").EnumerateArray()
            .Select(v => new ExpectedViolation(
                v.GetProperty("code").GetString() ?? throw new InvalidDataException($"{name}: null code."),
                v.TryGetProperty("pointer", out JsonElement p) ? p.GetString() : null))
            .ToArray();

        return new ValidatorCase
        {
            Name = name,
            Directory = directory,
            Kind = hasStory ? CaseDocumentKind.Story : CaseDocumentKind.ReviewState,
            Description = meta.RootElement.GetProperty("description").GetString() ?? string.Empty,
            Exercises = exercises,
            ExpectedViolations = violations,
        };
    }

    public static IReadOnlyList<ValidatorCase> LoadAll() => CaseNames.Select(Load).ToArray();

    [GeneratedRegex(@"\bINV-(?:SCHEMA|[A-Z]+-[0-9]+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not find PrTooling.slnx above the test output directory.");
    }
}
