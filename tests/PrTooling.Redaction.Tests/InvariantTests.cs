using System.Diagnostics;
using System.Text;
using CsCheck;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>redaction-spec §8 format and invariant cases 30 to 34 and 36.</summary>
public sealed class InvariantTests
{
    private const long Iterations = 400;

    private static readonly Redactor Shared = Redactor();

    private static string[] LineEndings(string text) =>
        text.Split('\n').Select(l => l.EndsWith('\r') ? "crlf" : "lf").ToArray();

    [Fact]
    public void Case30_line_count_and_line_endings_are_preserved_for_any_input()
    {
        Generators.Text.Sample(text =>
        {
            string output = Shared.Redact(text, File("any.txt")).Text;
            Assert.Equal(text.Split('\n').Length, output.Split('\n').Length);
            Assert.Equal(LineEndings(text), LineEndings(output));
        }, iter: Iterations);
    }

    [Fact]
    public void Case30_line_count_and_line_endings_are_preserved_for_any_diff()
    {
        Generators.Diff.Sample(diff =>
        {
            string output = Shared.Redact(diff, Diff).Text;
            Assert.Equal(LineEndings(diff), LineEndings(output));
        }, iter: Iterations);
    }

    [Fact]
    public void Case31_redaction_is_idempotent()
    {
        Generators.Text.Sample(text =>
        {
            string once = Shared.Redact(text, File("any.txt")).Text;
            Assert.Equal(once, Shared.Redact(once, File("any.txt")).Text);
        }, iter: Iterations);

        Generators.Diff.Sample(diff =>
        {
            string once = Shared.Redact(diff, Diff).Text;
            Assert.Equal(once, Shared.Redact(once, Diff).Text);
        }, iter: Iterations);
    }

    /// <summary>
    /// Failing seeds found by the case 31 property, committed as regression cases (decision 2026-12-09
    /// "Property-testing library: CsCheck"). 5w3KQpEBNPV2 fails when per-line detection stops after one
    /// round (decision item 4b). The masking (4c) and inline-key rules are hidden from this property by
    /// the fixpoint, so they have deterministic tests in PlaceholderTests and PrivateKeyTests.
    /// </summary>
    [Theory]
    [InlineData("5w3KQpEBNPV2")]
    public void Case31_committed_failing_seeds_are_idempotent(string seed)
    {
        Generators.Text.Sample(text =>
        {
            string once = Shared.Redact(text, File("any.txt")).Text;
            Assert.Equal(once, Shared.Redact(once, File("any.txt")).Text);
        }, seed: seed, iter: 1);
    }

    [Fact]
    public void Case32_diff_prefixes_hunk_ranges_hunkrefs_and_fingerprint_are_unchanged()
    {
        Generators.Diff.Sample(diff =>
        {
            string output = Shared.Redact(diff, Diff).Text;
            string[] input = diff.Split('\n');
            string[] redacted = output.Split('\n');
            Assert.Equal(input.Length, redacted.Length);

            for (int i = 0; i < input.Length; i++)
            {
                if (input[i].StartsWith("@@", StringComparison.Ordinal))
                {
                    int close = input[i].IndexOf("@@", 2, StringComparison.Ordinal) + 2;
                    Assert.Equal(input[i][..close], redacted[i][..close]);
                }
                else if (input[i].Length > 0)
                {
                    Assert.Equal(input[i][0], redacted[i][0]);
                }
            }

            DiffShape.Shape before = DiffShape.Compute(diff);
            DiffShape.Shape after = DiffShape.Compute(output);
            Assert.Equal(before.Fingerprint, after.Fingerprint);
            Assert.Equal(before.HunkRefs, after.HunkRefs);
        }, iter: Iterations);
    }

    [Fact]
    public void Case33_same_value_gets_the_same_id_across_diff_file_content_and_files()
    {
        string token = new FakeSecretFactory(330).GitHubToken();
        string other = new FakeSecretFactory(331).GitHubToken();
        var redactor = Redactor();

        string diffId = Id(redactor.Redact(AddedFileDiff("src/A.cs", [$"var t = \"{token}\";"]), Diff).Text);
        string headFileId = Id(redactor.Redact($"var t = \"{token}\";", File("src/A.cs")).Text);
        string otherFileId = Id(redactor.Redact($"token: {token}", File("deploy/values.yaml")).Text);
        string otherValueId = Id(redactor.Redact($"token: {other}", File("deploy/values.yaml")).Text);
        string otherKeyId = Id(new Redactor(KeyB()).Redact($"token: {token}", File("deploy/values.yaml")).Text);

        Assert.Equal(diffId, headFileId);
        Assert.Equal(diffId, otherFileId);
        Assert.NotEqual(diffId, otherValueId);
        Assert.NotEqual(diffId, otherKeyId);

        static string Id(string text) => Assert.Single(PlaceholderPattern().Matches(text)).Groups[2].Value;
    }

