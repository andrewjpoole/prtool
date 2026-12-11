using PrTooling.Cli.Configuration;

namespace PrTooling.Cli.Tests.Configuration;

/// <summary>
/// Changing the process current directory affects every test, so these run alone.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessCurrentDirectoryGroup
{
    public const string Name = "Process current directory";
}

/// <summary>
/// M0-plan WI-05 (e) planted file (threat model T-CR-8): a fake benchmark checkout with its own
/// .git, PrTooling.slnx and prtool.local.json listing other values is never loaded, whatever the
/// current directory is.
/// </summary>
[Collection(ProcessCurrentDirectoryGroup.Name)]
public sealed class PlantedConfigTests
{
    [Fact]
    public void With_a_valid_solution_root_file_the_solution_root_values_win()
    {
        using var tree = new ConfigTestTree();
        tree.CreatePlantedCheckout();
        tree.WriteSolutionConfig(ConfigTestTree.ValidBoth);

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, null, ConfigKeys.AllowedRepositories | ConfigKeys.LlmAllowedHosts);

        AssertSolutionValues(config);
    }

    [Fact]
    public void With_no_solution_root_file_and_no_config_the_planted_file_is_not_used()
    {
        using var tree = new ConfigTestTree();
        tree.CreatePlantedCheckout();

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() =>
            LocalConfigLoader.Load(tree.StartDirectory, null, ConfigKeys.AllowedRepositories));

        Assert.DoesNotContain("checkout", ex.Message, StringComparison.Ordinal);
        Assert.Contains(tree.SolutionConfigPath, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_current_directory_in_the_checkout_the_solution_root_values_still_win()
    {
        using var tree = new ConfigTestTree();
        string checkout = tree.CreatePlantedCheckout();
        tree.WriteSolutionConfig(ConfigTestTree.ValidBoth);

        await InDirectoryAsync(checkout, async () =>
        {
            LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, null, ConfigKeys.AllowedRepositories | ConfigKeys.LlmAllowedHosts);
            AssertSolutionValues(config);

            // Through the command too, with the production current-directory source.
            var runner = FakeProcessRunner.HealthyGh();
            var host = new CliHost(tree.StartDirectory, Directory.GetCurrentDirectory, runner);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exitCode = await CliApp.RunAsync(["check"], stdout, stderr, CheckCommandTests.Env(tree), host);

            Assert.Equal(0, exitCode);
            Assert.Contains("allowedRepositories=[example-org/example-repo]", stderr.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("planted", stderr.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task With_the_current_directory_in_the_checkout_and_no_solution_root_file_the_command_fails_closed()
    {
        using var tree = new ConfigTestTree();
        string checkout = tree.CreatePlantedCheckout();

        await InDirectoryAsync(checkout, async () =>
        {
            Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, ConfigKeys.AllowedRepositories));

            var runner = FakeProcessRunner.HealthyGh();
            var host = new CliHost(tree.StartDirectory, Directory.GetCurrentDirectory, runner);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exitCode = await CliApp.RunAsync(["check"], stdout, stderr, CheckCommandTests.Env(tree), host);

            Assert.Equal(2, exitCode);
            Assert.DoesNotContain("planted", stderr.ToString(), StringComparison.Ordinal);
            Assert.Empty(runner.Requests);
        });
    }

    private static void AssertSolutionValues(LocalConfig config)
    {
        Assert.Equal(["example-org/example-repo"], config.AllowedRepositories!.Select(r => r.ToString()));
        Assert.Equal(["gateway.example.net"], config.LlmAllowedHosts);
        Assert.DoesNotContain("checkout", config.Path, StringComparison.Ordinal);
    }

    private static async Task InDirectoryAsync(string directory, Func<Task> action)
    {
        string original = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(directory);
        try
        {
            await action();
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
        }
    }
}
