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
    public void Case03_escaped_key_without_end_marker_keeps_the_inline_span_and_redacts_the_following_lines_to_the_boundary()
    {
        // B1: with no END on the BEGIN line, the escaped form also starts the multi-line block, so the
        // following lines are redacted through END, the view boundary (here the end of the file) or the cap.
        string text = "\"key\": \"" + FakeSecretFactory.PemBegin() + "\\n" + new FakeSecretFactory(8).NextBase64(64) + "\nnext line\nlast line";

        string[] output = Lines(RedactFile(text, "a.json").Text);

        Assert.Matches(@"^""key"": ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[0]);
        Assert.All(output[1..], l => Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
    }

    [Fact]
    public void Case03_escaped_key_without_end_marker_stops_at_200_lines()
    {
        var lines = new List<string> { "\"key\": \"" + FakeSecretFactory.PemBegin() + "\\n" };
        lines.AddRange(Enumerable.Range(0, 250).Select(i => $"plain line {i}"));

        string[] output = Lines(RedactFile(string.Join('\n', lines), "notes.txt").Text);

        Assert.Matches(@"^""key"": ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[0]);
        Assert.All(output[1..200], l => Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Equal("plain line 199", output[200]);
    }

    /// <summary>A key written as a C# string concatenation, one physical line per PEM line (Faramir probe P4).</summary>
    private static string[] CSharpConcatenation(string[] pem) =>
        ["const string Key =", .. pem.Select(l => $"    \"{l}\\n\" +"), "    \"\";"];

    /// <summary>A JSON string holding an escaped key, wrapped over several physical lines (Faramir probe P9).</summary>
    private static string[] WrappedJson(string[] pem) =>
    [
        "{",
        "  \"key\": \"" + pem[0] + "\\n" + pem[1] + "\\n",
        pem[2] + "\\n",
        pem[3] + "\\n" + pem[4] + "\\n\",",
        "  \"other\": \"value\"",
        "}",
    ];

    /// <summary>The lines after the BEGIN line, through the END line, are block lines with one shared id.</summary>
    private static void AssertKeyLinesRedacted(string[] output, string prefix, int beginLine, int lastKeyLine)
    {
        string[] block = output[(beginLine + 1)..(lastKeyLine + 1)];
        Assert.All(block, l => Assert.Matches("^" + System.Text.RegularExpressions.Regex.Escape(prefix) + @"\s*\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Single(block.Select(l => l[^10..^2]).Distinct());
    }

    [Fact]
    public void B1_csharp_concatenated_key_in_a_file_is_redacted_on_every_line()
    {
        string[] pem = new FakeSecretFactory(20).PemKey(bodyLines: 5);
        string[] lines = CSharpConcatenation(pem);

        RedactedText result = RedactFile(string.Join('\n', lines), "tests/KeyFixture.cs");

        string[] output = Lines(result.Text);
        Assert.Equal(lines.Length, output.Length);
        Assert.Equal(lines[0], output[0]);
        Assert.Matches(@"^    ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[1]);
        AssertKeyLinesRedacted(output, string.Empty, 1, pem.Length);
        Assert.All(output[2..^1], l => Assert.StartsWith("    [[REDACTED:PRIVATE_KEY:", l, StringComparison.Ordinal));
        Assert.Equal(lines[^1], output[^1]);
        Assert.All(pem, l => Assert.DoesNotContain(l, result.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void B1_csharp_concatenated_key_in_a_diff_is_redacted_on_every_line()
    {
        string[] pem = new FakeSecretFactory(21).PemKey(bodyLines: 5);
        string[] lines = CSharpConcatenation(pem);
        string diff = AddedFileDiff("tests/KeyFixture.cs", lines);

        RedactedText result = Redactor().Redact(diff, Diff);

        string[] output = Lines(result.Text);
        Assert.Equal("+" + lines[0], output[6]);
        Assert.Matches(@"^\+    ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[7]);
        AssertKeyLinesRedacted(output, "+", 7, 6 + pem.Length);
        Assert.Equal("+" + lines[^1], output[6 + lines.Length - 1]);
        Assert.All(pem, l => Assert.DoesNotContain(l, result.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void B1_wrapped_json_key_in_a_file_is_redacted_on_every_line()
    {
        string[] pem = new FakeSecretFactory(22).PemKey(bodyLines: 3);
        string[] lines = WrappedJson(pem);

        RedactedText result = RedactFile(string.Join('\n', lines), "appsettings.json");

        string[] output = Lines(result.Text);
        Assert.Equal("{", output[0]);
        Assert.Matches(@"^  ""key"": ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[1]);
        Assert.All(output[2..4], l => Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Equal(lines[4..], output[4..]);
        Assert.All(pem, l => Assert.DoesNotContain(l, result.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void B1_wrapped_json_key_in_a_diff_is_redacted_on_every_line()
    {
        string[] pem = new FakeSecretFactory(23).PemKey(bodyLines: 3);
        string[] lines = WrappedJson(pem);
        string diff = AddedFileDiff("appsettings.json", lines);

        RedactedText result = Redactor().Redact(diff, Diff);

        string[] output = Lines(result.Text);
        Assert.Matches(@"^\+  ""key"": ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[7]);
        Assert.All(output[8..10], l => Assert.Matches(@"^\+\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Equal("+  \"other\": \"value\"", output[10]);
        Assert.All(pem, l => Assert.DoesNotContain(l, result.Text, StringComparison.Ordinal));
        Assert.Equal(result.Text, Redactor().Redact(result.Text, Diff).Text);
    }

    [Fact]
    public void B1_a_second_escaped_key_opened_on_the_end_line_of_the_first_is_also_a_block()
    {
        var fakes = new FakeSecretFactory(24);
        string bodyA = fakes.NextBase64(64), bodyB = fakes.NextBase64(64);
        string[] lines =
        [
            "\"a\": \"" + FakeSecretFactory.PemBegin() + "\\n",
            bodyA + "\\n",
            FakeSecretFactory.PemEnd() + "\\n\", \"b\": \"" + FakeSecretFactory.PemBegin() + "\\n",
            bodyB + "\\n",
            FakeSecretFactory.PemEnd() + "\\n\"",
            "tail",
        ];

        RedactedText result = RedactFile(string.Join('\n', lines), "keys.json");

        string[] output = Lines(result.Text);
        Assert.Matches(@"^""a"": ""\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", output[0]);
        Assert.All(output[1..5], l => Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Equal("tail", output[5]);
        Assert.DoesNotContain(bodyA, result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(bodyB, result.Text, StringComparison.Ordinal);
        Assert.NotEqual(output[1], output[3]);
        Assert.Equal(output[1], output[2]);
        Assert.Equal(output[3], output[4]);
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

    private static string ModifiedFileDiff(string path, params string[] hunkLines) =>
        string.Join('\n', new[]
        {
            $"diff --git a/{path} b/{path}",
            "index 1111111..2222222 100644",
            $"--- a/{path}",
            $"+++ b/{path}",
        }.Concat(hunkLines));

    private static string Id(string line) => PlaceholderPattern().Match(line).Groups[2].Value;

    [Fact]
    public void R2_key_in_removed_lines_is_redacted_as_a_block_of_the_base_view()
    {
        string[] key = new FakeSecretFactory(30).PemKey(bodyLines: 4);
        string diff = ModifiedFileDiff("config/signing.txt",
            [$"@@ -1,{key.Length} +1,1 @@", .. key.Select(l => "-" + l), "+replaced"]);

        RedactedText result = Redactor().Redact(diff, Diff);

        string[] output = Lines(result.Text);
        string[] removed = output[5..(5 + key.Length)];
        Assert.All(removed, l => Assert.Matches(@"^-\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Single(removed.Distinct());
        Assert.Equal("+replaced", output[^1]);
        Assert.All(key, l => Assert.DoesNotContain(l, result.Text, StringComparison.Ordinal));
        Assert.All(result.Records, r => Assert.Equal((DiffSide.Base, DiffChange.Removed, "pem.block"), (r.Side!.Value, r.Change!.Value, r.DetectorId)));
        Assert.Equal(Enumerable.Range(1, key.Length), result.Records.Select(r => r.FileLine!.Value));
    }

    [Fact]
    public void R2_a_context_line_in_blocks_on_both_sides_takes_the_head_views_id()
    {
        var fakes = new FakeSecretFactory(31);
        string[] Hunk(int start) =>
        [
            $"@@ -{start},3 +{start},3 @@",
            " " + FakeSecretFactory.PemBegin(),
            "-" + fakes.NextBase64(64),
            "+" + fakes.NextBase64(64),
            " " + FakeSecretFactory.PemEnd(),
        ];

        string diff = ModifiedFileDiff("config/signing.txt", [.. Hunk(1), .. Hunk(20)]);

        string[] output = Lines(Redactor().Redact(diff, Diff).Text);

        foreach (int h in new[] { 4, 9 })
        {
            string head = Id(output[h + 3]);
            string baseId = Id(output[h + 2]);
            Assert.NotEqual(head, baseId);
            Assert.Equal(head, Id(output[h + 1]));
            Assert.Equal(head, Id(output[h + 4]));
            Assert.StartsWith(" [[REDACTED:PRIVATE_KEY:", output[h + 1], StringComparison.Ordinal);
            Assert.StartsWith("-[[REDACTED:PRIVATE_KEY:", output[h + 2], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void R2_a_run_of_plain_lines_is_its_own_view()
    {
        // The preamble key has no END: its block stops at the end of the plain run and does not run
        // into the diff; the plain line after the hunk is a separate run and stays as it is.
        var fakes = new FakeSecretFactory(32);
        string body = fakes.NextBase64(64);
        string diff = string.Join('\n',
            "Notes before the diff:",
            FakeSecretFactory.PemBegin(),
            body,
            "diff --git a/src/A.txt b/src/A.txt",
            "index 1111111..2222222 100644",
            "--- a/src/A.txt",
            "+++ b/src/A.txt",
            "@@ -1 +1 @@",
            "-old",
            "+new",
            "trailing note");

        RedactedText result = Redactor().Redact(diff, Diff);

        string[] input = Lines(diff);
        string[] output = Lines(result.Text);
        Assert.Equal(input[0], output[0]);
        Assert.All(output[1..3], l => Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Equal(input[3..], output[3..]);
        Assert.All(result.Records, r => Assert.Null(r.Path));
    }

    [Fact]
    public void R2_a_complete_key_in_a_plain_run_is_a_block()
    {
        string[] key = new FakeSecretFactory(33).PemKey(bodyLines: 3);
        string text = "Some pasted text\n" + string.Join('\n', key) + "\nend of note";

        RedactedText result = Redactor().Redact(text, Diff);

        string[] output = Lines(result.Text);
        Assert.All(output[1..^1], l => Assert.Matches(@"^\[\[REDACTED:PRIVATE_KEY:[0-9a-f]{8}\]\]$", l));
        Assert.Single(output[1..^1].Distinct());
        Assert.Equal("end of note", output[^1]);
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
