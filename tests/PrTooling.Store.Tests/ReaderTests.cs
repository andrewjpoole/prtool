using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Model;
using PrTooling.Store.Evaluation;

namespace PrTooling.Store.Tests;

/// <summary>The author-visible reader contract (design review c31282c6) and the eval-only reader.</summary>
public sealed class ReaderTests
{
    [Fact]
    public void PrRef_comes_from_the_manifest_with_the_merge_base()
    {
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.Equal(Synthetic.PrRef, reader.PrRef);
    }

    [Fact]
    public void ReadDiff_returns_the_stored_diff()
    {
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.Equal(Synthetic.DiffText, Encoding.UTF8.GetString(reader.ReadDiff().Span));
    }

    [Fact]
    public void TryReadFile_returns_each_side()
    {
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.Equal("line one\nline two\n", Encoding.UTF8.GetString(reader.TryReadFile(Side.Base, "src/a.cs")!));
        Assert.Equal("line one\nline 2\n", Encoding.UTF8.GetString(reader.TryReadFile(Side.Head, "src/a.cs")!));
    }

    [Fact]
    public void TryReadFile_returns_null_for_an_unknown_file()
    {
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.Null(reader.TryReadFile(Side.Head, "src/missing.cs"));
    }

    [Fact]
    public void TryReadFile_returns_null_for_an_excluded_file()
    {
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.Null(reader.TryReadFile(Side.Head, "certs/client.pfx"));
    }

    [Fact]
    public void TryReadFile_ignores_a_file_on_disk_that_the_manifest_does_not_list()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        File.WriteAllText(Path.Combine(snapshot, "author-visible", "files", "head", "planted.cs"), "x");
        Assert.Null(AuthorVisibleSnapshot.Open(snapshot).TryReadFile(Side.Head, "planted.cs"));
    }

    [Fact]
    public void A_tampered_touched_file_is_refused()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        File.WriteAllText(Path.Combine(snapshot, "author-visible", "files", "head", "src", "a.cs"), "changed\n");
        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open(snapshot).TryReadFile(Side.Head, "src/a.cs"));
    }

    [Fact]
    public void A_tampered_diff_is_refused()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        File.AppendAllText(Path.Combine(snapshot, "author-visible", "diff.patch"), "+extra\n");
        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open(snapshot).ReadDiff());
    }

    [Fact]
    public void A_diff_whose_files_entry_matches_but_diffSha256_does_not_is_refused()
    {
        // Isolates the diffSha256 check from the files[] check.
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        string manifestPath = Path.Combine(snapshot, "manifest.json");
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        manifest["diffSha256"] = new string('0', 64);
        File.WriteAllText(manifestPath, manifest.ToJsonString());
        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open(snapshot).ReadDiff());
    }

    [Theory]
    [InlineData("snapshotFormatVersion", "\"2\"")]
    [InlineData("snapshotFormatVersion", "1")]
    [InlineData("diffSha256", "\"ABC\"")]
    [InlineData("prRef", "null")]
    public void A_manifest_that_does_not_match_its_rules_is_refused(string member, string json)
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        string manifestPath = Path.Combine(snapshot, "manifest.json");
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        manifest[member] = JsonNode.Parse(json);
        File.WriteAllText(manifestPath, manifest.ToJsonString());
        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open(snapshot));
    }

    [Fact]
    public void A_manifest_with_a_duplicate_member_is_refused()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        string manifestPath = Path.Combine(snapshot, "manifest.json");
        string text = File.ReadAllText(manifestPath);
        File.WriteAllText(manifestPath, text.Replace("\"snapshotFormatVersion\": \"1\",", "\"snapshotFormatVersion\": \"1\",\n  \"snapshotFormatVersion\": \"1\",", StringComparison.Ordinal));
        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open(snapshot));
    }

    [Fact]
    public void A_manifest_entry_outside_its_partition_is_refused()
    {
        // eval-only data labelled author-visible must not become readable by relabelling.
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        string manifestPath = Path.Combine(snapshot, "manifest.json");
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        foreach (JsonNode? entry in manifest["files"]!.AsArray())
        {
            if (entry!["path"]!.GetValue<string>() == "eval-only/reviews.json")
            {
                entry["partition"] = "author-visible";
            }
        }

        File.WriteAllText(manifestPath, manifest.ToJsonString());
        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open(snapshot));
    }

    [Fact]
    public void The_author_reader_type_exposes_only_the_contract()
    {
        // No member returns eval-only data, a path or the snapshot root.
        string[] members = typeof(AuthorVisibleSnapshot).GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["Open", "PrRef", "ReadDiff", "TryReadFile", "get_PrRef"], members);
    }

    [Fact]
    public void The_evaluation_reader_reads_eval_only_files()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        IEvaluationSnapshotReader reader = EvaluationSnapshot.Open(snapshot);
        Assert.Equal(Synthetic.PrRef, reader.PrRef);
        Assert.Contains("Looks fine.", Encoding.UTF8.GetString(reader.ReadReviews().Span), StringComparison.Ordinal);
        Assert.Contains("Address review", Encoding.UTF8.GetString(reader.ReadPostReviewCommits().Span), StringComparison.Ordinal);
        Assert.Contains("Why?", Encoding.UTF8.GetString(reader.ReadReviewComments().Span), StringComparison.Ordinal);
        Assert.Contains("Thanks.", Encoding.UTF8.GetString(reader.ReadIssueComments().Span), StringComparison.Ordinal);
        Assert.Contains("\"merged\": true", Encoding.UTF8.GetString(reader.ReadPullRequestRaw().Span), StringComparison.Ordinal);
    }
}
