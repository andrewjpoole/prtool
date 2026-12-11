using System.Security.Cryptography;
using System.Text;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// The WI-R3b oracle (redaction-spec §8, RA-6). Expectations come from the spec only: the expected
/// output line is built here, placeholder ids included (§2: first 8 lowercase hex of
/// HMAC-SHA256(key, utf8(value)) with <see cref="TestRedaction.KeyA"/>), and compared whole (user
/// directive: whole-line granularity). An exact id also proves the redacted span is exactly the value
/// (value-group versus whole-match). Failure messages carry the seed. Values are seeded fakes.
/// </summary>
internal static class SpecCase
{
    private static readonly byte[] KeyABytes = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    public const string DefaultPath = "src/App/Settings.cs";

    /// <summary>The §2 placeholder for <paramref name="value"/> under <see cref="TestRedaction.KeyA"/>.</summary>
    public static string Ph(string category, string value) =>
        $"[[REDACTED:{category}:{Id(value)}]]";

    public static string Id(string value) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(KeyABytes, Encoding.UTF8.GetBytes(value)))[..8];

    /// <summary>A redaction expected by the case: the value, and the record it must produce.</summary>
    internal sealed record Expected(string Value, string Category, Severity Severity, string? DetectorId = null);

    /// <summary>
    /// Redacts <paramref name="line"/> as file content and asserts the whole output equals
    /// <paramref name="expectedLine"/>, with exactly one redacted record per <paramref name="expected"/>
    /// entry (category, severity, placeholder id and, when given, detector id), in column order, and no
    /// other record.
    /// </summary>
    public static IReadOnlyList<RedactionRecord> AssertRedacted(int seed, string line, string expectedLine, IReadOnlyList<Expected> expected, Redactor? redactor = null, string path = DefaultPath)
    {
        RedactedText result = (redactor ?? Redactor()).Redact(line, File(path));

        Assert.True(result.Text == expectedLine, $"seed {seed}\nexpected: {expectedLine}\nactual:   {result.Text}");
        RedactionRecord[] records = [.. result.Records.OrderBy(r => r.StartCol)];
        Assert.True(
            records.Length == expected.Count,
            $"seed {seed}: expected {expected.Count} record(s), got {records.Length}: {string.Join(", ", records.Select(r => $"{r.Category}/{r.Severity}/{r.DetectorId}"))}");
        for (int i = 0; i < expected.Count; i++)
        {
            Expected e = expected[i];
            RedactionRecord r = records[i];
            Assert.True(r.Redacted, $"seed {seed}: record {i} is flag-only");
            Assert.True(
                (r.Category, r.Severity, r.PlaceholderId) == (e.Category, e.Severity, Id(e.Value)),
                $"seed {seed}: record {i} is {r.Category}/{r.Severity}/{r.PlaceholderId}, expected {e.Category}/{e.Severity}/{Id(e.Value)}");
            if (e.DetectorId is not null)
            {
                Assert.True(r.DetectorId == e.DetectorId, $"seed {seed}: record {i} detector {r.DetectorId}, expected {e.DetectorId}");
            }
        }

        return records;
    }

    /// <summary>One value replaced in place: <paramref name="before"/> + placeholder + <paramref name="after"/>.</summary>
    public static RedactionRecord AssertOne(int seed, string before, string value, string after, string category, Severity severity, string? detectorId = null, Redactor? redactor = null, string path = DefaultPath) =>
        AssertRedacted(seed, before + value + after, before + Ph(category, value) + after, [new(value, category, severity, detectorId)], redactor, path)[0];

    /// <summary>The spec says "kept": the line is unchanged and nothing is recorded.</summary>
    public static void AssertKept(int seed, string line, Redactor? redactor = null, string path = DefaultPath)
    {
        RedactedText result = (redactor ?? Redactor()).Redact(line, File(path));

        Assert.True(result.Text == line, $"seed {seed}: expected the line unchanged\nexpected: {line}\nactual:   {result.Text}");
        Assert.True(result.Records.Count == 0, $"seed {seed}: expected no record, got {string.Join(", ", result.Records.Select(r => $"{r.Category}/{r.Severity}/{r.DetectorId}"))}");
    }

    /// <summary>The detector under test did not fire (other detectors may, by design).</summary>
    public static void AssertNoRecordOf(int seed, string line, string category, Redactor? redactor = null, string path = DefaultPath)
    {
        RedactedText result = (redactor ?? Redactor()).Redact(line, File(path));

        Assert.True(!result.Records.Any(r => r.Category == category), $"seed {seed}: unexpected {category} record in: {result.Text}");
    }

    // ---- independent arithmetic oracles (not FakeSecretFactory's, so a shared bug cannot hide) ----

    public static bool Luhn(string digitsWithSeparators)
    {
        string digits = new([.. digitsWithSeparators.Where(char.IsAsciiDigit)]);
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[^(i + 1)] - '0';
            sum += i % 2 == 0 ? d : (d * 2) - (d >= 5 ? 9 : 0);
        }

        return sum % 10 == 0;
    }

    public static bool Mod97(string iban)
    {
        string compact = iban.Replace(" ", string.Empty, StringComparison.Ordinal);
        string rearranged = compact[4..] + compact[..4];
        int remainder = 0;
        foreach (char c in rearranged)
        {
            string part = char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (char d in part)
            {
                remainder = ((remainder * 10) + (d - '0')) % 97;
            }
        }

        return remainder == 1;
    }

    public static double Entropy(string value) =>
        -value.GroupBy(c => c).Sum(g => (double)g.Count() / value.Length * Math.Log2((double)g.Count() / value.Length));
}
