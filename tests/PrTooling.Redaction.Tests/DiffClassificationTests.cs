using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// How diff lines are classified (redaction-spec §2 "Diff handling"): Faramir B4 (only the exact
/// marker and structurally valid headers are left unscanned) and Elrond R2 (iv) (diffs without
/// <c>diff --git</c> lines).
/// </summary>
public sealed class DiffClassificationTests
{
    private const string Marker = "\\ No newline at end of file";

    private static string Token(int seed) => new FakeSecretFactory(seed).GitHubToken();

    [Fact]
    public void B4_only_the_exact_no_newline_marker_is_left_unscanned()
    {
        string token = Token(400);
        string diff = string.Join('\n',
            "diff --git a/a.txt b/a.txt",
            "--- a/a.txt",
            "+++ b/a.txt",
            "@@ -1 +1 @@",
            "-x",
            Marker,
            "+y",
            Marker + "\r",
            "\\ " + token,
            "\\ also " + token);

        RedactedText result = Redactor().Redact(diff, Diff);

        string[] output = Lines(result.Text);
        Assert.Equal(Marker, output[5]);
        Assert.Equal(Marker + "\r", output[7]);
        Assert.DoesNotContain(token, result.Text, StringComparison.Ordinal);
        Assert.Matches(@"^\\ \[\[REDACTED:GITHUB_TOKEN:[0-9a-f]{8}\]\]$", output[8]);
        Assert.Equal(2, result.Records.Count);
    }

