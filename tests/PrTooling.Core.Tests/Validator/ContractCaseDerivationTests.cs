using System.Text;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// WI-10 acceptance (d) and (e): the malformed-input and WI-04 contract-point cases. Each case is its base case's
/// document with one stated edit (RA-2: one fault per case), and expects the codes the schema README gives for that
/// fault. Pinning the bytes means a case that loses its fault, or gains a second one, fails here before any
/// validator runs.
/// </summary>
public sealed class ContractCaseDerivationTests
{
    private const string Example = "valid-example-1-1";
    private const string ReviewStateExample = "valid-reviewstate-example";
    private const string MiscFileUnits = "valid-misc-file-units";
    private const string V1 = "\"schemaVersion\": \"1.1\",";
    private const string VRs = "\"schemaVersion\": \"1.0\",";
    private const string V2 = "\"schemaVersion\": \"2.0\",";
    private const string Reason = "\"reason\": \"Logging only.\"";
    private const string Notes = "\"notes\": \"Test file line 22 (blank) intentionally not marked.\"";
    private const string Order = "\"order\": 1,";
    private const string GeneratedAt = "\"generatedAt\": \"2026-12-09T12:00:00Z\",";

    // valid-misc-file-units with bin/tool.dat turned into a binary added file. Fingerprint and f1- ref come from
    // the README section 4 algorithm, computed by an independent script that reproduces every README vector.
    private const string MiscFingerprint = "dfp1-afa930894868af0f2764259f28912718c5031bbbe50fcc0ba1f5052b745d16d9";
    private const string BinaryAddFingerprint = "dfp1-d5636e95938bdb0c11df283cc6a499a2c65149f9e5c744fb85d064fc1c7882da";
    private const string BinaryModifyRef = "\"hunkRef\": \"f1-4cdb578af4b2fa87\",\n      \"kind\": \"modify\",";
    private const string BinaryAddRef = "\"hunkRef\": \"f1-57f28f5d52899a57\",\n      \"kind\": \"add\",";

    private static readonly Edit BinaryAddDiff = Replace(
        "index 4444444..5555555 100644\nBinary files a/bin/tool.dat and b/bin/tool.dat differ\n",
        "new file mode 100644\nindex 0000000..5555555\nBinary files /dev/null and b/bin/tool.dat differ\n");

    private static readonly Edit BinaryAddStory = Then(Replace(MiscFingerprint, BinaryAddFingerprint), Replace(BinaryModifyRef, BinaryAddRef));

