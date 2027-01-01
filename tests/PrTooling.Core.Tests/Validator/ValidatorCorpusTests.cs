using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PrTooling.Core.Validation;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// WI-10: checks the validator case corpus itself (coverage of every INV-* code, layout, synthetic data),
/// and runs every case through the WI-04 validator.
/// </summary>
public sealed partial class ValidatorCorpusTests
{
    /// <summary>
    /// Codes that cannot have a negative case, with the reason. Each entry is re-checked by
    /// <see cref="Exempt_codes_are_documented_and_still_have_no_negative_case"/> so the list cannot go stale.
    /// </summary>
    private static readonly Dictionary<string, string> ExemptCodes = new(StringComparer.Ordinal)
    {
        ["INV-RS-4"] = "Consumer rule, not a validator check: schema README §8, paragraph \"Consumer rule INV-RS-4\" (ReviewState validation has no head-SHA input, §9.1, so no document violates it and the validator never reports it). Exempted by M0-plan WI-10.",
    };

    private static readonly string[] Sides = ["base", "head"];

    private const string ExamplePrefix = "pr://example-org/example-repo/";

    public static TheoryData<string> CaseNames => new(ValidatorCorpus.CaseNames);

    /// <summary>One test per corpus case; a failure names each check that broke (see <see cref="CaseChecks"/>).</summary>
    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Case_passes_every_corpus_check(string name) => CaseChecks.RunAll(
        name,
        ("well formed", () => CheckWellFormed(name)),
        ("malformed flag matches the document bytes", () => CheckMalformedFlagMatchesTheDocumentBytes(name)),
        ("placeholder identifiers only", () => CheckUsesOnlyPlaceholderIdentifiers(name)),
        ("validator reports the expected violations", () => CheckValidatorReportsTheExpectedViolations(name)),
        ("duplicate members where the name says", () => DuplicateMemberCorpusTests.CheckDuplicateMembersAppearWhereTheCaseNameSays(name)),
        ("derivation and expected codes", () => ContractCaseDerivationTests.CheckDerivation(name)));

    [Fact]
    public void Documented_codes_are_found_in_the_schema_readme()
    {
        // Guards the README parser: if the regex stopped matching, the coverage test would pass vacuously.
        Assert.Contains("INV-SCHEMA", ValidatorCorpus.DocumentedCodes);
        Assert.Contains("INV-VER-1", ValidatorCorpus.DocumentedCodes);
        Assert.Contains("INV-COV-7", ValidatorCorpus.DocumentedCodes);
        Assert.Contains("INV-RS-4", ValidatorCorpus.DocumentedCodes);
        Assert.True(ValidatorCorpus.DocumentedCodes.Count >= 35, $"Only {ValidatorCorpus.DocumentedCodes.Count} codes found in the schema README.");
    }

