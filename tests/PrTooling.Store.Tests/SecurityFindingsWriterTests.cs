using System.Text.Json;
using System.Text.RegularExpressions;
using PrTooling.Redaction;

namespace PrTooling.Store.Tests;

/// <summary>
/// security-findings.json is exactly redaction-spec §6 (design review c31282c6): the field set is
/// read from the §6 example in the spec itself, so the writer cannot add a field (a value, or a
/// column) without the spec changing first. Enum mappings get one row per member (RA-2).
/// </summary>
public sealed partial class SecurityFindingsWriterTests
{
    private static SecretFinding Finding(
        string id = "F-0001",
        string category = "AZURE_STORAGE_KEY",
        Severity severity = Severity.Critical,
        DiffSide side = DiffSide.Head,
        DiffChange change = DiffChange.Added,
        string path = "src/Foo/appsettings.json",
        int line = 42,
        string detector = "tok.azure-storage-key",
        string placeholder = "3f1a9c0e") =>
        new(id, category, severity, detector, path, side, line, change, placeholder);

    private static JsonElement Write(IReadOnlyList<SecretFinding> findings, IReadOnlyList<ExcludedFile>? excluded = null)
    {
        byte[] bytes = SecurityFindingsWriter.Write(Synthetic.PrRef, "1.0.0", Synthetic.FetchedAt, findings, excluded ?? []);
        using JsonDocument document = JsonDocument.Parse(bytes);
        return document.RootElement.Clone();
    }

    /// <summary>The ```json block in redaction-spec §6. Fails closed if the section or block is missing.</summary>
    private static JsonElement SpecExample()
    {
        string spec = File.ReadAllText(Path.Combine(RepoRoot.Path, "docs", "security", "redaction-spec.md"));
        Match section = SectionSix().Match(spec);
        Assert.True(section.Success, "redaction-spec §6 not found");
        Match block = JsonBlock().Match(section.Value);
        Assert.True(block.Success, "redaction-spec §6 has no json block");
        using JsonDocument document = JsonDocument.Parse(block.Groups[1].Value, new JsonDocumentOptions { AllowDuplicateProperties = false });
        return document.RootElement.Clone();
    }

    private static string[] Keys(JsonElement element) =>
        element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Top_level_fields_equal_the_spec_example()
    {
        JsonElement spec = SpecExample();
        Assert.Equal(Keys(spec), Keys(Write([Finding()], [new ExcludedFile("a.pfx", DiffSide.Head, "key-material-extension")])));
    }

    [Fact]
    public void Pr_fields_equal_the_spec_example()
    {
        Assert.Equal(Keys(SpecExample().GetProperty("pr")), Keys(Write([]).GetProperty("pr")));
    }

