using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>redaction-spec §3.8 file exclusions: §8 case 29.</summary>
public sealed class FileExclusionTests
{
    private static string RepoFile(string relative)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return System.IO.File.ReadAllText(Path.Combine(dir.FullName, relative));
    }

    /// <summary>A key-file diff: two hunks, a removed and an added side, a "\ No newline" marker and key-text function context.</summary>
    private static (string Diff, string[] KeyText) KeyFileDiff(string path)
    {
        var fakes = new FakeSecretFactory(290);
        string[] keyA = [fakes.NextBase64(64), fakes.NextBase64(64), fakes.NextBase64(64)];
        string[] keyB = [fakes.NextBase64(64), fakes.NextBase64(64)];
        string diff = string.Join('\n',
            "diff --git a/src/App/App.csproj b/src/App/App.csproj",
            "index 1111111..2222222 100644",
            "--- a/src/App/App.csproj",
            "+++ b/src/App/App.csproj",
            "@@ -3,1 +3,1 @@ <Project>",
            "-  <Nullable>disable</Nullable>",
            "+  <Nullable>enable</Nullable>",
            $"diff --git a/{path} b/{path}",
            "index 3333333..4444444 100644",
            $"--- a/{path}",
            $"+++ b/{path}",
            "@@ -1,3 +1,3 @@",
            " " + keyA[0],
            "-" + keyA[1],
            "+" + keyB[0],
            " " + keyA[2],
            $"@@ -10,1 +10,2 @@ {keyA[2]}",
            "-" + keyA[1] + "\r",
            "\\ No newline at end of file",
            "+" + keyB[1],
            "+",
            "\\ No newline at end of file");
        return (diff, [.. keyA, .. keyB]);
    }

    [Fact]
    public void Shape_helper_matches_the_schema_reference_vectors()
    {
        DiffShape.Shape shape = DiffShape.Compute(RepoFile("docs/schema/examples/prstory.example.diff"));

        Assert.Equal("dfp1-33c2808ba6f498d32532bea242f2870d9261968e85ad96c8c1381073c12c3e8a", shape.Fingerprint);
        Assert.Equal(["h1-16dadbb3bc3d5a6e", "h1-4f018df856fca1c3", "h1-a703b888bf673f14"], shape.HunkRefs);
        Assert.Contains("f1-d0914e4f56b28a49", shape.FileRefs);
    }

    [Theory]
    [InlineData("deploy/signing.key")]
    [InlineData("certs/server.pem")]
    public void Case29_key_text_file_lines_keep_prefixes_and_become_excluded_file_placeholders(string path)
    {
        (string diff, string[] keyText) = KeyFileDiff(path);
        if (path.EndsWith(".pem", StringComparison.Ordinal))
        {
            // A .pem is excluded only when it holds a private-key BEGIN marker.
            diff = diff.Replace(" " + keyText[0], " " + FakeSecretFactory.PemBegin(), StringComparison.Ordinal);
        }

        ExcludedDiff stored = Redactor().ExcludeFiles(diff);

        string[] input = Lines(diff);
        string[] output = Lines(stored.Text);
        Assert.Equal(input.Length, output.Length);

        // The csproj entry is untouched: only the excluded file is replaced.
        Assert.Equal(input[..12], output[..12]);

        string placeholder = output[12][1..];
        Assert.Matches(@"^\[\[REDACTED:EXCLUDED_FILE:[0-9a-f]{8}\]\]$", placeholder);
        Assert.Equal(" " + placeholder, output[12]);
        Assert.Equal("-" + placeholder, output[13]);
        Assert.Equal("+" + placeholder, output[14]);
        Assert.Equal(" " + placeholder, output[15]);
        Assert.Equal("@@ -10,1 +10,2 @@ " + placeholder, output[16]);
        Assert.Equal("-" + placeholder + "\r", output[17]);
        Assert.Equal("\\ No newline at end of file", output[18]);
        Assert.Equal("+" + placeholder, output[19]);
        Assert.Equal("+", output[20]);
        Assert.Equal("\\ No newline at end of file", output[21]);

        foreach (string secret in keyText)
        {
            Assert.DoesNotContain(secret, stored.Text, StringComparison.Ordinal);
        }

        Assert.Equal(DiffShape.Compute(diff), DiffShape.Compute(stored.Text), new ShapeComparer());

        string reason = path.EndsWith(".pem", StringComparison.Ordinal) ? FileExclusion.PrivateKeyPem : FileExclusion.KeyMaterialExtension;
        Assert.Equal([new ExcludedFile(path, DiffSide.Base, reason), new ExcludedFile(path, DiffSide.Head, reason)], stored.ExcludedFiles);
    }

    [Fact]
    public void Case29_redact_mode_applies_the_same_exclusion_and_keeps_the_shape()
    {
        (string diff, string[] keyText) = KeyFileDiff("deploy/signing.key");

        RedactedText result = Redactor().Redact(diff, Diff);

        Assert.Equal(Redactor().ExcludeFiles(diff).Text, result.Text);
        Assert.All(keyText, s => Assert.DoesNotContain(s, result.Text, StringComparison.Ordinal));
        Assert.Equal(DiffShape.Compute(diff), DiffShape.Compute(result.Text), new ShapeComparer());
        Assert.All(result.Records, r => Assert.Equal(RedactionCategories.ExcludedFile, r.Category));
    }

    [Fact]
    public void Case29_binary_pfx_in_the_diff_is_listed_as_excluded()
    {
        string diff = string.Join('\n',
            "diff --git a/tests/certs/client.pfx b/tests/certs/client.pfx",
            "new file mode 100644",
            "index 0000000..5555555",
            "Binary files /dev/null and b/tests/certs/client.pfx differ");

        ExcludedDiff stored = Redactor().ExcludeFiles(diff);

        Assert.Equal(diff, stored.Text);
        Assert.Equal([new ExcludedFile("tests/certs/client.pfx", DiffSide.Head, FileExclusion.KeyMaterialExtension)], stored.ExcludedFiles);
    }

    [Fact]
    public void Case29_negative_cleared_pem_without_private_key_and_ordinary_files_are_not_excluded()
    {
        string[] cert = ["-----BEGIN CERTIFICATE-----", new FakeSecretFactory(291).NextBase64(64), "-----END CERTIFICATE-----"];
        string diff = AddedFileDiff("certs/ca.pem", cert) + AddedFileDiff("src/App.cs", ["class App {}"]);
        Assert.Null(FileExclusion.Classify("certs/ca.pem", isBinary: false, string.Join('\n', cert)));

        ExcludedDiff stored = Redactor().ExcludeFiles(diff, clearedPaths: Set("certs/ca.pem"));

        Assert.Equal(diff, stored.Text);
        Assert.Empty(stored.ExcludedFiles);
    }

    private static HashSet<string> Set(params string[] paths) => new(paths, StringComparer.Ordinal);

    /// <summary>A .pem/.crt diff whose hunk shows only key body lines (Faramir probe P5).</summary>
    private static (string Diff, string[] Body) PartialPemDiff(string path, string? extraAdded = null)
    {
        var fakes = new FakeSecretFactory(294);
        string[] body = [fakes.NextBase64(64), fakes.NextBase64(64), fakes.NextBase64(64)];
        string diff = string.Join('\n',
            $"diff --git a/{path} b/{path}",
            "index 1111111..2222222 100644",
            $"--- a/{path}",
            $"+++ b/{path}",
            extraAdded is null ? "@@ -5,2 +5,2 @@" : "@@ -5,2 +5,3 @@",
            " " + body[0],
            "-" + body[1],
            "+" + body[2]) + (extraAdded is null ? "\n" : "\n+" + extraAdded + "\n");
        return (diff, body);
    }

    [Theory]
    [InlineData("certs/server.pem")]
    [InlineData("certs/server.crt")]
    [InlineData("certs/SERVER.PEM")]
    public void B2_a_pem_or_crt_diff_without_a_visible_begin_marker_is_excluded_by_default(string path)
    {
        (string diff, string[] body) = PartialPemDiff(path);

        ExcludedDiff stored = Redactor().ExcludeFiles(diff);
        RedactedText redacted = Redactor().Redact(diff, Diff);

        Assert.Equal([new ExcludedFile(path, DiffSide.Base, FileExclusion.PrivateKeyPem), new ExcludedFile(path, DiffSide.Head, FileExclusion.PrivateKeyPem)], stored.ExcludedFiles);
        Assert.All(body, b => Assert.DoesNotContain(b, stored.Text, StringComparison.Ordinal));
        Assert.All(body, b => Assert.DoesNotContain(b, redacted.Text, StringComparison.Ordinal));
        Assert.Equal(stored.Text, redacted.Text);

        // An unrelated cleared path or an empty set does not clear it.
        Assert.Equal(2, Redactor().ExcludeFiles(diff, clearedPaths: Set("certs/other.pem")).ExcludedFiles.Count);
        Assert.Equal(2, Redactor().ExcludeFiles(diff, clearedPaths: Set()).ExcludedFiles.Count);
    }

    [Fact]
    public void B2_a_cleared_crt_is_not_excluded()
    {
        (string diff, _) = PartialPemDiff("certs/server.crt");

        ExcludedDiff stored = Redactor().ExcludeFiles(diff, clearedPaths: Set("certs/server.crt"));
        RedactedText redacted = Redactor().Redact(diff, new RedactionContext(RedactionInputKind.DiffText) { ClearedPaths = Set("certs/server.crt") });

        Assert.Empty(stored.ExcludedFiles);
        Assert.Equal(diff, stored.Text);
        Assert.Equal(diff, redacted.Text);
    }

    [Fact]
    public void B2_a_cleared_path_with_a_begin_marker_in_the_hunk_is_still_excluded()
    {
        (string diff, string[] body) = PartialPemDiff("certs/server.pem", FakeSecretFactory.PemBegin());

        ExcludedDiff stored = Redactor().ExcludeFiles(diff, clearedPaths: Set("certs/server.pem"));

        Assert.Equal(2, stored.ExcludedFiles.Count);
        Assert.All(stored.ExcludedFiles, f => Assert.Equal(FileExclusion.PrivateKeyPem, f.Reason));
        Assert.All(body, b => Assert.DoesNotContain(b, stored.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void B2_a_renamed_pem_is_cleared_only_when_both_paths_are_cleared()
    {
        string body = new FakeSecretFactory(295).NextBase64(64);
        string diff = string.Join('\n',
            "diff --git a/certs/old.pem b/certs/new.pem",
            "similarity index 90%",
            "rename from certs/old.pem",
            "rename to certs/new.pem",
            "--- a/certs/old.pem",
            "+++ b/certs/new.pem",
            "@@ -1 +1 @@",
            "-x",
            "+" + body);

        Assert.Equal(2, Redactor().ExcludeFiles(diff, clearedPaths: Set("certs/new.pem")).ExcludedFiles.Count);
        Assert.Equal(2, Redactor().ExcludeFiles(diff, clearedPaths: Set("certs/old.pem")).ExcludedFiles.Count);
        Assert.Empty(Redactor().ExcludeFiles(diff, clearedPaths: Set("certs/old.pem", "certs/new.pem")).ExcludedFiles);
    }

    [Fact]
    public void R3_a_caller_excluded_path_that_is_not_pem_like_has_reason_caller_excluded()
    {
        string diff = AddedFileDiff("src/Generated/Secrets.cs", ["class Secrets {}"]);

        ExcludedDiff stored = Redactor().ExcludeFiles(diff, Set("src/Generated/Secrets.cs"));

        Assert.Equal([new ExcludedFile("src/Generated/Secrets.cs", DiffSide.Head, "caller-excluded")], stored.ExcludedFiles);
        Assert.StartsWith("+[[REDACTED:EXCLUDED_FILE:", Lines(stored.Text)[6], StringComparison.Ordinal);
    }

    [Fact]
    public void R3_git_binary_patch_data_lines_are_replaced_and_its_headers_kept()
    {
        var fakes = new FakeSecretFactory(296);
        string data1 = "z" + fakes.NextAlnum(60), data2 = "H" + fakes.NextAlnum(20);
        string diff = string.Join('\n',
            "diff --git a/assets/logo.png b/assets/logo.png",
            "new file mode 100644",
            "index 0000000..5555555",
            "GIT binary patch",
            "literal 1234",
            data1,
            "",
            "literal 0",
            data2,
            "literal junk " + data2,
            "");

        ExcludedDiff stored = Redactor().ExcludeFiles(diff);

        string[] input = Lines(diff);
        string[] output = Lines(stored.Text);
        Assert.Equal(input[..5], output[..5]);
        Assert.Matches(@"^\[\[REDACTED:EXCLUDED_FILE:[0-9a-f]{8}\]\]$", output[5]);
        Assert.Equal(["", "literal 0"], output[6..8]);
        Assert.Matches(@"^\[\[REDACTED:EXCLUDED_FILE:[0-9a-f]{8}\]\]$", output[8]);
        Assert.Matches(@"^\[\[REDACTED:EXCLUDED_FILE:[0-9a-f]{8}\]\]$", output[9]);
        Assert.Equal([new ExcludedFile("assets/logo.png", DiffSide.Head, FileExclusion.Binary)], stored.ExcludedFiles);
        Assert.Equal(stored.Text, Redactor().Redact(diff, Diff).Text);
    }

    [Fact]
    public void R3_a_non_key_binary_file_is_excluded_with_reason_binary_on_both_sides()
    {
        string diff = string.Join('\n',
            "diff --git a/assets/logo.png b/assets/logo.png",
            "index 1111111..2222222 100644",
            "Binary files a/assets/logo.png and b/assets/logo.png differ");

        ExcludedDiff stored = Redactor().ExcludeFiles(diff);

        Assert.Equal(diff, stored.Text);
        Assert.Equal([new ExcludedFile("assets/logo.png", DiffSide.Base, FileExclusion.Binary), new ExcludedFile("assets/logo.png", DiffSide.Head, FileExclusion.Binary)], stored.ExcludedFiles);
    }

    [Fact]
    public void Excluded_file_records_are_info()
    {
        (string diff, _) = KeyFileDiff("deploy/signing.key");

        RedactedText result = Redactor().Redact(diff, Diff);

        Assert.NotEmpty(result.Records);
        Assert.All(result.Records, r => Assert.Equal((RedactionCategories.ExcludedFile, Severity.Info, "file.excluded"), (r.Category, r.Severity, r.DetectorId)));
    }

    [Fact]
    public void Caller_supplied_paths_are_excluded()
    {
        string diff = AddedFileDiff("certs/partial.pem", [new FakeSecretFactory(292).NextBase64(64)]);

        ExcludedDiff stored = Redactor().ExcludeFiles(diff, new HashSet<string>(StringComparer.Ordinal) { "certs/partial.pem" });

        Assert.Equal([new ExcludedFile("certs/partial.pem", DiffSide.Head, FileExclusion.PrivateKeyPem)], stored.ExcludedFiles);
        Assert.StartsWith("+[[REDACTED:EXCLUDED_FILE:", Lines(stored.Text)[6], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a/b/client.PFX", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("key.p12", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("strong.snk", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("store.jks", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("app.keystore", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("tls.key", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("cert.der", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("vault.kdbx", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("id.ppk", false, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("logo.png", true, null, FileExclusion.Binary)]
    [InlineData("client.pfx", true, null, FileExclusion.KeyMaterialExtension)]
    [InlineData("server.pem", true, null, FileExclusion.Binary)]
    [InlineData("ca.pem", false, "-----BEGIN CERTIFICATE-----", null)]
    [InlineData("server.crt", false, null, FileExclusion.PrivateKeyPem)]
    [InlineData("src/App.cs", false, "class App {}", null)]
    public void Classifier_applies_the_section_3_8_rules(string path, bool binary, string? content, string? expected) =>
        Assert.Equal(expected, FileExclusion.Classify(path, binary, content));

    [Fact]
    public void Classifier_excludes_a_pem_holding_a_private_key()
    {
        string content = string.Join('\n', new FakeSecretFactory(293).PemKey(2));
        Assert.Equal(FileExclusion.PrivateKeyPem, FileExclusion.Classify("tls/server.pem", isBinary: false, content));
    }

    private sealed class ShapeComparer : IEqualityComparer<DiffShape.Shape>
    {
        public bool Equals(DiffShape.Shape? x, DiffShape.Shape? y) =>
            x is not null && y is not null && x.Fingerprint == y.Fingerprint
            && x.HunkRefs.SequenceEqual(y.HunkRefs) && x.FileRefs.SequenceEqual(y.FileRefs);

        public int GetHashCode(DiffShape.Shape obj) => obj.Fingerprint.GetHashCode(StringComparison.Ordinal);
    }
}
