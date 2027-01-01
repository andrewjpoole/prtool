using System.Text.Json;

namespace PrTooling.Architecture.Tests.RepositoryRules;

/// <summary>
/// Lock files must describe the project graph the project files declare (T-SC-1). Locked restore
/// does not catch a stale project-to-project entry, for example one left behind by a reverted
/// reference demonstration, so this compares them directly.
/// </summary>
public sealed class LockFileProjectGraphTests
{
    public static TheoryData<string> AllProjects { get; } =
        new(RepoLayout.SrcProjects.Values.Concat(RepoLayout.TestProjects.Values).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(AllProjects))]
    public void Lock_file_project_entries_match_declared_project_references(string projectPath)
    {
        string lockFile = Path.Combine(Path.GetDirectoryName(projectPath)!, "packages.lock.json");
        if (!File.Exists(lockFile))
        {
            return; // PackageManagementTests.Project_has_central_versions_only_and_a_lock_file reports this.
        }

        List<string> drift = Drift(projectPath, File.ReadAllText(lockFile));
        Assert.True(drift.Count == 0, $"{lockFile} does not match the project references; regenerate it with `dotnet restore --force-evaluate`: {string.Join("; ", drift)}");
    }

    [Fact]
    public void Drift_check_detects_an_undeclared_project_dependency()
    {
        // Self-test on the real graph: GitHub declares Core only.
        string cli = RepoLayout.SrcProjects[DependencyRules.Cli];
        string lockJson = File.ReadAllText(Path.Combine(Path.GetDirectoryName(cli)!, "packages.lock.json"));
        Assert.Empty(Drift(cli, lockJson));

        const string Clean = "\"prtooling.github\": {\n        \"type\": \"Project\",\n        \"dependencies\": {\n          \"PrTooling.Core\": \"[0.1.0, )\"";
        Assert.Contains(Clean, lockJson.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        string stale = lockJson.ReplaceLineEndings("\n").Replace(Clean, Clean + ",\n          \"PrTooling.Store\": \"[0.1.0, )\"", StringComparison.Ordinal);

        Assert.Contains(Drift(cli, stale), d => d.Contains("PrTooling.GitHub", StringComparison.Ordinal) && d.Contains("PrTooling.Store", StringComparison.Ordinal));
    }

    /// <summary>
    /// For each target framework: the set of Project entries must equal the transitive project
    /// references of the owning project, and each entry's project dependencies must equal that
    /// project's declared ProjectReferences. Lock-file keys are package ids (the assembly name,
    /// case-insensitive), mapped back to project names.
    /// </summary>
    internal static List<string> Drift(string projectPath, string lockJson)
    {
        var projectsByLockKey = RepoLayout.SrcProjects.Keys
            .ToDictionary(RepoLayout.AssemblyName, p => p, StringComparer.OrdinalIgnoreCase);
        IReadOnlySet<string> expectedEntries = TransitiveReferences(projectPath);
        var drift = new List<string>();

        using JsonDocument document = JsonDocument.Parse(lockJson);
        foreach (JsonProperty framework in document.RootElement.GetProperty("dependencies").EnumerateObject())
        {
            var entries = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty entry in framework.Value.EnumerateObject())
            {
                if (entry.Value.GetProperty("type").GetString() != "Project")
                {
                    continue;
                }

                if (!projectsByLockKey.TryGetValue(entry.Name, out string? project))
                {
                    drift.Add($"{framework.Name}: unknown project entry '{entry.Name}'");
                    continue;
                }

                entries.Add(project);
                var lockDeps = new SortedSet<string>(StringComparer.Ordinal);
                if (entry.Value.TryGetProperty("dependencies", out JsonElement dependencies))
                {
                    foreach (JsonProperty dependency in dependencies.EnumerateObject())
                    {
                        if (projectsByLockKey.TryGetValue(dependency.Name, out string? dependencyProject))
                        {
                            lockDeps.Add(dependencyProject);
                        }
                    }
                }

                var declared = new SortedSet<string>(RepoLayout.ProjectReferences(RepoLayout.SrcProjects[project]), StringComparer.Ordinal);
                if (!lockDeps.SetEquals(declared))
                {
                    drift.Add($"{framework.Name}: {project} lock dependencies [{string.Join(", ", lockDeps)}] != csproj [{string.Join(", ", declared)}]");
                }
            }

            if (!entries.SetEquals(expectedEntries))
            {
                drift.Add($"{framework.Name}: project entries [{string.Join(", ", entries.Order(StringComparer.Ordinal))}] != transitive references [{string.Join(", ", expectedEntries.Order(StringComparer.Ordinal))}]");
            }
        }

        return drift;
    }

    private static HashSet<string> TransitiveReferences(string projectPath)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (string direct in RepoLayout.ProjectReferences(projectPath))
        {
            all.Add(direct);
            all.UnionWith(RepoLayout.TransitiveProjectReferences(direct));
        }

        return all;
    }
}
