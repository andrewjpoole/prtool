using System.Text.RegularExpressions;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// The context partition (files fetched on demand, <c>context/</c> in a snapshot) is separate from
/// <c>author-visible/</c> and <c>eval-only/</c>. Only <c>ContextFiles</c> touches it, and <c>ContextFiles</c>
/// reaches nothing of the other two. These are source-level rules, so a new use fails here instead of passing
/// silently (docs/design/rabbit-holes.md "Context files").
/// </summary>
public sealed partial class ContextPartitionTests
{
    private const string ContextFilesFile = "PrTooling.Store/ContextFiles.cs";
    private const string LayoutFile = "PrTooling.Store/SnapshotLayout.cs";

    private static IEnumerable<(string Relative, string Text)> SourceFiles() =>
        Directory.EnumerateFiles(RepoLayout.SrcDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (Path.GetRelativePath(RepoLayout.SrcDirectory, f).Replace('\\', '/'), File.ReadAllText(f)));

    [Fact]
    public void Only_ContextFiles_and_the_layout_constant_name_the_context_partition()
    {
        string[] offenders = [.. SourceFiles()
            .Where(f => f.Relative is not (ContextFilesFile or LayoutFile))
            .Where(f => ContextLayoutReference().IsMatch(f.Text) || ContextPathLiteral().IsMatch(f.Text))
            .Select(f => f.Relative)
            .Order(StringComparer.Ordinal)];

        Assert.True(offenders.Length == 0, $"Only PrTooling.Store/ContextFiles.cs may name the context partition: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void ContextFiles_reaches_nothing_of_the_author_visible_or_eval_only_partitions()
    {
        string text = SourceFiles().Single(f => f.Relative == ContextFilesFile).Text;
        string[] forbidden = ["EvalOnly", "eval-only", "AuthorVisible", "author-visible", "SnapshotManifest", "Evaluation", "SnapshotFieldAllowlist", "SnapshotLayout.Diff", "ReadVerified(_directory"];

        string[] found = [.. forbidden.Where(word => text.Contains(word, StringComparison.Ordinal))];

        Assert.True(found.Length == 0, $"ContextFiles must not mention: {string.Join(", ", found)}");
    }

    [Fact]
    public void The_manifest_and_the_two_snapshot_readers_do_not_know_the_context_partition()
    {
        string[] files =
        [
            "PrTooling.Store/AuthorVisibleSnapshot.cs",
            "PrTooling.Store/SnapshotManifest.cs",
            "PrTooling.Store/IAuthorVisibleSnapshotReader.cs",
            "PrTooling.Store.Evaluation/EvaluationSnapshot.cs",
        ];
        var sources = SourceFiles().ToDictionary(f => f.Relative, f => f.Text, StringComparer.Ordinal);

        foreach (string file in files)
        {
            Assert.True(sources.ContainsKey(file), $"{file} moved; update this rule.");
            Assert.DoesNotContain("context", sources[file], StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_manifest_reader_only_accepts_the_two_partitions()
    {
        string manifest = SourceFiles().Single(f => f.Relative == "PrTooling.Store/SnapshotManifest.cs").Text;
        Assert.Contains("partition is SnapshotLayout.AuthorVisible or SnapshotLayout.EvalOnly", manifest, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"SnapshotLayout\s*\.\s*Context\b")]
    private static partial Regex ContextLayoutReference();

    [GeneratedRegex(@"""context/")]
    private static partial Regex ContextPathLiteral();
}
