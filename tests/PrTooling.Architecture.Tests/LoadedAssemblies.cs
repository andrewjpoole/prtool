using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace PrTooling.Architecture.Tests;

/// <summary>Reflection view of the solution's built assemblies (ADR-0001 §4: GetReferencedAssemblies).</summary>
internal static class LoadedAssemblies
{
    /// <summary>Loads the assembly built by the named src/ project (project name, not assembly name).</summary>
    public static Assembly Load(string project) => Assembly.Load(new AssemblyName(RepoLayout.AssemblyName(project)));

    /// <summary>
    /// Path of the assembly as its own project built it (src/&lt;project&gt;/bin/&lt;config&gt;/&lt;tfm&gt;/&lt;assembly&gt;.dll).
    /// Takes a project name; the file name comes from <see cref="RepoLayout.AssemblyName"/>.
    /// The copy next to the tests may be rewritten by code-coverage instrumentation, which injects
    /// file I/O types, so metadata scans read the project's own output instead.
    /// </summary>
    public static string BuildOutputPath(string project)
    {
        string testProjectDirectory = Path.Combine(RepoLayout.TestsDirectory, "PrTooling.Architecture.Tests");
        string outputRelative = Path.GetRelativePath(testProjectDirectory, AppContext.BaseDirectory);
        string path = Path.GetFullPath(Path.Combine(RepoLayout.SrcDirectory, project, outputRelative, RepoLayout.AssemblyName(project) + ".dll"));
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Build output for {project} not found; build the solution first.", path);
        }

        return path;
    }

    /// <summary>
    /// Direct references to other solution projects, as recorded in metadata. Assembly names are
    /// mapped back to project names, so a project whose assembly is renamed (Cli builds prtool)
    /// is still matched by the project-named rules.
    /// </summary>
    public static IReadOnlySet<string> SolutionReferences(string project) =>
        ReferencedAssemblyNames(project)
            .Select(RepoLayout.ProjectForAssembly)
            .Where(n => DependencyRules.All.ContainsKey(n) || RepoLayout.SrcProjects.ContainsKey(n))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Assembly references recorded in the metadata of the project's own build output.</summary>
    public static IReadOnlyList<string> ReferencedAssemblyNames(string project)
    {
        using FileStream stream = File.OpenRead(BuildOutputPath(project));
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        return reader.AssemblyReferences
            .Select(h => reader.GetString(reader.GetAssemblyReference(h).Name))
            .ToList();
    }

    /// <summary>Name in the assembly definition of the project's own build output.</summary>
    public static string BuiltAssemblyName(string project)
    {
        using FileStream stream = File.OpenRead(BuildOutputPath(project));
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        return reader.GetString(reader.GetAssemblyDefinition().Name);
    }

    public static IReadOnlySet<string> TransitiveSolutionReferences(string project)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(project);
        while (pending.Count > 0)
        {
            foreach (string reference in SolutionReferences(pending.Pop()))
            {
                if (seen.Add(reference))
                {
                    pending.Push(reference);
                }
            }
        }

        return seen;
    }
}
