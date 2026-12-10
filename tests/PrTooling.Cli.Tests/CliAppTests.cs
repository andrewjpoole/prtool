namespace PrTooling.Cli.Tests;

public sealed class CliAppTests
{
    private static readonly Func<string, string?> NoEnvironment = _ => null;

    [Fact]
    public async Task Version_prints_the_cli_assembly_version_and_exits_zero()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exitCode = await CliApp.RunAsync(["--version"], output, error, NoEnvironment);

        Assert.Equal(0, exitCode);
        Assert.Equal(CliApp.Version, output.ToString().Trim());
        Assert.StartsWith("0.1.0", CliApp.Version, StringComparison.Ordinal);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task Invalid_otel_value_is_a_usage_error_without_a_stack_trace()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exitCode = await CliApp.RunAsync(["--otel", "bogus"], output, error, NoEnvironment);

        Assert.NotEqual(0, exitCode);
        Assert.DoesNotContain("   at ", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", error.ToString(), StringComparison.Ordinal);
    }
}
