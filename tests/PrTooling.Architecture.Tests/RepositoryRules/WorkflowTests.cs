using System.Text.RegularExpressions;

namespace PrTooling.Architecture.Tests.RepositoryRules;

/// <summary>ADR-0001 §8 and threat model T-SC-3: shape of the CI workflow.</summary>
public sealed partial class WorkflowTests
{
    private static readonly string Workflow = File.ReadAllText(Path.Combine(RepoLayout.Root, ".github", "workflows", "ci.yml"));

    [Fact]
    public void Every_action_is_pinned_by_full_commit_sha()
    {
        string[] uses = UsesLine().Matches(Workflow).Select(m => m.Groups[1].Value).ToArray();

        Assert.NotEmpty(uses);
        Assert.All(uses, u => Assert.Matches(@"^[\w.-]+/[\w.-]+@[0-9a-f]{40}$", u));
    }

    [Fact]
    public void Permissions_are_read_only_and_no_secrets_are_used()
    {
        Assert.Contains("permissions:\n  contents: read", Workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.", Workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("write", Workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void Checkout_fetches_full_history_for_gitleaks()
    {
        Assert.Contains("fetch-depth: 0", Workflow, StringComparison.Ordinal);
        Assert.Contains("eng/gitleaks.sh history", Workflow, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("eng/check-fixtures-paths.sh")]
    [InlineData("dotnet restore --locked-mode")]
    [InlineData("dotnet build --no-restore -c Release -warnaserror")]
    [InlineData("dotnet test --no-build -c Release")]
    [InlineData("dotnet format --verify-no-changes")]
    [InlineData("global-json-file: global.json")]
    public void Workflow_runs_the_required_step(string step)
    {
        Assert.Contains(step, Workflow, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"uses:\s*(\S+)")]
    private static partial Regex UsesLine();
}