    [Fact]
    public void Case33_id_is_the_first_8_hex_of_hmac_sha256_over_the_utf8_value()
    {
        string token = new FakeSecretFactory(332).GitHubToken();
        using var key = KeyA();
        byte[] keyBytes = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        string expected = Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(keyBytes, Encoding.UTF8.GetBytes(token)))[..8];

        RedactedText result = new Redactor(key).Redact(token, File());

        Assert.Equal($"[[REDACTED:GITHUB_TOKEN:{expected}]]", result.Text);
        Assert.Equal(expected, Assert.Single(result.Records).PlaceholderId);
    }

    [Fact]
    public void Case34_placeholders_match_the_grammar_are_carrier_safe_and_trigger_no_detector()
    {
        var fakes = new FakeSecretFactory(340);
        string text = string.Join('\n',
            fakes.GitHubToken(), fakes.LlmKey(), fakes.Jwt(), fakes.AwsAccessKey(), fakes.WebhookSecret(),
            "x = \"" + fakes.EntraSecret() + "\"", "k = \"" + fakes.StorageKeyShape() + "\"", "u?sig=" + fakes.SasSignature(),
            "u?code=" + fakes.FunctionKey(), "Bearer " + fakes.NextAlnum(30), "amqp://u:" + fakes.NextAlnum(9) + "@h",
            "PfxBase64 = \"" + fakes.DerBase64() + "\"", new string('a', RedactionPolicy.MaxLineLength + 1));

        string redacted = Shared.Redact(text, File()).Text;
        string[] placeholders = PlaceholderPattern().Matches(redacted).Select(m => m.Value).ToArray();

        Assert.Equal(13, placeholders.Length);
        Assert.All(placeholders, p =>
        {
            Assert.Matches(ExactPlaceholder(), p);
            Assert.True(Placeholder.IsPlaceholder(p));
            Assert.True(p.All(char.IsAscii));
            Assert.DoesNotContain(p, c => c is '<' or '>' or '{' or '}' or '"' or '\\' or '\n' or '\r');
        });

        string onlyPlaceholders = string.Join(" ", placeholders) + "\n" + string.Join("\n", placeholders);
        RedactedText again = Shared.Redact(onlyPlaceholders, File());
        Assert.Equal(onlyPlaceholders, again.Text);
        Assert.Empty(again.Records);
    }

    [Fact]
    public void Case36_random_and_adversarial_input_never_throws_and_finishes_in_budget()
    {
        Gen<string> adversarial = Gen.OneOf(
            Generators.Text,
            Gen.Int[1, 20_000].Select(n => new string('a', n) + "!"),
            Gen.Int[1, 3_000].Select(n => string.Concat(Enumerable.Repeat("aaaa!", n))),
            Gen.Int[1, 9_000].Select(n => "Bearer " + new string('=', n)),
            Gen.Int[1, 12_000].Select(n => new FakeSecretFactory(n).NextBase64(n)),
            Gen.Int[1, 2_000].Select(n => string.Concat(Enumerable.Repeat("eyJ", n)) + "."),
            Gen.String[Gen.Char[(char)0xD800, (char)0xDFFF], 0, 200],
            Gen.Int[1, 500].Select(n => string.Concat(Enumerable.Repeat("@@ -1 +1 @@\n+", n))));

        adversarial.Sample(input =>
        {
            var timer = Stopwatch.StartNew();
            RedactedText result = Shared.Redact(input, File("fuzz.txt"));
            _ = Shared.Redact(input, Diff);
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"took {timer.Elapsed}");

            string[] inputLines = input.Split('\n');
            string[] outputLines = result.Text.Split('\n');
            for (int i = 0; i < inputLines.Length; i++)
            {
                if (inputLines[i].TrimEnd('\r').Length > RedactionPolicy.MaxLineLength)
                {
                    Assert.Matches(@"^\[\[REDACTED:UNSCANNABLE:[0-9a-f]{8}\]\]\r?$", outputLines[i]);
                }
            }
        }, iter: 150);
    }

    [Fact]
    public void Case36_over_length_line_is_unscannable_and_keeps_the_diff_prefix()
    {
        string longLine = new FakeSecretFactory(360).NextAlnum(RedactionPolicy.MaxLineLength + 10);
        string diff = AddedFileDiff("src/Big.min.js", [longLine, "short"]);

        RedactedText result = Shared.Redact(diff, Diff);

        string[] output = Lines(result.Text);
        Assert.Matches(@"^\+\[\[REDACTED:UNSCANNABLE:[0-9a-f]{8}\]\]$", output[6]);
        Assert.Equal("+short", output[7]);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal(RedactionCategories.Unscannable, record.Category);
    }

    [Fact]
    public void A_line_at_exactly_the_cap_is_scanned()
    {
        string token = new FakeSecretFactory(361).GitHubToken();
        string line = token + " " + new string('b', RedactionPolicy.MaxLineLength - token.Length - 1);
        Assert.Equal(RedactionPolicy.MaxLineLength, line.Length);

        Assert.Equal([RedactionCategories.GitHubToken], Categories(Shared.Redact(line, File()).Text));
    }
}
