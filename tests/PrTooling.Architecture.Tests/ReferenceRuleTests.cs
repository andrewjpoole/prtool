namespace PrTooling.Architecture.Tests;

/// <summary>
/// ADR-0001 §4 reference rules (M0-plan WI-01 (d); redaction-spec test 40, reference clauses).
/// Each rule is checked twice: on the project files (catches references the compiler drops because
/// nothing uses them yet) and on assembly metadata (GetReferencedAssemblies, as the ADR specifies).
/// </summary>
public sealed class ReferenceRuleTests
{
    public static TheoryData<string> RuleProjects { get; } = new(DependencyRules.All.Keys.Order(StringComparer.Ordinal));

    [Fact]
    public void Every_src_project_has_a_dependency_rule()
    {
        string[] missing = RepoLayout.SrcProjects.Keys
            .Where(p => !DependencyRules.All.ContainsKey(p))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(missing.Length == 0, $"Add an ADR-0001 §4 rule for: {string.Join(", ", missing)}");
    }

    [Fact]
    public void Every_src_project_is_referenced_by_the_architecture_tests()
    {
        string self = Path.Combine(RepoLayout.TestsDirectory, "PrTooling.Architecture.Tests", "PrTooling.Architecture.Tests.csproj");
        IReadOnlySet<string> referenced = RepoLayout.ProjectReferences(self);

        string[] missing = RepoLayout.SrcProjects.Keys.Where(p => !referenced.Contains(p)).Order(StringComparer.Ordinal).ToArray();

        Assert.True(missing.Length == 0, $"Reference these projects from PrTooling.Architecture.Tests so their rules run: {string.Join(", ", missing)}");
    }

    [Fact]
    public void The_M0_projects_exist()
    {
        // Guards against a rename silently turning M0 rules into skips.
        string[] m0 =
        [
            DependencyRules.Core, DependencyRules.Redaction, DependencyRules.GitHub, DependencyRules.Store,
            DependencyRules.StoreEvaluation, DependencyRules.Llm, DependencyRules.Cli,
        ];

        Assert.All(m0, p => Assert.True(RepoLayout.SrcProjects.ContainsKey(p), $"{p} is missing from src/"));
    }

    [Theory]
    [MemberData(nameof(RuleProjects))]
    public void Direct_project_references_are_on_the_allowlist(string project)
    {
        string path = RequireProject(project);
        DependencyRule rule = DependencyRules.All[project];
        if (rule.AllowedDirect is null)
        {
            return;
        }

        string[] violations = RepoLayout.ProjectReferences(path)
            .Where(r => !rule.AllowedDirect.Contains(r))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(violations.Length == 0, $"{project} must not reference {string.Join(", ", violations)} (ADR-0001 §4).");
    }

    [Theory]
    [MemberData(nameof(RuleProjects))]
    public void Direct_assembly_references_are_on_the_allowlist(string project)
    {
        RequireProject(project);
        DependencyRule rule = DependencyRules.All[project];
        if (rule.AllowedDirect is null)
        {
            return;
        }

        string[] violations = LoadedAssemblies.SolutionReferences(project)
            .Where(r => !rule.AllowedDirect.Contains(r))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(violations.Length == 0, $"{project} assembly references {string.Join(", ", violations)} (ADR-0001 §4).");
    }

    [Theory]
    [MemberData(nameof(RuleProjects))]
    public void Leak_guards_hold_over_transitive_references(string project)
    {
        RequireProject(project);
        IReadOnlySet<string> forbidden = DependencyRules.All[project].ForbiddenTransitive;

        string[] viaProjects = RepoLayout.TransitiveProjectReferences(project).Where(forbidden.Contains).Order(StringComparer.Ordinal).ToArray();
        string[] viaAssemblies = LoadedAssemblies.TransitiveSolutionReferences(project).Where(forbidden.Contains).Order(StringComparer.Ordinal).ToArray();

        Assert.True(viaProjects.Length == 0, $"{project} reaches {string.Join(", ", viaProjects)} through project references (ADR-0001 §4 leak guard).");
        Assert.True(viaAssemblies.Length == 0, $"{project} reaches {string.Join(", ", viaAssemblies)} through assembly references (ADR-0001 §4 leak guard).");
    }

    [Fact]
    public void Cli_only_projects_are_referenced_only_by_the_cli()
    {
        var violations = new List<string>();
        foreach ((string project, string path) in RepoLayout.SrcProjects)
        {
            if (project == DependencyRules.Cli)
            {
                continue;
            }

            violations.AddRange(RepoLayout.ProjectReferences(path)
                .Where(DependencyRules.CliOnly.Contains)
                .Select(r => $"{project} -> {r}"));
        }

        Assert.True(violations.Count == 0, $"Only PrTooling.Cli may reference Scoring.Judge (ADR-0001 §4): {string.Join("; ", violations)}");
    }

    [Fact]
    public void Leak_guard_check_detects_a_transitive_path()
    {
        // Self-test of the closure walk on the real graph: Store.Evaluation reaches Core through Store.
        Assert.Contains(DependencyRules.Core, RepoLayout.TransitiveProjectReferences(DependencyRules.StoreEvaluation));
        Assert.Contains(DependencyRules.Redaction, RepoLayout.TransitiveProjectReferences(DependencyRules.StoreEvaluation));
    }

    internal static string RequireProject(string project)
    {
        if (!RepoLayout.SrcProjects.TryGetValue(project, out string? path))
        {
            Assert.Skip($"{project} does not exist yet; its ADR-0001 §4 rule applies once it is created.");
        }

        return path;
    }
}
