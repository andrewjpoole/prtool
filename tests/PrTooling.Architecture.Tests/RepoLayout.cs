using System.Xml.Linq;

namespace PrTooling.Architecture.Tests;

/// <summary>Locates the repository and reads the project graph from the project files.</summary>
internal static class RepoLayout
{
    public const string SolutionFileName = "PrTooling.slnx";

    public static string Root { get; } = FindRoot();

    public static string SrcDirectory => Path.Combine(Root, "src");

    public static string TestsDirectory => Path.Combine(Root, "tests");

    /// <summary>Project name (file name without extension) to project file path, for every project under src/.</summary>
    public static IReadOnlyDictionary<string, string> SrcProjects { get; } = FindProjects(SrcDirectory);

    public static IReadOnlyDictionary<string, string> TestProjects { get; } = FindProjects(TestsDirectory);

    /// <summary>
    /// Assembly name a src/ project builds, read from its project file's &lt;AssemblyName&gt;
    /// (default: the project name). Projects that do not exist yet map to their own name.
    /// The built output is checked against this mapping, so a rename made anywhere else
    /// (for example a props file) fails a test instead of hiding a reference.
    /// </summary>
    public static string AssemblyName(string projectName)
    {
        if (!SrcProjects.TryGetValue(projectName, out string? path))
        {
            return projectName;
        }

        string[] names = Elements(path, "AssemblyName").Select(e => e.Value.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        return names.Length switch
        {
            0 => projectName,
            1 => names[0],
            _ => throw new InvalidOperationException($"{projectName} sets more than one AssemblyName: {string.Join(", ", names)}"),
        };
    }

    /// <summary>Assembly name to src/ project name, for every project under src/.</summary>
    public static IReadOnlyDictionary<string, string> ProjectsByAssemblyName { get; } =
        SrcProjects.Keys.ToDictionary(AssemblyName, p => p, StringComparer.Ordinal);

    /// <summary>The src/ project that builds the named assembly, or the name itself if none does.</summary>
    public static string ProjectForAssembly(string assemblyName) =>
        ProjectsByAssemblyName.TryGetValue(assemblyName, out string? project) ? project : assemblyName;

    /// <summary>Direct ProjectReference names of a project, read from its project file.</summary>
    public static IReadOnlySet<string> ProjectReferences(string projectPath)
    {
        XDocument document = XDocument.Load(projectPath);
        return document.Descendants()
            .Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => (string?)e.Attribute("Include"))
            .OfType<string>()
            .Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>All elements with the given local name in a project file.</summary>
    public static IReadOnlyList<XElement> Elements(string projectPath, string localName) =>
        XDocument.Load(projectPath).Descendants().Where(e => e.Name.LocalName == localName).ToList();

    /// <summary>Transitive closure of src/ project references, read from project files.</summary>
    public static IReadOnlySet<string> TransitiveProjectReferences(string projectName)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(projectName);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            if (!SrcProjects.TryGetValue(current, out string? path))
            {
                continue;
            }

            foreach (string reference in ProjectReferences(path))
            {
                if (seen.Add(reference))
                {
                    pending.Push(reference);
                }
            }
        }

        return seen;
    }

    private static Dictionary<string, string> FindProjects(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories)
                .Where(p => !IsBuildOutput(p))
                .ToDictionary(p => Path.GetFileNameWithoutExtension(p), p => p, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

    internal static bool IsBuildOutput(string path)
    {
        string[] parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains("bin") || parts.Contains("obj");
    }

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFileName)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"Could not find {SolutionFileName} above the test output directory.");
    }
}
