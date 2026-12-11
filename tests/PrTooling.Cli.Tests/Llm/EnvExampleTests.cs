using System.Text.RegularExpressions;
using PrTooling.Llm;

namespace PrTooling.Cli.Tests.Llm;

/// <summary>
/// M0-plan WI-08 (e), threat model T-CR-5: <c>.env.example</c> lists every variable prtool reads, one
/// comment line each, and no line assigns a non-empty value. Failure messages give line numbers only.
/// </summary>
public sealed partial class EnvExampleTests
{
    /// <summary>
    /// The variables prtool reads, listed independently of the code (RA-2). PATH is read only to find
    /// the gh executable; it is system state, not prtool configuration, and is not listed. GH_TOKEN is
    /// never read (gh uses its own store).
    /// </summary>
    private static readonly string[] Expected =
    [
        "ANTHROPIC_BASE_URL",
        "ANTHROPIC_CUSTOM_HEADERS",
        "ANTHROPIC_MODEL",
        "ANTHROPIC_DEFAULT_SONNET_MODEL",
        "OTEL_EXPORTER_OTLP_ENDPOINT",
    ];

    [Fact]
    public void The_code_reads_exactly_the_listed_variables()
    {
        string[] code = [.. LlmEnvironment.VariableNames, CliTelemetry.OtlpEndpointVariable];

        Assert.True(Expected.ToHashSet(StringComparer.Ordinal).SetEquals(code));
    }

    [Fact]
    public void Env_example_lists_every_variable_with_a_comment_and_no_value()
    {
        string path = Path.Combine(SolutionRoot(), ".env.example");

        // Pending on the user (WI-08 (e)): agents may not create or read .env.* files (deny rules, T-AG-1),
        // so the user adds this file. Once it is committed this test always runs.
        Assert.SkipUnless(File.Exists(path), "pending: .env.example is added by the user (agents are denied .env.* files)");

        string[] lines = File.ReadAllLines(path);
        var names = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            Assert.True(EmptyAssignment().IsMatch(line), $".env.example line {i + 1} is not a comment, a blank line or NAME= with no value.");
            Assert.True(i > 0 && lines[i - 1].StartsWith("# ", StringComparison.Ordinal), $".env.example line {i + 1} has no comment line before it.");
            names.Add(line[..^1]);
        }

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.True(Expected.ToHashSet(StringComparer.Ordinal).SetEquals(names), ".env.example does not list exactly the variables prtool reads.");
    }

    [Theory]
    [InlineData("ANTHROPIC_BASE_URL=", true)]
    [InlineData("ANTHROPIC_BASE_URL=x", false)]
    [InlineData("ANTHROPIC_BASE_URL= ", false)]
    [InlineData("ANTHROPIC_BASE_URL=\"\"", false)]
    [InlineData("export ANTHROPIC_BASE_URL=", false)]
    [InlineData(" ANTHROPIC_BASE_URL=", false)]
    [InlineData("ANTHROPIC_BASE_URL", false)]
    public void The_line_rule_accepts_only_an_empty_assignment(string line, bool expected) =>
        Assert.Equal(expected, EmptyAssignment().IsMatch(line));

    [GeneratedRegex(@"\A[A-Z][A-Z0-9_]*=\z", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyAssignment();

    private static string SolutionRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "PrTooling.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory ?? throw new InvalidOperationException("solution root not found");
    }
}
