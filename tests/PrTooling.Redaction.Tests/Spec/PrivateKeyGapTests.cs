using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// WI-R3a gap fills for redaction-spec §8 cases 2 and 33 on the §3.1 multi-line block. Assertions
/// are on whole output lines (user directive). The mutant each test kills is in Spec/TRACEABILITY.md.
/// </summary>
public sealed class PrivateKeyGapTests
{
    private const string BlockLine = @"\[\[REDACTED:PRIVATE_KEY:([0-9a-f]{8})\]\]";

    private static string ModifiedFileDiff(string path, params string[] hunkLines) =>
        string.Join('\n', new[]
        {
            $"diff --git a/{path} b/{path}",
            "index 1111111..2222222 100644",
            $"--- a/{path}",
            $"+++ b/{path}",
        }.Concat(hunkLines));

    /// <summary>The block id of a whole output line that is exactly <paramref name="prefix"/> plus a PRIVATE_KEY placeholder.</summary>
    private static string BlockId(string line, string prefix = "")
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(line, "^" + System.Text.RegularExpressions.Regex.Escape(prefix) + BlockLine + "$");
        Assert.True(m.Success, "not a whole-line PRIVATE_KEY placeholder");
        return m.Groups[1].Value;
    }

    [Fact]
    public void Case02_removed_side_key_without_end_marker_stops_at_its_hunk_boundary()
    {
        // The existing case 2 tests stop a head-side (context/added) block at the hunk boundary. This is
        // the base side (RA-2, both sides): removed lines of the next hunk are a new base view.
        var fakes = new FakeSecretFactory(2001);
        string[] partial = [FakeSecretFactory.PemBegin("EC "), fakes.NextBase64(64), fakes.NextBase64(64)];
        string diff = ModifiedFileDiff("deploy/notes.txt",
            "@@ -1,3 +1,1 @@",
            "-" + partial[0],
            "-" + partial[1],
            "-" + partial[2],
            "+rotated",
            "@@ -20,1 +18,1 @@",
            "-old setting",
            "+new setting");

        string[] output = Lines(Redactor().Redact(diff, Diff).Text);
        string[] input = Lines(diff);

        Assert.Equal(input.Length, output.Length);
        string id = BlockId(output[5], "-");
        Assert.Equal(id, BlockId(output[6], "-"));
        Assert.Equal(id, BlockId(output[7], "-"));
        Assert.Equal("+rotated", output[8]);
        Assert.Equal(input[9..], output[9..]);
    }

    [Fact]
    public void Case33_a_private_key_block_has_the_same_id_in_the_diff_in_head_content_and_in_another_file()
    {
        // The existing case 33 test uses a single-line token. The block id is computed over the block's
        // content after the diff prefix, so the "+" prefix must not change it.
        string[] key = new FakeSecretFactory(33001).PemKey(bodyLines: 3);
        string[] other = new FakeSecretFactory(33002).PemKey(bodyLines: 3);
        var redactor = Redactor();

        string[] diffOut = Lines(redactor.Redact(AddedFileDiff("config/signing.txt", key), Diff).Text);
        string[] headOut = Lines(redactor.Redact(string.Join('\n', key), File("config/signing.txt")).Text);
        string[] otherFileOut = Lines(redactor.Redact(string.Join('\n', key), File("deploy/copy.txt")).Text);
        string[] otherKeyOut = Lines(redactor.Redact(string.Join('\n', other), File("config/signing.txt")).Text);
        string[] otherInstallOut = Lines(new Redactor(KeyB()).Redact(string.Join('\n', key), File("config/signing.txt")).Text);

        string diffId = BlockId(diffOut[6], "+");
        Assert.Equal(6 + key.Length + 1, diffOut.Length);
        Assert.All(diffOut[6..^1], l => Assert.Equal(diffId, BlockId(l, "+")));
        Assert.Equal(string.Empty, diffOut[^1]);
        Assert.All(headOut, l => Assert.Equal(diffId, BlockId(l)));
        Assert.All(otherFileOut, l => Assert.Equal(diffId, BlockId(l)));
        Assert.All(otherKeyOut, l => Assert.NotEqual(diffId, BlockId(l)));
        Assert.All(otherInstallOut, l => Assert.NotEqual(diffId, BlockId(l)));
    }
}
