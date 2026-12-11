using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// WI-02 acceptance (d): Core does no I/O with the diff parser in it. <see cref="PurityTests"/>
/// scans Core's build output; this test pins that the scanned assembly really contains the diff
/// parser and model, so the purity scan is not vacuous for WI-02.
/// </summary>
public sealed class CoreDiffPurityTests
{
    private static readonly string[] DiffTypes =
    [
        "PrTooling.Core.Diff.DiffParser",
        "PrTooling.Core.Diff.DiffRefs",
        "PrTooling.Core.Diff.ParsedDiff",
    ];

    [Fact]
    public void Core_build_output_scanned_for_io_contains_the_diff_parser()
    {
        string location = LoadedAssemblies.BuildOutputPath(DependencyRules.Core);
        using FileStream stream = File.OpenRead(location);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        HashSet<string> defined = reader.TypeDefinitions
            .Select(reader.GetTypeDefinition)
            .Select(t => $"{reader.GetString(t.Namespace)}.{reader.GetString(t.Name)}")
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(DiffTypes, t => Assert.Contains(t, defined));
        Assert.Contains(DependencyRules.Core, DependencyRules.BclOnly);
    }
}
