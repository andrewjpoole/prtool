using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>redaction-spec §3.1, §8 cases 1 to 3.</summary>
public sealed class PrivateKeyTests
{
    [Fact]
    public void Case01_pem_key_across_27_lines_in_an_added_hunk_becomes_one_placeholder_per_line()
    {
        string[] key = new FakeSecretFactory(1).PemKey(bodyLines: 25);
        Assert.Equal(27, key.Length);
        string diff = AddedFileDiff("config/signing.txt", key);

        RedactedText result = Redactor().Redact(diff, Diff);

        string[] input = Lines(diff);
        string[] output = Lines(result.Text);
        Assert.Equal(input.Length, output.Length);

        string[] body = output[6..33];
        string expected = body[0];
        Assert.Matches(@"^\+\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", expected);
        Assert.All(body, line => Assert.Equal(expected, line));
        Assert.Equal(input[..6], output[..6]);
        foreach (string line in key)
        {
            Assert.DoesNotContain(line, result.Text, StringComparison.Ordinal);
        }

        Assert.Equal(27, result.Records.Count);
        Assert.All(result.Records, r =>
        {
            Assert.Equal(RedactionCategories.PrivateKey, r.Category);
            Assert.Equal(Severity.Critical, r.Severity);
            Assert.Equal("config/signing.txt", r.Path);
            Assert.Equal(DiffSide.Head, r.Side);
            Assert.Equal(DiffChange.Added, r.Change);
        });
        Assert.Equal(Enumerable.Range(1, 27), result.Records.Select(r => r.FileLine!.Value));
    }

    [Fact]
    public void Case01_negative_public_key_and_certificate_blocks_are_not_private_keys()
    {
        var fakes = new FakeSecretFactory(2);
        string text = string.Join('\n',
            "-----BEGIN PUBLIC KEY-----",
            fakes.NextBase64(64),
            "-----END PUBLIC KEY-----",
            "-----BEGIN CERTIFICATE-----",
            fakes.NextBase64(64),
            "-----END CERTIFICATE-----");

        RedactedText result = RedactFile(text, "certs/ca.txt");

        Assert.Equal(text, result.Text);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void Case01_leading_whitespace_is_kept_on_block_lines()
    {
        string[] key = new FakeSecretFactory(3).PemKey(bodyLines: 3, kind: "EC ");
        string text = "key: |\n" + string.Join('\n', key.Select(l => "    " + l)) + "\nnext: value";

        string[] output = Lines(RedactFile(text, "deploy/values.yaml").Text);

        Assert.Equal("key: |", output[0]);
        Assert.All(output[1..6], l => Assert.Matches(@"^    \[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Equal("next: value", output[6]);
    }

    [Fact]
    public void Case02_pem_key_without_end_marker_is_redacted_to_the_hunk_boundary()
    {
        var fakes = new FakeSecretFactory(4);
        string[] partial = [FakeSecretFactory.PemBegin("OPENSSH "), fakes.NextBase64(64), fakes.NextBase64(64)];
        string trailing = fakes.NextBase64(64);
        string diff = string.Join('\n',
            "diff --git a/deploy/id.txt b/deploy/id.txt",
            "index 1111111..2222222 100644",
            "--- a/deploy/id.txt",
            "+++ b/deploy/id.txt",
            "@@ -1,1 +1,4 @@",
            " header",
            "+" + partial[0],
            "+" + partial[1],
            "+" + partial[2],
            "@@ -10,1 +13,1 @@",
            " " + trailing);

        string[] output = Lines(Redactor().Redact(diff, Diff).Text);

        Assert.Equal(" header", output[5]);
        Assert.All(output[6..9], l => Assert.Matches(@"^\+\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Equal(" " + trailing, output[10]);
    }

    [Fact]
    public void Case02_pem_key_without_end_marker_in_a_file_is_redacted_to_the_end_of_the_file()
    {
        string[] key = new FakeSecretFactory(5).PemKey(bodyLines: 4);
        string text = "before\n" + string.Join('\n', key[..^1]);

        string[] output = Lines(RedactFile(text, "keys/leftover.txt").Text);

        Assert.Equal("before", output[0]);
        Assert.All(output[1..], l => Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
    }

    [Fact]
    public void Case02_pem_key_without_end_marker_stops_at_200_lines()
    {
        var lines = new List<string> { FakeSecretFactory.PemBegin() };
        lines.AddRange(Enumerable.Range(0, 250).Select(i => $"plain line {i}"));

        string[] output = Lines(RedactFile(string.Join('\n', lines), "notes.txt").Text);

        Assert.All(output[..200], l => Assert.StartsWith("[[REDACTED:PRIVATE_KEY:", l, StringComparison.Ordinal));
        Assert.Equal("plain line 199", output[200]);
    }

    [Fact]
    public void Case03_pem_key_as_escaped_single_line_json_string_is_redacted_between_the_markers()
    {
        var fakes = new FakeSecretFactory(7);
        string pem = FakeSecretFactory.PemBegin() + "\\n" + fakes.NextBase64(64) + "\\n" + fakes.NextBase64(40) + "\\n" + FakeSecretFactory.PemEnd() + "\\n";
        string text = "{\n  \"private_key\": \"" + pem + "\",\n  \"client_email\": \"svc@project.example\"\n}";

        RedactedText result = RedactFile(text, "secrets/service-account.json");

        string[] output = Lines(result.Text);
        Assert.Equal(4, output.Length);
        Assert.Matches(@"^  ""private_key"": ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]\\n"",$", output[1]);
        Assert.Equal("  \"client_email\": \"svc@project.example\"", output[2]);
        Assert.Equal("pem.inline", Assert.Single(result.Records).DetectorId);
    }

    [Fact]
    public void Case03_escaped_single_line_key_without_end_marker_is_redacted_to_the_end_of_the_line()
    {
        string text = "\"key\": \"" + FakeSecretFactory.PemBegin() + "\\n" + new FakeSecretFactory(8).NextBase64(64) + "\nnext line";

        string[] output = Lines(RedactFile(text, "a.json").Text);

        Assert.Matches(@"^""key"": ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[0]);
        Assert.Equal("next line", output[1]);
    }

    [Fact]
    public void Inline_key_overlapping_an_existing_placeholder_is_still_redacted_and_stays_stable()
    {
        // Regression (found by the case 31 property): an inline span dropped for overlapping a
        // placeholder left its BEGIN marker, which became a multi-line block on the next pass.
        string text = FakeSecretFactory.PemBegin() + " [[REDACTED:GITHUB_TOKEN:0123abcd]] " + new FakeSecretFactory(10).NextBase64(40) + FakeSecretFactory.PemEnd() + "\nnext";

        string once = RedactFile(text, "a.txt").Text;

        Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]\nnext$", once);
        Assert.Equal(once, RedactFile(once, "a.txt").Text);
    }

    [Fact]
    public void Putty_key_file_header_and_private_lines_are_redacted()
    {
        var fakes = new FakeSecretFactory(9);
        string text = string.Join('\n',
            "PuTTY-User-Key-File-3: ssh-ed25519",
            "Encryption: none",
            "Public-Lines: 1",
            fakes.NextBase64(64),
            "Private-Lines: 1",
            fakes.NextBase64(64),
            "Private-MAC: " + fakes.Chars("0123456789abcdef", 64),
            "after");

        string[] output = Lines(RedactFile(text, "keys/notes.txt").Text);

        Assert.All(output[..7], l => Assert.StartsWith("[[REDACTED:PRIVATE_KEY:", l, StringComparison.Ordinal));
        Assert.Equal("after", output[7]);
    }
}
