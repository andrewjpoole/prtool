using System.Reflection;
using System.Runtime.CompilerServices;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// ADR-0001 §4 and redaction-spec test 40 (reference clause): PrTooling.Redaction grants
/// InternalsVisibleTo only to PrTooling.Redaction.Tests. The RedactedText construction clauses
/// of test 40 are accepted under WI-R1, not here.
/// </summary>
public sealed class RedactionBoundaryTests
{
    private const string AllowedFriend = "PrTooling.Redaction.Tests";

    [Fact]
    public void Redaction_assembly_grants_internals_only_to_its_test_project()
    {
        ReferenceRuleTests.RequireProject(DependencyRules.Redaction);

        string[] friends = LoadedAssemblies.Load(DependencyRules.Redaction)
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName.Split(',')[0].Trim())
            .Where(n => n != AllowedFriend)
            .ToArray();

        Assert.True(friends.Length == 0, $"PrTooling.Redaction must not grant InternalsVisibleTo to: {string.Join(", ", friends)}");
    }

    [Fact]
    public void Redaction_project_file_grants_internals_only_to_its_test_project()
    {
        string path = ReferenceRuleTests.RequireProject(DependencyRules.Redaction);

        string[] friends = RepoLayout.Elements(path, "InternalsVisibleTo")
            .Select(e => (string?)e.Attribute("Include") ?? string.Empty)
            .Where(n => n != AllowedFriend)
            .ToArray();
        bool assemblyAttributeItems = RepoLayout.Elements(path, "AssemblyAttribute")
            .Any(e => ((string?)e.Attribute("Include") ?? string.Empty).Contains("InternalsVisibleTo", StringComparison.Ordinal));

        Assert.True(friends.Length == 0, $"PrTooling.Redaction.csproj must not grant InternalsVisibleTo to: {string.Join(", ", friends)}");
        Assert.False(assemblyAttributeItems, "Grant InternalsVisibleTo with an <InternalsVisibleTo> item so this test can see it.");
    }
}