    [Fact]
    public void Every_documented_code_has_a_positive_and_a_negative_case()
    {
        // WI-10 acceptance (a).
        IReadOnlyList<ValidatorCase> cases = ValidatorCorpus.LoadAll();
        var negative = cases.SelectMany(c => c.ExpectedViolations.Select(v => v.Code)).ToHashSet(StringComparer.Ordinal);
        var positive = cases.Where(c => c.IsPositive).SelectMany(c => c.Exercises).ToHashSet(StringComparer.Ordinal);

        string[] missing = ValidatorCorpus.DocumentedCodes
            .Where(code => !ExemptCodes.ContainsKey(code))
            .SelectMany(code => new[]
            {
                negative.Contains(code) ? null : $"{code}: no negative case",
                positive.Contains(code) ? null : $"{code}: no positive case",
            })
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void Exempt_codes_are_documented_and_still_have_no_negative_case()
    {
        var negative = ValidatorCorpus.LoadAll().SelectMany(c => c.ExpectedViolations.Select(v => v.Code)).ToHashSet(StringComparer.Ordinal);
        foreach (string code in ExemptCodes.Keys)
        {
            Assert.Contains(code, ValidatorCorpus.DocumentedCodes);
            Assert.DoesNotContain(code, negative);
        }
    }

    [Fact]
    public void Every_code_used_by_a_case_is_documented()
    {
        string[] unknown = ValidatorCorpus.LoadAll()
            .SelectMany(c => c.ExpectedViolations.Select(v => v.Code).Concat(c.Exercises).Select(code => (c.Name, code)))
            .Where(x => !ValidatorCorpus.DocumentedCodes.Contains(x.code))
            .Select(x => $"{x.Name}: {x.code}")
            .ToArray();

        Assert.Empty(unknown);
    }

    [Fact]
    public void Valid_example_case_matches_the_schema_examples()
    {
        // The corpus copies the README example (minus "$schema"); fail if the example changes without the case.
        string examples = Path.Combine(ValidatorCorpus.RepoRoot, "docs", "schema", "examples");
        ValidatorCase story = ValidatorCorpus.Load("valid-example");
        ValidatorCase reviewState = ValidatorCorpus.Load("valid-reviewstate-example");

        Assert.Equal(File.ReadAllBytes(Path.Combine(examples, "prstory.example.diff")), File.ReadAllBytes(story.DiffPath));
        Assert.Equal(File.ReadAllBytes(Path.Combine(examples, "prstory.example.diff")), File.ReadAllBytes(reviewState.DiffPath));
        AssertSameJsonIgnoringSchema(Path.Combine(examples, "prstory.example.json"), story.DocumentPath);
        AssertSameJsonIgnoringSchema(Path.Combine(examples, "reviewstate.example.json"), reviewState.DocumentPath);
    }

    private static void CheckWellFormed(string name)
    {
        ValidatorCase c = ValidatorCorpus.Load(name);

        Assert.False(string.IsNullOrWhiteSpace(c.Description), "case.json needs a description.");
        if (c.IsPositive)
        {
            Assert.NotEmpty(c.Exercises);
        }

        if (c.Kind == CaseDocumentKind.Story)
        {
            Assert.True(File.Exists(c.DiffPath), $"A story case needs {ValidatorCorpus.DiffFile}.");
        }

        foreach (ExpectedViolation v in c.ExpectedViolations)
        {
            Assert.True(v.Pointer is null || v.Pointer.Length == 0 || v.Pointer.StartsWith('/'), $"{v.Code}: pointer '{v.Pointer}' is not an RFC 6901 JSON Pointer.");
        }

        string[] allowed = [ValidatorCorpus.StoryFile, ValidatorCorpus.ReviewStateFile, ValidatorCorpus.DiffFile, ValidatorCorpus.ExpectedFile, ValidatorCorpus.CaseFile, ValidatorCorpus.SnapshotFile];
        string[] unexpectedFiles = Directory.EnumerateFiles(c.Directory).Select(Path.GetFileName).OfType<string>().Where(f => !allowed.Contains(f, StringComparer.Ordinal)).ToArray();
        Assert.Empty(unexpectedFiles);

        string[] subdirectories = Directory.EnumerateDirectories(c.Directory).Select(Path.GetFileName).OfType<string>().ToArray();
        Assert.All(subdirectories, d => Assert.Contains(d, new[] { ValidatorCorpus.FilesDirectoryName, ValidatorCorpus.ContextDirectoryName }));
        if (Directory.Exists(c.FilesDirectory))
        {
            Assert.All(Directory.EnumerateDirectories(c.FilesDirectory).Select(Path.GetFileName), side => Assert.Contains(side, Sides));
            Assert.Empty(Directory.EnumerateFiles(c.FilesDirectory));
        }

        // The snapshot must at least be JSON. The document's well-formedness is checked on its raw bytes by
        // Malformed_flag_matches_the_document_bytes; shape errors are the validator's job (INV-SCHEMA cases).
        if (File.Exists(c.SnapshotPath))
        {
            using JsonDocument snapshot = JsonDocument.Parse(File.ReadAllText(c.SnapshotPath));
            Assert.Equal(JsonValueKind.Object, snapshot.RootElement.GetProperty("prRef").ValueKind);
        }
    }

    private static void CheckMalformedFlagMatchesTheDocumentBytes(string name)
    {
        // WI-10 acceptance (d), README §9.5: the §9.2 well-formedness definition is applied to the raw file bytes,
        // never to File.ReadAllText, which replaces invalid UTF-8 and strips a BOM and so would hide the fault.
        ValidatorCase c = ValidatorCorpus.Load(name);
        string? fault = WellFormedness.Fault(File.ReadAllBytes(c.DocumentPath));
        Assert.Empty(ValidatorCorpus.MalformedFlagProblems(c.Malformed, fault, c.ExpectedViolations));
    }

    public static TheoryData<string, bool, string?, string[], bool> MalformedFlagRows => new()
    {
        // description, flagged, well-formedness fault, expected entries (code@pointer, or code alone), accepted
        { "unflagged and well formed", false, null, ["INV-COV-1"], true },
        { "unflagged positive and well formed", false, null, [], true },
        { "unflagged but malformed", false, "bad", ["INV-SCHEMA@"], false },
        { "flagged but well formed", true, null, ["INV-SCHEMA@"], false },
        { "flagged, malformed, one INV-SCHEMA at \"\"", true, "bad", ["INV-SCHEMA@"], true },
        { "flagged, malformed, one INV-SCHEMA without pointer", true, "bad", ["INV-SCHEMA"], true },
        { "flagged and positive", true, "bad", [], false },
        { "flagged with two INV-SCHEMA entries", true, "bad", ["INV-SCHEMA@", "INV-SCHEMA"], false },
        { "flagged with INV-SCHEMA and INV-VER-1", true, "bad", ["INV-SCHEMA@", "INV-VER-1@/schemaVersion"], false },
        { "flagged with INV-VER-1 only", true, "bad", ["INV-VER-1@/schemaVersion"], false },
        { "flagged with one INV-VER-1 at \"\" (wrong code only)", true, "bad", ["INV-VER-1@"], false },
        { "flagged with one INV-VER-1 without pointer (wrong code only)", true, "bad", ["INV-VER-1"], false },
        { "flagged with a non-root pointer", true, "bad", ["INV-SCHEMA@/schemaVersion"], false },
    };

    [Theory]
    [MemberData(nameof(MalformedFlagRows))]
    public void Malformed_flag_rule_holds_both_ways(string description, bool flagged, string? fault, string[] expected, bool accepted)
    {
        // README §9.5, one row per clause, so dropping any single clause fails exactly the rows that need it.
        ExpectedViolation[] entries = [.. expected.Select(e => e.Split('@') is [var code, var pointer] ? new ExpectedViolation(code, pointer) : new ExpectedViolation(e, null))];
        IReadOnlyList<string> problems = ValidatorCorpus.MalformedFlagProblems(flagged, fault, entries);
        Assert.True(accepted == (problems.Count == 0), $"{description}: problems [{string.Join("; ", problems)}]");
    }

    private static void CheckUsesOnlyPlaceholderIdentifiers(string name)
    {
        // WI-10 acceptance (b), public-repository rule: every case is synthetic. This is a tripwire, not proof:
        // a real prRef or pr:// link pasted into a case fails here.
        ValidatorCase c = ValidatorCorpus.Load(name);
        string text = Encoding.UTF8.GetString(File.ReadAllBytes(c.DocumentPath));
        if (c.Malformed)
        {
            // A malformed document cannot be parsed, so check every owner and repo member as text instead.
            Assert.All(OwnerOrRepoMember().Matches(text), m => Assert.Equal(m.Groups[1].Value == "owner" ? "example-org" : "example-repo", m.Groups[2].Value));
        }
        else
        {
            AssertPlaceholderPrRef(c.DocumentPath);
        }

        if (File.Exists(c.SnapshotPath))
        {
            AssertPlaceholderPrRef(c.SnapshotPath);
        }

        for (int i = text.IndexOf("pr://", StringComparison.Ordinal); i >= 0; i = text.IndexOf("pr://", i + 1, StringComparison.Ordinal))
        {
            Assert.True(string.CompareOrdinal(text, i, ExamplePrefix, 0, ExamplePrefix.Length) == 0, $"pr:// link at offset {i} does not use the placeholder owner/repo.");
        }
    }

    private static void CheckValidatorReportsTheExpectedViolations(string name)
    {
        // WI-10 acceptance (c) and WI-04 acceptance (a): every case is green. Inputs per case (README §9.5):
        // the raw document bytes, diff.patch bytes, the snapshot.json prRef (optional) and the files/<side>/<path> lookup.
        ValidatorCase c = ValidatorCorpus.Load(name);
        IReadOnlyList<Violation> violations = CorpusRunner.Run(c).Violations;

        IReadOnlyList<string> mismatches = ViolationMatcher.Mismatches(
            c.ExpectedViolations,
            violations.Select(v => new ActualViolation(v.Code, v.Pointer)).ToArray());

        Assert.True(mismatches.Count == 0, $"{c.Name}: {string.Join("; ", mismatches)}\nreported:\n{string.Join("\n", violations)}");
    }

    [GeneratedRegex("\"(owner|repo)\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerOrRepoMember();

    private static void AssertPlaceholderPrRef(string path)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(path));
        if (!json.RootElement.TryGetProperty("prRef", out JsonElement prRef))
        {
            return; // schema-shape cases may drop prRef; nothing to check
        }

        Assert.Equal("example-org", prRef.GetProperty("owner").GetString());
        Assert.Equal("example-repo", prRef.GetProperty("repo").GetString());
    }

    private static void AssertSameJsonIgnoringSchema(string expectedPath, string actualPath)
    {
        JsonObject expected = JsonNode.Parse(File.ReadAllText(expectedPath))!.AsObject();
        expected.Remove("$schema");
        JsonNode actual = JsonNode.Parse(File.ReadAllText(actualPath))!;
        Assert.True(JsonNode.DeepEquals(expected, actual), $"{actualPath} differs from {expectedPath} (ignoring $schema).");
    }
}