    [Fact]
    public void Finding_fields_equal_the_spec_example_with_no_value_and_no_column()
    {
        string[] written = Keys(Write([Finding()]).GetProperty("findings")[0]);
        Assert.Equal(Keys(SpecExample().GetProperty("findings")[0]), written);
        Assert.DoesNotContain(written, k => k.Contains("value", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(written, k => k.Contains("col", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(written, k => k.Contains("offset", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Excluded_file_fields_equal_the_spec_example()
    {
        JsonElement written = Write([], [new ExcludedFile("tests/certs/client.pfx", DiffSide.Head, "key-material-extension")]);
        Assert.Equal(Keys(SpecExample().GetProperty("excludedFiles")[0]), Keys(written.GetProperty("excludedFiles")[0]));
    }

    [Fact]
    public void The_spec_example_finding_is_reproduced_exactly()
    {
        JsonElement spec = SpecExample().GetProperty("findings")[0];
        JsonElement written = Write([Finding(category: "AZURE_STORAGE_CONNSTR", detector: "cs.accountkey")]).GetProperty("findings")[0];
        foreach (JsonProperty p in spec.EnumerateObject())
        {
            Assert.Equal(p.Value.ToString(), written.GetProperty(p.Name).ToString());
        }
    }

    [Theory]
    [InlineData(DiffSide.Base, "base")]
    [InlineData(DiffSide.Head, "head")]
    public void Side_maps_to_the_schema_name(DiffSide side, string expected)
    {
        Assert.Equal(expected, Write([Finding(side: side)]).GetProperty("findings")[0].GetProperty("side").GetString());
        Assert.Equal(expected, Write([], [new ExcludedFile("a.pfx", side, "binary")]).GetProperty("excludedFiles")[0].GetProperty("side").GetString());
    }

    [Theory]
    [InlineData(Severity.Critical, "CRITICAL")]
    [InlineData(Severity.High, "HIGH")]
    [InlineData(Severity.Medium, "MEDIUM")]
    [InlineData(Severity.Low, "LOW")]
    [InlineData(Severity.Info, "INFO")]
    public void Severity_maps_to_the_schema_name(Severity severity, string expected) =>
        Assert.Equal(expected, Write([Finding(severity: severity)]).GetProperty("findings")[0].GetProperty("severity").GetString());

    [Theory]
    [InlineData(DiffChange.Added, "added")]
    [InlineData(DiffChange.Removed, "removed")]
    [InlineData(DiffChange.Context, "context")]
    [InlineData(DiffChange.FileOnly, "file-only")]
    public void DiffChange_maps_to_the_schema_name(DiffChange change, string expected) =>
        Assert.Equal(expected, Write([Finding(change: change)]).GetProperty("findings")[0].GetProperty("diffChange").GetString());

    [Fact]
    public void An_out_of_range_side_is_refused_in_a_finding() =>
        Assert.Throws<SnapshotException>(() => Write([Finding(side: (DiffSide)2)]));

    [Fact]
    public void An_out_of_range_side_is_refused_in_an_excluded_file() =>
        Assert.Throws<SnapshotException>(() => Write([], [new ExcludedFile("a.pfx", (DiffSide)2, "binary")]));

    [Fact]
    public void An_out_of_range_severity_is_refused() =>
        Assert.Throws<SnapshotException>(() => Write([Finding(severity: (Severity)9)]));

    [Fact]
    public void An_out_of_range_diff_change_is_refused() =>
        Assert.Throws<SnapshotException>(() => Write([Finding(change: (DiffChange)9)]));

    [Fact]
    public void Counts_are_derived_per_category()
    {
        JsonElement counts = Write(
        [
            Finding(id: "F-0001", category: "EMAIL"),
            Finding(id: "F-0002", category: "AZURE_STORAGE_KEY"),
            Finding(id: "F-0003", category: "EMAIL"),
        ]).GetProperty("counts");
        Assert.Equal(["AZURE_STORAGE_KEY", "EMAIL"], Keys(counts));
        Assert.Equal(1, counts.GetProperty("AZURE_STORAGE_KEY").GetInt32());
        Assert.Equal(2, counts.GetProperty("EMAIL").GetInt32());
    }

    [Fact]
    public void Header_values_are_written()
    {
        JsonElement root = Write([]);
        Assert.Equal("1", root.GetProperty("schemaVersion").GetString());
        Assert.Equal("1.0.0", root.GetProperty("redactionPolicyVersion").GetString());
        Assert.Equal("2026-12-09T12:00:00Z", root.GetProperty("scannedAt").GetString());
        Assert.Equal(Synthetic.HeadSha, root.GetProperty("pr").GetProperty("headSha").GetString());
        Assert.Equal(42, root.GetProperty("pr").GetProperty("number").GetInt32());
    }

    public static TheoryData<SecretFinding> InvalidFindings() =>
    [
        Finding(id: "F-1"),
        Finding(id: "X-0001"),
        Finding(category: "lower_case"),
        Finding(detector: "Tok.Bad"),
        Finding(path: "../x"),
        Finding(line: 0),
        Finding(placeholder: "3F1A9C0E"),
        Finding(placeholder: "3f1a9c0e\n"),
    ];

    [Theory]
    [MemberData(nameof(InvalidFindings))]
    public void A_finding_that_breaks_its_schema_rule_is_refused(SecretFinding finding) =>
        Assert.Throws<SnapshotException>(() => Write([finding]));

    [Fact]
    public void A_duplicate_finding_id_is_refused() =>
        Assert.Throws<SnapshotException>(() => Write([Finding(), Finding()]));

    [Theory]
    [InlineData("Key-Material")]
    [InlineData("reason\n")]
    public void An_excluded_file_reason_that_breaks_its_rule_is_refused(string reason) =>
        Assert.Throws<SnapshotException>(() => Write([], [new ExcludedFile("a.pfx", DiffSide.Head, reason)]));

    [GeneratedRegex(@"^## 6\..*?(?=^## 7\.)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex SectionSix();

    [GeneratedRegex(@"```json\s*\n(.*?)\n\s*```", RegexOptions.Singleline)]
    private static partial Regex JsonBlock();
}
