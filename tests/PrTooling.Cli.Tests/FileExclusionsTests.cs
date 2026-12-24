using System.Text;
using PrTooling.Cli.Fetch;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

public sealed class FileExclusionsTests
{
    private const string Diff =
        "diff --git a/src/a.cs b/src/a.cs\n" +
        "index 111..222 100644\n" +
        "--- a/src/a.cs\n" +
        "+++ b/src/a.cs\n" +
        "@@ -1,2 +1,2 @@ class A\n" +
        " keep\n" +
        "-old\n" +
        "+new\n" +
        "diff --git a/certs/ca.pem b/certs/ca.pem\n" +
        "index 333..444 100644\n" +
        "--- a/certs/ca.pem\n" +
        "+++ b/certs/ca.pem\n" +
        "@@ -1,2 +1,2 @@ MIIBVwIBADANBgkq\n" +
        " ctx\r\n" +
        "-gone\n" +
        "+--- here\n" +
        "\\ No newline at end of file\n";

    private static ExcludedDiff Run(string diff)
    {
        DiffParseResult parsed = DiffParser.Parse(Encoding.UTF8.GetBytes(diff));
        Assert.True(parsed.Succeeded);
        return FileExclusions.Apply(diff, parsed.Diff!);
    }

    [Fact]
    public void An_excluded_file_keeps_its_shape_and_loses_its_content()
    {
        ExcludedDiff result = Run(Diff);

        Assert.Equal(
            "diff --git a/certs/ca.pem b/certs/ca.pem\n" +
            "index 333..444 100644\n" +
            "--- a/certs/ca.pem\n" +
            "+++ b/certs/ca.pem\n" +
            "@@ -1,2 +1,2 @@ [[EXCLUDED_FILE:2]]\n" +
            " [[EXCLUDED_FILE:2]]\r\n" +
            "-[[EXCLUDED_FILE:2]]\n" +
            "+[[EXCLUDED_FILE:2]]\n" +
            "\\ No newline at end of file\n",
            result.Text[result.Text.IndexOf("diff --git a/certs", StringComparison.Ordinal)..]);
        Assert.Equal(Diff.Split('\n').Length, result.Text.Split('\n').Length);
        Assert.DoesNotContain("gone", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Other_files_are_untouched_and_the_hunk_structure_still_parses()
    {
        ExcludedDiff result = Run(Diff);

        Assert.StartsWith(Diff[..Diff.IndexOf("diff --git a/certs", StringComparison.Ordinal)], result.Text, StringComparison.Ordinal);
        Assert.True(DiffParser.Parse(Encoding.UTF8.GetBytes(result.Text)).Succeeded);
    }

    [Fact]
    public void The_list_names_each_side_with_a_one_based_index_and_a_reason()
    {
        ExcludedDiff result = Run(Diff);

        Assert.Equal(
            [new ExcludedFile("certs/ca.pem", Side.Base, "private-key-pem"), new ExcludedFile("certs/ca.pem", Side.Head, "private-key-pem")],
            result.ExcludedFiles);
        Assert.Equal("[[EXCLUDED_FILE:7]]", FileExclusions.Placeholder(7));
    }

    [Theory]
    [InlineData("a/client.PFX", "key-material-extension")]
    [InlineData("a/server.crt", "private-key-pem")]
    [InlineData("a/readme.md", null)]
    public void Reason_follows_the_extension(string path, string? expected) =>
        Assert.Equal(expected, FileExclusions.Reason(path, isBinary: false));

    [Fact]
    public void A_binary_file_is_excluded_as_binary() =>
        Assert.Equal("binary", FileExclusions.Reason("img/logo.png", isBinary: true));
}