    private static readonly Dictionary<string, Derivation> Cases = new(StringComparer.Ordinal)
    {
        // (d) Malformed input, README 9.2 "Well-formed input": exactly one INV-SCHEMA at "", stage 1 silent.
        ["ver-1-truncated-unsupported-version"] = new(Example, Then(Replace(V1, V2), TruncateAfter(V2 + "\n")), ["INV-SCHEMA@"]),
        ["schema-trailing-junk-after-object"] = new(Example, Replace("\n}\n", "\n}x\n", last: true), ["INV-SCHEMA@"]),
        ["schema-two-root-values"] = new(Example, Append("{}\n"), ["INV-SCHEMA@"]),
        ["schema-empty-input"] = new(Example, _ => [], ["INV-SCHEMA@"]),
        ["schema-invalid-utf8-in-string"] = new(Example, Then(Replace(V1, V2), Replace(Bytes("Logging only."), [.. Bytes("Logging"), 0xFF, .. Bytes(" only.")])), ["INV-SCHEMA@"]),
        ["rs-ver-1-truncated-unsupported-version"] = new(ReviewStateExample, Then(Replace(VRs, V2), TruncateAfter(V2 + "\n")), ["INV-SCHEMA@"]),
        ["rs-schema-trailing-junk-after-object"] = new(ReviewStateExample, Replace("\n}\n", "\n}x\n", last: true), ["INV-SCHEMA@"]),
        ["rs-schema-two-root-values"] = new(ReviewStateExample, Append("{}\n"), ["INV-SCHEMA@"]),
        ["rs-schema-empty-input"] = new(ReviewStateExample, _ => [], ["INV-SCHEMA@"]),
        ["rs-schema-invalid-utf8-in-string"] = new(ReviewStateExample, Then(Replace(VRs, V2), Replace(Bytes("line 22"), [.. Bytes("line"), 0xFF, .. Bytes(" 22")])), ["INV-SCHEMA@"]),

        // (e) Unpaired surrogate escapes, README 9.2 stage 2 first bullet.
        ["schema-lone-high-surrogate-escape"] = new(Example, Replace(Reason, Reason[..^1] + "\\ud800\""), ["INV-SCHEMA@"]),
        ["schema-lone-low-surrogate-escape"] = new(Example, Replace(Reason, Reason[..^1] + "\\udc00\""), ["INV-SCHEMA@"]),
        ["schema-reversed-surrogate-pair-escape"] = new(Example, Replace(Reason, Reason[..^1] + "\\udc00\\ud800\""), ["INV-SCHEMA@"]),
        ["ver-1-lone-surrogate-escape-at-newer-version"] = new(Example, Then(Replace(V1, V2), Replace(Reason, Reason[..^1] + "\\ud800\"")), ["INV-VER-1@/schemaVersion"]),
        ["valid-surrogate-pair-escape"] = new(Example, Replace(Reason, Reason[..^1] + "\\ud83d\\ude00\""), []),
        ["rs-schema-lone-high-surrogate-escape"] = new(ReviewStateExample, Replace(Notes, Notes[..^1] + "\\ud800\""), ["INV-SCHEMA@"]),
        ["rs-ver-1-lone-surrogate-escape-at-newer-version"] = new(ReviewStateExample, Then(Replace(VRs, V2), Replace(Notes, Notes[..^1] + "\\ud800\"")), ["INV-VER-1@/schemaVersion"]),

        // (e) A nested duplicate member is a stage-2 fault, so at 2.0 stage 1 reports and stops.
        ["ver-1-duplicate-member-nested-newer-version"] = new("schema-duplicate-member-nested", Replace(V1, V2), ["INV-VER-1@/schemaVersion"]),

        // (e) Typed values, README 9.2 stage 2 second bullet: INV-SCHEMA at the value's pointer.
        ["schema-integer-with-fraction"] = new(Example, Replace(Order, "\"order\": 7.0,"), ["INV-SCHEMA@/groups/2/order"]),
        ["schema-integer-with-exponent"] = new(Example, Replace(Order, "\"order\": 7e0,"), ["INV-SCHEMA@/groups/2/order"]),
        ["schema-integer-above-int32"] = new(Example, Replace(Order, "\"order\": 2147483648,"), ["INV-SCHEMA@/groups/2/order"]),
        ["schema-date-time-date-only"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"2026-12-09\","), ["INV-SCHEMA@/generatedAt"]),
        ["schema-date-time-without-offset"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"2026-12-09T12:00:00\","), ["INV-SCHEMA@/generatedAt"]),
        ["schema-date-time-without-seconds"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"2026-12-09T12:00Z\","), ["INV-SCHEMA@/generatedAt"]),
        ["schema-date-time-hour-24"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"2026-12-09T24:00:00Z\","), ["INV-SCHEMA@/generatedAt"]),
        ["schema-date-time-lowercase-t"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"2026-12-09t12:00:00Z\","), ["INV-SCHEMA@/generatedAt"]),
        ["schema-date-time-eight-digit-fraction"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"2026-12-09T12:00:00.12345678Z\","), ["INV-SCHEMA@/generatedAt"]),
        ["schema-date-time-offset-past-14-hours"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"2026-12-09T12:00:00+14:01\","), ["INV-SCHEMA@/generatedAt"]),
        ["schema-date-time-year-zero"] = new(Example, Replace(GeneratedAt, "\"generatedAt\": \"0000-12-09T12:00:00Z\","), ["INV-SCHEMA@/generatedAt"]),
        ["rs-schema-integer-with-fraction"] = new(ReviewStateExample, Replace("\"startLine\": 10,", "\"startLine\": 10.0,"), ["INV-SCHEMA@/reviewedRanges/0/intervals/0/startLine"]),
        ["rs-schema-date-time-without-offset"] = new(ReviewStateExample, Replace("\"updatedAt\": \"2026-12-09T12:30:00Z\"", "\"updatedAt\": \"2026-12-09T12:30:00\""), ["INV-SCHEMA@/updatedAt"]),

        // (e) INV-KIND-1 decides "added" by oldPath /dev/null, not by status (a binary add has status binary).
        ["valid-binary-added-file-unit-kind-add"] = new(MiscFileUnits, BinaryAddStory, [], BinaryAddDiff),
        ["kind-1-delete-on-binary-added-file"] = new(
            MiscFileUnits,
            Then(BinaryAddStory, Replace(BinaryAddRef, BinaryAddRef.Replace("\"add\"", "\"delete\"", StringComparison.Ordinal))),
            ["INV-KIND-1@/changes/3/kind"],
            BinaryAddDiff),

        // (e) README 9.3 converse: a reference to a duplicated id is resolved but not followed (Elrond B2: a cycle).
        ["id-1-group-cycle-through-duplicated-parent-id"] = new(
            Example,
            Replace(
                "        \"c4\"\n      ]\n    }\n  ],\n  \"ungroupedChangeIds\": [\n    \"c6\"\n  ],",
                "        \"c4\"\n      ]\n    },\n"
                + "    {\n      \"id\": \"g3\",\n      \"title\": \"Cycle A\",\n      \"order\": 0,\n      \"parentId\": \"g4\",\n      \"changeIds\": [\n        \"c6\"\n      ]\n    },\n"
                + "    {\n      \"id\": \"g3\",\n      \"title\": \"Cycle A again\",\n      \"order\": 1,\n      \"parentId\": \"g4\",\n      \"changeIds\": [\n        \"c6\"\n      ]\n    },\n"
                + "    {\n      \"id\": \"g4\",\n      \"title\": \"Cycle B\",\n      \"order\": 0,\n      \"parentId\": \"g3\",\n      \"changeIds\": []\n    }\n"
                + "  ],\n  \"ungroupedChangeIds\": [],"),
            ["INV-ID-1"]),
        ["id-1-reply-cycle-through-duplicated-reply-target"] = new(
            Example,
            Then(
                Replace("        \"group://g1\"\n      ]\n", "        \"group://g1\"\n      ],\n      \"inReplyToId\": \"cm2\"\n"),
                Replace(
                    "?side=base#L12\"\n      ]\n    }\n  ],",
                    "?side=base#L12\"\n      ]\n    },\n"
                    + "    {\n      \"id\": \"cm2\",\n      \"author\": {\n        \"kind\": \"human\",\n        \"name\": \"example-reviewer\"\n      },\n"
                    + "      \"bodyMarkdown\": \"A second comment with the id cm2.\",\n      \"inReplyToId\": \"cm1\",\n      \"links\": []\n    }\n  ],")),
            ["INV-ID-1"]),
    };

    private delegate byte[] Edit(byte[] input);

    /// <summary>Pins a derived case to its base document and the README's codes; a no-op for cases that are not derived.</summary>
    internal static void CheckDerivation(string name)
    {
        if (!Cases.ContainsKey(name))
        {
            return;
        }

        CheckIsItsBaseDocumentWithOneStatedEdit(name);
        CheckExpectsTheCodesTheReadmeGives(name);
    }

    private static void CheckIsItsBaseDocumentWithOneStatedEdit(string name)
    {
        Derivation d = Cases[name];
        ValidatorCase c = ValidatorCorpus.Load(name);
        ValidatorCase basis = ValidatorCorpus.Load(d.Base);

        Assert.Equal(basis.Kind, c.Kind);
        Assert.Equal(d.Document(File.ReadAllBytes(basis.DocumentPath)), File.ReadAllBytes(c.DocumentPath));

        byte[] baseDiff = File.ReadAllBytes(basis.DiffPath);
        Assert.Equal(d.Diff is null ? baseDiff : d.Diff(baseDiff), File.ReadAllBytes(c.DiffPath));
    }

    private static void CheckExpectsTheCodesTheReadmeGives(string name)
    {
        Derivation d = Cases[name];
        ValidatorCase c = ValidatorCorpus.Load(name);

        string[] actual = [.. c.ExpectedViolations.Select(v => v.Pointer is null ? v.Code : $"{v.Code}@{v.Pointer}")];
        Assert.Equal(d.Expected, actual);
        if (d.Expected.Length == 0)
        {
            Assert.NotEmpty(c.Exercises);
        }

        // README 9.5: the malformed flag is set exactly on the cases whose input is not well formed.
        bool malformed = d.Base != "schema-duplicate-member-nested"
            && (name.Contains("truncated", StringComparison.Ordinal) || name.Contains("trailing-junk", StringComparison.Ordinal)
                || name.Contains("two-root-values", StringComparison.Ordinal) || name.Contains("empty-input", StringComparison.Ordinal)
                || name.Contains("invalid-utf8", StringComparison.Ordinal));
        Assert.Equal(malformed, c.Malformed);
    }

    [Fact]
    public void Every_pinned_derivation_is_a_corpus_case()
    {
        // The derivation checks run per corpus case (ValidatorCorpusTests.Case_passes_every_corpus_check); a pin whose case is gone would never run.
        Assert.All(Cases.Keys, k => Assert.Contains(k, ValidatorCorpus.CaseNames));
    }

    [Fact]
    public void Every_malformed_case_in_the_corpus_is_pinned_here()
    {
        string[] unpinned = [.. ValidatorCorpus.LoadAll().Where(c => c.Malformed && !Cases.ContainsKey(c.Name)).Select(c => c.Name)];
        Assert.Empty(unpinned);
    }

    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);

    private static Edit Then(Edit first, Edit second) => input => second(first(input));

    private static Edit Append(string tail) => input => [.. input, .. Bytes(tail)];

    private static Edit TruncateAfter(string marker) => input =>
    {
        int at = IndexOf(input, Bytes(marker), last: false);
        Assert.True(at >= 0, $"'{marker}' not found.");
        return input[..(at + Bytes(marker).Length)];
    };

    private static Edit Replace(string oldText, string newText, bool last = false) => Replace(Bytes(oldText), Bytes(newText), last);

    // Replaces the one occurrence of oldBytes (or the last one, for the closing brace of a document).
    private static Edit Replace(byte[] oldBytes, byte[] newBytes, bool last = false) => input =>
    {
        int at = IndexOf(input, oldBytes, last);
        Assert.True(at >= 0, $"Edit target '{Encoding.UTF8.GetString(oldBytes)}' not found.");
        if (!last)
        {
            Assert.True(IndexOf(input.AsSpan(at + 1).ToArray(), oldBytes, last: false) < 0, $"Edit target '{Encoding.UTF8.GetString(oldBytes)}' is not unique.");
        }

        return [.. input.AsSpan(0, at), .. newBytes, .. input.AsSpan(at + oldBytes.Length)];
    };

    private static int IndexOf(byte[] haystack, byte[] needle, bool last) =>
        last ? haystack.AsSpan().LastIndexOf(needle) : haystack.AsSpan().IndexOf(needle);

    private sealed record Derivation(string Base, Edit Document, string[] Expected, Edit? Diff = null);
}
