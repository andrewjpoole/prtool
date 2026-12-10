using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// ADR-0001 §4: Core and Redaction are pure and reference only the BCL. Best effort, as the ADR
/// says: the type-reference scan catches direct use of file, network and process APIs.
/// </summary>
public sealed class PurityTests
{
    public static TheoryData<string> BclOnlyProjects { get; } = new(DependencyRules.BclOnly.Order(StringComparer.Ordinal));

    private static readonly string[] BclAssemblyPrefixes = ["System.", "Microsoft.Win32.Primitives"];
    private static readonly string[] BclAssemblyNames = ["System", "netstandard", "mscorlib"];

    private static readonly string[] ForbiddenNamespacePrefixes = ["System.Net", "System.IO.Pipes", "System.IO.MemoryMappedFiles", "Microsoft.Win32"];

    private static readonly HashSet<string> ForbiddenTypes = new(StringComparer.Ordinal)
    {
        "System.IO.File", "System.IO.FileInfo", "System.IO.Directory", "System.IO.DirectoryInfo",
        "System.IO.FileSystemInfo", "System.IO.FileStream", "System.IO.DriveInfo", "System.IO.FileSystemWatcher",
        "System.IO.StreamReader", "System.IO.StreamWriter", "System.IO.RandomAccess",
        "System.Diagnostics.Process", "System.Diagnostics.ProcessStartInfo",
        "System.Environment",
    };

    [Theory]
    [MemberData(nameof(BclOnlyProjects))]
    public void Project_file_has_no_package_or_assembly_references(string project)
    {
        string path = ReferenceRuleTests.RequireProject(project);

        Assert.Empty(RepoLayout.Elements(path, "PackageReference"));
        Assert.Empty(RepoLayout.Elements(path, "Reference"));
        Assert.Empty(RepoLayout.ProjectReferences(path));
    }

    [Theory]
    [MemberData(nameof(BclOnlyProjects))]
    public void Assembly_references_only_the_bcl(string project)
    {
        ReferenceRuleTests.RequireProject(project);

        IReadOnlyList<string> references = LoadedAssemblies.ReferencedAssemblyNames(project);
        string[] nonBcl = references
            .Where(n => !BclAssemblyNames.Contains(n) && !BclAssemblyPrefixes.Any(p => n.StartsWith(p, StringComparison.Ordinal)))
            .ToArray();
        string[] ioAssemblies = references
            .Where(n => n.StartsWith("System.Net", StringComparison.Ordinal) || n.StartsWith("System.IO.FileSystem", StringComparison.Ordinal) || n == "System.Diagnostics.Process")
            .ToArray();

        Assert.True(nonBcl.Length == 0, $"{project} references non-BCL assemblies: {string.Join(", ", nonBcl)}");
        Assert.True(ioAssemblies.Length == 0, $"{project} references I/O assemblies: {string.Join(", ", ioAssemblies)}");
    }

    [Theory]
    [MemberData(nameof(BclOnlyProjects))]
    public void Assembly_uses_no_file_network_or_process_types(string project)
    {
        ReferenceRuleTests.RequireProject(project);
        string location = LoadedAssemblies.BuildOutputPath(project);

        string[] used = ReferencedTypeNames(location)
            .Where(t => ForbiddenTypes.Contains(t) || ForbiddenNamespacePrefixes.Any(p => t.StartsWith(p + ".", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(used.Length == 0, $"{project} must do no I/O (ADR-0001 §4) but references: {string.Join(", ", used)}");
    }

    internal static IEnumerable<string> ReferencedTypeNames(string assemblyPath)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        var names = new List<string>();
        foreach (TypeReferenceHandle handle in reader.TypeReferences)
        {
            TypeReference type = reader.GetTypeReference(handle);
            string ns = reader.GetString(type.Namespace);
            string name = reader.GetString(type.Name);
            names.Add(string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}");
        }

        return names;
    }
}
