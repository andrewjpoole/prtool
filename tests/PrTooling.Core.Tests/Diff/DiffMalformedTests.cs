using System.Text;
using PrTooling.Core.Diff;

namespace PrTooling.Core.Tests.Diff;

/// <summary>WI-02 acceptance (c): a malformed diff yields INV-DIFF-2 errors, never an exception.</summary>
public sealed class DiffMalformedTests
{
    private const string Header = "diff --git a/f.txt b/f.txt\nindex 1111111..2222222 100644\n--- a/f.txt\n+++ b/f.txt\n";

    /// <summary>A distinctive token placed in line content; no error message may echo it.</summary>
    private const string Canary = "CANARYxq7";

    public static TheoryData<string, string, int> Cases { get; } = new()
    {
        // name, diff text, expected 1-based error line
        { "preamble before the first entry", "From: someone\n" + Header + "@@ -1 +1 @@\n-a\n+b\n", 1 },
        { "body shorter than the counts", Header + "@@ -1,2 +1,2 @@\n-a\n+b\n", 5 },
        { "body longer than the counts", Header + "@@ -1 +1 @@\n-a\n+b\n+" + Canary + "\n", 8 },
        { "deleted line beyond the old count", Header + "@@ -1 +1,2 @@\n-a\n-" + Canary + "\n+b\n", 7 },
        { "body line without a prefix", Header + "@@ -1,2 +1,2 @@\n " + Canary + "\n" + Canary + "\n", 7 },
        { "empty line inside a body", Header + "@@ -1,2 +1,2 @@\n x\n\n", 7 },
        { "marker as the first body line", Header + "@@ -1 +1 @@\n\\ No newline at end of file\n-a\n+b\n", 6 },
        { "malformed hunk header", Header + "@@ -1,x +1 @@\n-a\n", 5 },
        { "hunk header without closing @@", Header + "@@ -1 +1\n-a\n+b\n", 5 },
        { "combined diff header", Header + "@@@ -1 -1 +1 @@@\n", 5 },
        { "number overflow in a header", Header + "@@ -99999999999 +1 @@\n-a\n+b\n", 5 },
        { "range end overflows", Header + "@@ -2147483647,2 +1 @@\n-a\n-b\n+c\n", 5 },
        { "non-empty range at line 0", Header + "@@ -0,1 +1 @@\n-a\n+b\n", 5 },
        { "zero lines on both sides", Header + "@@ -0,0 +0,0 @@\n", 5 },
        { "hunk before the --- and +++ lines", "diff --git a/f.txt b/f.txt\n@@ -1 +1 @@\n-a\n+b\n", 2 },
        { "--- without +++", "diff --git a/f.txt b/f.txt\n--- a/f.txt\n@@ -1 +1 @@\n", 2 },
        { "unrecognised extended header", "diff --git a/f.txt b/f.txt\n" + Canary + " header\n", 2 },
        { "junk after a hunk", Header + "@@ -1 +1 @@\n-a\n+b\n" + Canary + "\n", 8 },
        { "line after a Binary files line", "diff --git a/b.bin b/b.bin\nBinary files a/b.bin and b/b.bin differ\n" + Canary + "\n", 3 },
        { "--- path without the a/ prefix", "diff --git a/f.txt b/f.txt\n--- f.txt\n+++ b/f.txt\n", 2 },
        { "+++ path without the b/ prefix", "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ f.txt\n", 3 },
        { "malformed quoted path", "diff --git a/f b/f\n--- \"a/f\\q\"\n+++ b/f\n", 2 },
        { "unterminated quoted path", "diff --git a/f b/f\nrename from \"f\nrename to g\n", 2 },
        { "CRLF-converted headers put CR into the path", "diff --git a/f.txt b/f.txt\r\nold mode 100644\r\nnew mode 100755\r\n", 1 },
        { "dot-dot path segment", "diff --git a/../f b/../f\nold mode 100644\nnew mode 100755\n", 1 },
        { "backslash in a path", "diff --git a/x b/x\n--- \"a/x\\\\y\"\n+++ \"b/x\\\\y\"\n@@ -1 +1 @@\n-a\n+b\n", 1 },
        { "empty path segment", "diff --git a/x//y b/x//y\nold mode 100644\nnew mode 100755\n", 1 },
        { "both sides /dev/null", "diff --git a/f b/f\n--- /dev/null\n+++ /dev/null\n@@ -0,0 +1 @@\n+a\n", 1 },
        { "rename from without rename to", "diff --git a/f b/g\nrename from f\n", 1 },
        { "new and deleted at once", "diff --git a/f b/f\nnew file mode 100644\ndeleted file mode 100644\n", 1 },
        { "ambiguous diff --git names", "diff --git a/x b/y b/z\nold mode 100644\nnew mode 100755\n", 1 },
        { "duplicate (oldPath, newPath) pair", "diff --git a/f b/f\nold mode 100644\nnew mode 100755\ndiff --git a/f b/f\nold mode 100755\nnew mode 100644\n", 4 },
        { "duplicate hunk in one entry (ref collision)", Header + "@@ -1 +1 @@\n-a\n+b\n@@ -1 +1 @@\n-a\n+b\n", 8 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Malformed_diff_reports_INV_DIFF_2_at_the_offending_line(string name, string diff, int expectedLine)
    {
        DiffParseResult result = Parse(Encoding.UTF8.GetBytes(diff));

        Assert.False(result.Succeeded, name);
        Assert.Null(result.Diff);
        DiffError error = Assert.Single(result.Errors);
        Assert.Equal(DiffParser.ErrorCode, error.Code);
        Assert.Equal("INV-DIFF-2", error.Code);
        Assert.Equal(expectedLine, error.DiffLineNumber);
        Assert.DoesNotContain(Canary, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_utf8_in_a_path_is_an_error()
    {
        byte[] diff = [.. "diff --git a/"u8, 0xC3, 0x28, .. " b/x\nold mode 100644\nnew mode 100755\n"u8];

        DiffError error = Assert.Single(Parse(diff).Errors);
        Assert.Equal((DiffParser.ErrorCode, 1), (error.Code, error.DiffLineNumber));
    }

    [Fact]
    public void Invalid_utf8_in_line_content_is_not_an_error()
    {
        // Content is never decoded: a Latin-1 byte in a '+' line parses.
        byte[] diff = [.. Encoding.UTF8.GetBytes(Header + "@@ -1 +1 @@\n-a\n+"), 0xE9, (byte)'\n'];

        Assert.True(Parse(diff).Succeeded);
    }

    [Theory]
    [InlineData("add.diff")]
    [InlineData("quoted-paths.diff")]
    [InlineData("no-newline-at-eof.diff")]
    [InlineData("binary.diff")]
    [InlineData("crlf-content.diff")]
    [InlineData("multi-hunk.diff")]
    public void Random_mutations_never_throw(string fixture)
    {
        // Seeded fuzz over the fixtures: truncation, byte replacement, line deletion and duplication.
        // Whatever the outcome, there is no exception, every error is INV-DIFF-2 with a line in
        // range, and a successful parse still has one line unit per body '+'/'-' line.
        byte[] original = DiffTestData.Fixture(fixture);
        const int Seed = 20261210;
        var random = new Random(Seed);
        byte[] alphabet = "+- \\@\n\r\t\"/abdgif0123,"u8.ToArray();

        for (int iteration = 0; iteration < 2000; iteration++)
        {
            byte[] mutated = Mutate(original, random, alphabet);
            DiffParseResult result;
            try
            {
                result = DiffParser.Parse(mutated);
            }
            catch (Exception ex)
            {
                Assert.Fail($"seed {Seed}, iteration {iteration}: {ex.GetType().Name}");
                throw;
            }

            int lineCount = mutated.Count(b => b == (byte)'\n') + 1;
            Assert.All(result.Errors, e => Assert.True(e.Code == DiffParser.ErrorCode && e.DiffLineNumber >= 1 && e.DiffLineNumber <= lineCount, $"seed {Seed}, iteration {iteration}"));
            Assert.Equal(result.Errors.Count == 0, result.Succeeded);
            if (result.Diff is { } diff)
            {
                int bodyUnits = diff.Files.SelectMany(f => f.Hunks).SelectMany(h => h.Lines).Count(l => l.Kind is DiffLineKind.Added or DiffLineKind.Deleted);
                Assert.Equal(bodyUnits, diff.LineUnits.Count);
            }
        }
    }

    private static DiffParseResult Parse(byte[] diff) => DiffParser.Parse(diff);

    private static byte[] Mutate(byte[] source, Random random, byte[] alphabet)
    {
        var lines = Encoding.Latin1.GetString(source).Split('\n').ToList();
        switch (random.Next(4))
        {
            case 0:
                return source[..random.Next(source.Length + 1)];
            case 1:
                byte[] copy = (byte[])source.Clone();
                for (int k = random.Next(1, 4); k > 0 && copy.Length > 0; k--)
                {
                    copy[random.Next(copy.Length)] = random.Next(5) == 0 ? (byte)random.Next(256) : alphabet[random.Next(alphabet.Length)];
                }

                return copy;
            case 2:
                lines.RemoveAt(random.Next(lines.Count));
                break;
            default:
                int at = random.Next(lines.Count);
                lines.Insert(at, lines[at]);
                break;
        }

        return Encoding.Latin1.GetBytes(string.Join('\n', lines));
    }
}