    [Fact]
    public void B4_a_backslash_line_inside_a_hunk_is_scanned()
    {
        string token = Token(401);
        string diff = string.Join('\n',
            "diff --git a/a.txt b/a.txt",
            "--- a/a.txt",
            "+++ b/a.txt",
            "@@ -1,2 +1,2 @@",
            "-x",
            "\\ " + token,
            "+y");

        Assert.DoesNotContain(token, Redactor().Redact(diff, Diff).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void B4_a_backslash_line_in_text_passed_as_a_diff_is_scanned()
    {
        string token = Token(402);
        Assert.DoesNotContain(token, Redactor().Redact("Here is the key\n\\ " + token + "\n", Diff).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void B4_a_non_marker_backslash_line_in_an_excluded_file_is_replaced()
    {
        string body = new FakeSecretFactory(403).NextBase64(64);
        string diff = string.Join('\n',
            "diff --git a/deploy/tls.key b/deploy/tls.key",
            "--- a/deploy/tls.key",
            "+++ b/deploy/tls.key",
            "@@ -1 +1 @@",
            "-x",
            "\\ " + body,
            "+y");

        ExcludedDiff stored = Redactor().ExcludeFiles(diff);

        Assert.DoesNotContain(body, stored.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("index {0}")]
    [InlineData("index 1111111..2222222 {0}")]
    [InlineData("index 1a1b1c1..2d2e2f2 100644 {0}")]
    [InlineData("index 1111111..{0}")]
    [InlineData("new file mode {0}")]
    [InlineData("deleted file mode 100644 {0}")]
    [InlineData("old mode {0}")]
    [InlineData("new mode {0}")]
    [InlineData("similarity index {0}")]
    [InlineData("dissimilarity index 90% {0}")]
    [InlineData("GIT binary patch {0}")]
    public void B4_a_header_line_without_its_structural_shape_is_scanned(string template)
    {
        string token = Token(404);
        string diff = string.Join('\n',
            "diff --git a/a.txt b/a.txt",
            string.Format(System.Globalization.CultureInfo.InvariantCulture, template, token),
            "--- a/a.txt",
            "+++ b/a.txt",
            "@@ -1 +1 @@",
            "-x",
            "+y");

        RedactedText result = Redactor().Redact(diff, Diff);

        Assert.DoesNotContain(token, result.Text, StringComparison.Ordinal);
        Assert.Equal(RedactionCategories.GitHubToken, Assert.Single(result.Records).Category);

        // The entry is still parsed: its body lines keep their side and path.
        Assert.Equal(Lines(diff)[2..], Lines(result.Text)[2..]);
    }

    [Theory]
    [InlineData("index 1111111..2222222")]
    [InlineData("index 0000000000000000000000000000000000000000..1234567890abcdef1234567890abcdef12345678 100755")]
    [InlineData("new file mode 100644")]
    [InlineData("deleted file mode 100755")]
    [InlineData("old mode 100644")]
    [InlineData("new mode 100755")]
    [InlineData("similarity index 100%")]
    [InlineData("dissimilarity index 7%")]
    public void B4_structural_header_lines_are_headers(string header)
    {
        // A header that is recognised does not end the file header: the "+++" path still applies.
        string token = Token(405);
        string diff = string.Join('\n',
            "diff --git a/src/Old.cs b/src/New.cs",
            header,
            "--- a/src/Old.cs",
            "+++ b/src/New.cs",
            "@@ -1 +1 @@",
            "-x",
            "+t = " + token);

        RedactedText result = Redactor().Redact(diff, Diff);

        Assert.Equal(Lines(diff)[..6], Lines(result.Text)[..6]);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal(("src/New.cs", DiffSide.Head, 7), (record.Path, record.Side!.Value, record.Line));
    }

    [Fact]
    public void B4_path_bearing_header_lines_stay_unscanned()
    {
        // Spec §2 (Faramir A2): path headers are not scanned.
        string token = Token(406);
        string diff = string.Join('\n',
            $"diff --git a/{token}.txt b/{token}2.txt",
            "similarity index 90%",
            $"rename from {token}.txt",
            $"rename to {token}2.txt",
            $"--- a/{token}.txt",
            $"+++ b/{token}2.txt",
            "@@ -1 +1 @@",
            "-a",
            "+b");

        Assert.Equal(diff, Redactor().Redact(diff, Diff).Text);
    }

    [Fact]
    public void R2_a_diff_with_only_minus_and_plus_file_lines_is_understood()
    {
        var fakes = new FakeSecretFactory(407);
        string removed = fakes.GitHubToken(), added = fakes.GitHubToken();
        string keyBody = fakes.NextBase64(64);
        string diff = string.Join('\n',
            "--- a/src/App.cs\t2026-12-10 10:00:00",
            "+++ b/src/App.cs\t2026-12-10 10:01:00",
            "@@ -4,2 +4,2 @@ class App",
            " // context",
            $"-var t = \"{removed}\";",
            $"+var t = \"{added}\";",
            "--- a/deploy/tls.key",
            "+++ b/deploy/tls.key",
            "@@ -1 +1 @@",
            "-" + keyBody,
            "+" + keyBody + "x");

        RedactedText result = Redactor().Redact(diff, Diff);
        string[] output = Lines(result.Text);

        Assert.Equal(Lines(diff)[..4], output[..4]);
        Assert.StartsWith("-var t = \"[[REDACTED:GITHUB_TOKEN:", output[4], StringComparison.Ordinal);
        Assert.StartsWith("+var t = \"[[REDACTED:GITHUB_TOKEN:", output[5], StringComparison.Ordinal);
        Assert.Equal(Lines(diff)[6..9], output[6..9]);
        Assert.StartsWith("-[[REDACTED:EXCLUDED_FILE:", output[9], StringComparison.Ordinal);
        Assert.StartsWith("+[[REDACTED:EXCLUDED_FILE:", output[10], StringComparison.Ordinal);

        RedactionRecord minus = result.Records[0], plus = result.Records[1];
        Assert.Equal(("src/App.cs", DiffSide.Base, (int?)5, DiffChange.Removed), (minus.Path, minus.Side!.Value, minus.FileLine, minus.Change!.Value));
        Assert.Equal(("src/App.cs", DiffSide.Head, (int?)5, DiffChange.Added), (plus.Path, plus.Side!.Value, plus.FileLine, plus.Change!.Value));
        Assert.Equal(
            [new ExcludedFile("deploy/tls.key", DiffSide.Base, FileExclusion.KeyMaterialExtension), new ExcludedFile("deploy/tls.key", DiffSide.Head, FileExclusion.KeyMaterialExtension)],
            Redactor().ExcludeFiles(diff).ExcludedFiles);
    }
}
