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
        Assert.Contains(raw, output, StringComparison.Ordinal);
        Assert.Contains(prtool, output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("y\n")]
    [InlineData("yes\n")]
    [InlineData("PURGE\n")]
    [InlineData("purge it\n")]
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
