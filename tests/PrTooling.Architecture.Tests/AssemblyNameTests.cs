namespace PrTooling.Architecture.Tests;

/// <summary>
/// The rules are keyed by project name; metadata carries assembly names. Cli builds the assembly
/// <c>prtool</c> so that the command is <c>prtool</c> (ADR-0001 §2, Elrond W1-R1). These tests keep
/// the project-to-assembly mapping honest, so a rename cannot slip past a reference or purity rule.
/// </summary>
public sealed class AssemblyNameTests
{
    public const string CliAssemblyName = "prtool";

    public static TheoryData<string> SrcProjects { get; } = new(RepoLayout.SrcProjects.Keys.Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(SrcProjects))]
    public void Built_assembly_has_the_mapped_name(string project)
    {
        // Fails closed if AssemblyName is changed outside the project file (for example in a props file):
        // the output is then missing under the mapped name, or carries a different definition name.
        Assert.Equal(RepoLayout.AssemblyName(project), LoadedAssemblies.BuiltAssemblyName(project));
    }

    [Fact]
    public void Only_the_cli_renames_its_assembly()
    {
        string[] renamed = RepoLayout.SrcProjects.Keys
            .Where(p => p != DependencyRules.Cli && RepoLayout.AssemblyName(p) != p)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(renamed.Length == 0, $"Only PrTooling.Cli may set AssemblyName; also renamed: {string.Join(", ", renamed)}");
        Assert.Equal(CliAssemblyName, RepoLayout.AssemblyName(DependencyRules.Cli));
    }

    [Fact]
    public void Assembly_names_map_back_to_their_projects()
    {
        Assert.Equal(DependencyRules.Cli, RepoLayout.ProjectForAssembly(CliAssemblyName));
        Assert.Equal(DependencyRules.Core, RepoLayout.ProjectForAssembly(DependencyRules.Core));
        Assert.Equal(RepoLayout.SrcProjects.Count, RepoLayout.ProjectsByAssemblyName.Count);

        // Unknown and not-yet-created names pass through, so M1 rules still match by name.
        Assert.Equal(DependencyRules.ScoringJudge, RepoLayout.ProjectForAssembly(DependencyRules.ScoringJudge));
    }

    [Fact]
    public void A_reference_to_the_cli_assembly_is_seen_as_the_cli_project()
    {
        // Self-test of the metadata path: the Cli's own references are read from prtool.dll and the
        // mapping is applied, so a metadata reference to "prtool" would be reported as PrTooling.Cli.
        string path = LoadedAssemblies.BuildOutputPath(DependencyRules.Cli);
        Assert.Equal(CliAssemblyName + ".dll", Path.GetFileName(path));
        Assert.DoesNotContain(CliAssemblyName, LoadedAssemblies.SolutionReferences(DependencyRules.Cli));
    }
}
