using System.Runtime.CompilerServices;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// M0-plan WI-06 acceptance (a): Store does not reference Store.Evaluation, and Authoring (once it
/// exists) does not either. The generic leak-guard test runs whatever the rule table says, so these
/// tests pin the two table entries themselves (removing either fails here) and re-check Store's
/// real references. No rule is edited (design review c31282c6).
/// </summary>
public sealed class StoreSplitTests
{
    [Fact]
    public void The_rule_table_forbids_Store_reaching_Store_Evaluation()
    {
        Assert.Contains(DependencyRules.StoreEvaluation, DependencyRules.All[DependencyRules.Store].ForbiddenTransitive);
    }

    [Fact]
    public void The_rule_table_forbids_Authoring_reaching_Store_Evaluation()
    {
        Assert.Contains(DependencyRules.StoreEvaluation, DependencyRules.All[DependencyRules.Authoring].ForbiddenTransitive);
    }

    [Fact]
    public void Store_does_not_reach_Store_Evaluation_through_projects_or_assemblies()
    {
        Assert.DoesNotContain(DependencyRules.StoreEvaluation, RepoLayout.TransitiveProjectReferences(DependencyRules.Store));
        Assert.DoesNotContain(DependencyRules.StoreEvaluation, LoadedAssemblies.TransitiveSolutionReferences(DependencyRules.Store));
    }

    [Fact]
    public void Store_internals_are_visible_only_to_Store_Evaluation_and_its_tests()
    {
        // Store's internals include the safe directory and the manifest reader, which reach eval-only
        // files. Granting them to an author-facing assembly would bypass the compile-time split.
        string[] granted = typeof(PrTooling.Store.SnapshotLayout).Assembly
            .GetCustomAttributes(typeof(InternalsVisibleToAttribute), inherit: false)
            .Cast<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["PrTooling.Store.Evaluation", "PrTooling.Store.Tests"], granted);
    }
}
