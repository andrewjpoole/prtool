using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool purge</c> (M0-plan WI-06 "Also"; threat model §1.1 item 7): deletes fixtures/raw/ and
/// .prtool/ under the solution root only after the exact confirmation word. All in a temporary tree.
/// </summary>
public sealed class PurgeCommandTests
{
    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(ConfigTestTree tree, string input, string? currentDirectory = null)
    {
        CliHost host = tree.Host(new FakeProcessRunner(), currentDirectory) with { Input = new StringReader(input) };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(["purge"], stdout, stderr, _ => null, host);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>The real path purge prints and deletes (temp directories can sit behind a link, e.g. /var on macOS).</summary>
    private static string Real(ConfigTestTree tree, string target) => PurgeCommand.RealPath(tree.SolutionRoot) + "/" + target;

    private static (string Raw, string Prtool) Populate(ConfigTestTree tree)
    {
        string raw = Path.Combine(tree.SolutionRoot, "fixtures", "raw");
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(raw, "example-org", "example-repo", "42", "manifest.json"), "{}");
        tree.WriteFile(Path.Combine(prtool, "git", "example-org", "example-repo", "HEAD"), "x");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "not a real key");
        return (raw, prtool);
    }

    [Fact]
    public async Task The_confirmation_word_deletes_fixtures_raw_and_prtool_including_git_and_the_key()
    {
        using var tree = new ConfigTestTree();
        (string raw, string prtool) = Populate(tree);
        string synthetic = tree.WriteFile(Path.Combine(tree.SolutionRoot, "fixtures", "synthetic", "keep.txt"), "keep");

        (int exitCode, string output, _) = await RunAsync(tree, "purge\n");

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(raw));
        Assert.False(Directory.Exists(prtool));
        Assert.True(File.Exists(synthetic), "only fixtures/raw is deleted, not fixtures/");
        Assert.Contains("Deleted " + Real(tree, "fixtures/raw") + "\n", output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("Deleted " + Real(tree, ".prtool") + "\n", output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("y\n")]
    [InlineData("yes\n")]
    [InlineData("PURGE\n")]
    [InlineData("purge it\n")]
    [InlineData(" purge\n")]
    [InlineData("purge \n")]
    [InlineData("\tpurge\n")]
    [InlineData("purge\t\n")]
    public async Task Anything_but_the_confirmation_word_deletes_nothing(string input)
    {
        using var tree = new ConfigTestTree();
        (string raw, string prtool) = Populate(tree);

        (int exitCode, string output, _) = await RunAsync(tree, input);

        Assert.Equal(PurgeCommand.NotConfirmedExitCode, exitCode);
        Assert.True(Directory.Exists(raw));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains("Nothing was deleted", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_existing_targets_are_listed_and_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");

        (int exitCode, string output, _) = await RunAsync(tree, "purge\n");

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(prtool));
        Assert.DoesNotContain(Path.Combine("fixtures", "raw"), output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_to_purge_needs_no_confirmation()
    {
        using var tree = new ConfigTestTree();
        (int exitCode, string output, _) = await RunAsync(tree, string.Empty);
        Assert.Equal(0, exitCode);
        Assert.Contains("Nothing to purge", output, StringComparison.Ordinal);
    }

    private static void AssertRefusedBeforeAsking(int exitCode, string output)
    {
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.DoesNotContain("Type '", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Deleted", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_linked_fixtures_parent_is_refused_and_nothing_is_deleted()
    {
        // Faramir WI-06 B2: fixtures/ (tracked, so a commit can make it a link) points elsewhere;
        // purge must not delete elsewhere/raw, and prints where the spelled path really goes.
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        string precious = tree.WriteFile(Path.Combine(elsewhere, "raw", "precious.txt"), "keep");
        Directory.CreateSymbolicLink(Path.Combine(tree.SolutionRoot, "fixtures"), elsewhere);

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(precious));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains(PurgeCommand.RealPath(Path.Combine(elsewhere, "raw"))!, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fixtures_raw_target_that_is_a_link_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        string precious = tree.WriteFile(Path.Combine(elsewhere, "precious.txt"), "keep");
        ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.SolutionRoot, "fixtures"));
        Directory.CreateSymbolicLink(Path.Combine(tree.SolutionRoot, "fixtures", "raw"), elsewhere);

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(precious));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains(PurgeCommand.RealPath(elsewhere)!, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dangling_link_at_a_target_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.SolutionRoot, "fixtures"));
        Directory.CreateSymbolicLink(Path.Combine(tree.SolutionRoot, "fixtures", "raw"), Path.Combine(tree.Root, "missing"));

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains("cannot be read", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fixtures_raw_target_that_is_a_file_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        string raw = tree.WriteFile(Path.Combine(tree.SolutionRoot, "fixtures", "raw"), "a file");

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(raw));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains("is a file", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_prtool_target_that_is_a_file_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string raw = Path.Combine(tree.SolutionRoot, "fixtures", "raw");
        string snapshot = tree.WriteFile(Path.Combine(raw, "example-org", "example-repo", "42", "manifest.json"), "{}");
        string prtool = tree.WriteFile(Path.Combine(tree.SolutionRoot, ".prtool"), "a file");

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(snapshot));
        Assert.True(File.Exists(prtool));
        Assert.Contains("is a file", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_root_reached_through_a_link_purges_the_real_targets_and_prints_real_paths()
    {
        // The parent of .prtool is the root itself: a root reached through a link is legitimate, and
        // the targets are checked against (and deleted at) the root's real path.
        using var tree = new ConfigTestTree();
        (string raw, string prtool) = Populate(tree);
        string linkedSolution = Path.Combine(tree.Root, "linked-solution");
        Directory.CreateSymbolicLink(linkedSolution, tree.SolutionRoot);
        string linkedStart = Path.Combine(linkedSolution, Path.GetRelativePath(tree.SolutionRoot, tree.StartDirectory));
        CliHost host = new CliHost(linkedStart, () => tree.Root, new FakeProcessRunner()) with { Input = new StringReader("purge\n") };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        string realPrtool = Real(tree, ".prtool");

        int exitCode = await CliApp.RunAsync(["purge"], stdout, stderr, _ => null, host);

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(raw));
        Assert.False(Directory.Exists(prtool));
        Assert.Contains("Deleted " + realPrtool, stdout.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(linkedSolution, stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_target_that_is_a_link_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        (string raw, _) = Populate(tree);
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        File.WriteAllText(Path.Combine(elsewhere, "precious.txt"), "keep");
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        Directory.Delete(prtool, recursive: true);
        Directory.CreateSymbolicLink(prtool, elsewhere);

        (int exitCode, _, string error) = await RunAsync(tree, "purge\n");

        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.Contains("symbolic link", error, StringComparison.Ordinal);
        Assert.Contains(PurgeCommand.RealPath(elsewhere)!, error, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(elsewhere, "precious.txt")));
        Assert.True(Directory.Exists(raw), "nothing is deleted when any target is refused");
    }

    [Fact]
    public async Task A_link_inside_a_target_is_removed_without_following_it()
    {
        using var tree = new ConfigTestTree();
        (string raw, _) = Populate(tree);
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        File.WriteAllText(Path.Combine(elsewhere, "precious.txt"), "keep");
        Directory.CreateSymbolicLink(Path.Combine(raw, "link-out"), elsewhere);

        (int exitCode, _, _) = await RunAsync(tree, "purge\n");

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(raw));
        Assert.True(File.Exists(Path.Combine(elsewhere, "precious.txt")));
    }

    [Fact]
    public async Task The_root_comes_from_the_binary_location_not_the_current_directory()
    {
        using var tree = new ConfigTestTree();
        Populate(tree);
        string checkout = tree.CreatePlantedCheckout();
        string plantedRaw = ConfigTestTree.CreatePrivateDirectory(Path.Combine(checkout, "fixtures", "raw"));

        (int exitCode, string output, _) = await RunAsync(tree, "purge\n", currentDirectory: checkout);

        Assert.Equal(0, exitCode);
        Assert.True(Directory.Exists(plantedRaw));
        Assert.DoesNotContain(checkout, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_solution_root_purge_refuses()
    {
        using var tree = new ConfigTestTree(withSolution: false);
        (int exitCode, _, string error) = await RunAsync(tree, "purge\n");
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.Contains("nothing to purge", error, StringComparison.Ordinal);
    }
}
