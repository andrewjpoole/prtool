using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Store.Projection;
using PrTooling.Tests.Shared;

namespace PrTooling.Store.Tests;

/// <summary>
/// WI-06 acceptance (h): every written snapshot JSON file contains only fields on the WI-14 (a)
/// allowlist. The code table equals the document (parsed with the shared hardened parser), and the
/// written output has exactly the document's leaf paths, file by file.
/// </summary>
public sealed class AllowlistProjectionTests
{
    private static readonly List<SnapshotFieldAllowlistDoc.FileEntry> Doc = SnapshotFieldAllowlistDoc.Parse(RepoRoot.Path);

    public static TheoryData<string> AllowlistFiles() => new(SnapshotFieldAllowlist.Files.Keys.Order(StringComparer.Ordinal));

    [Fact]
    public void The_document_parses_with_no_unrecognised_rows_and_the_same_files_as_the_code()
    {
        Assert.All(Doc, e => Assert.Empty(e.UnrecognisedRows));
        Assert.Equal(
            Doc.Select(e => e.File).Order(StringComparer.Ordinal),
            SnapshotFieldAllowlist.Files.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(AllowlistFiles))]
    public void Code_table_equals_the_document(string file)
    {
        SnapshotFieldAllowlistDoc.FileEntry entry = Assert.Single(Doc, e => e.File == file);
        Assert.True(
            entry.Paths.ToHashSet(StringComparer.Ordinal).SetEquals(SnapshotFieldAllowlist.Files[file].Paths),
            $"{file}: code and document differ");
    }

    [Theory]
    [MemberData(nameof(AllowlistFiles))]
    public void Written_leaf_paths_equal_the_document(string file)
    {
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(temp.Raw, MaximalInput());
        JsonElement written = Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, file));
        SnapshotFieldAllowlistDoc.FileEntry entry = Assert.Single(Doc, e => e.File == file);

        SortedSet<string> leaves = Synthetic.LeafPaths(written, SnapshotFieldAllowlist.Files[file].RootIsArray);
        Assert.True(leaves.SetEquals(entry.Paths), $"{file}: written {string.Join(", ", leaves)}");
    }

    [Fact]
    public void A_listed_path_that_is_missing_or_null_is_written_as_null()
    {
        // Rule 3. title missing, body null.
        var pr = new JsonObject { ["number"] = 42, ["body"] = null, ["commits"] = 2 };
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr));

        JsonElement written = Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, SnapshotFieldAllowlist.PrJson));
        Assert.Equal(JsonValueKind.Null, written.GetProperty("title").ValueKind);
        Assert.Equal(JsonValueKind.Null, written.GetProperty("body").ValueKind);
        JsonElement raw = Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, SnapshotFieldAllowlist.PrRawJson));
        Assert.Equal(JsonValueKind.Null, raw.GetProperty("user").ValueKind);
        Assert.Equal(JsonValueKind.Null, raw.GetProperty("labels").ValueKind);
    }

    [Fact]
    public void An_object_where_a_leaf_is_listed_is_refused()
    {
        // Copying it would keep every field inside it (rule 2).
        JsonObject pr = Synthetic.PullRequest();
        pr["title"] = new JsonObject { ["text"] = "x", ["email"] = Synthetic.Email("x") };
        using var temp = new TempDir();
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr)));
        Assert.Contains("$.title", ex.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Raw), "nothing is written for refused input");
    }

    [Fact]
    public void An_array_where_a_leaf_is_listed_is_refused()
    {
        JsonObject pr = Synthetic.PullRequest();
        pr["number"] = new JsonArray(1, 2);
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr)));
    }

    [Fact]
    public void A_scalar_where_an_object_step_is_listed_is_refused()
    {
        JsonObject pr = Synthetic.PullRequest();
        pr["user"] = "author-login";
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr)));
    }

    [Fact]
    public void A_scalar_where_an_array_step_is_listed_is_refused()
    {
        JsonObject pr = Synthetic.PullRequest();
        pr["labels"] = "feature";
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr)));
    }

    [Fact]
    public void A_non_object_element_under_an_array_step_with_sub_paths_is_refused()
    {
        JsonObject pr = Synthetic.PullRequest();
        pr["labels"] = new JsonArray("feature");
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr)));
    }

    [Fact]
    public void A_non_object_root_element_is_refused()
    {
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(issueComments: new JsonArray("x"))));
    }

    [Fact]
    public void A_duplicate_member_in_a_response_is_refused()
    {
        SnapshotInput input = Synthetic.Input() with
        {
            PullRequestJson = System.Text.Encoding.UTF8.GetBytes("{\"title\":\"a\",\"title\":\"b\",\"body\":null}"),
        };
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
    }

    [Theory]
    [InlineData("a.*")]
    [InlineData("a..b")]
    [InlineData("A")]
    [InlineData("a[0]")]
    public void Projection_refuses_paths_outside_the_allowlist_grammar(string path) =>
        Assert.Throws<ArgumentException>(() => FieldProjection.Object([path]));

    [Fact]
    public void Projection_refuses_a_leaf_that_is_also_a_parent() =>
        Assert.Throws<ArgumentException>(() => FieldProjection.Object(["user", "user.login"]));

    /// <summary>Every allowlisted path present with a scalar, plus forbidden extras everywhere.</summary>
    internal static SnapshotInput MaximalInput()
    {
        JsonObject pr = Synthetic.PullRequest();
        JsonObject comment = Synthetic.ReviewComment("2026-12-01T12:00:00Z");
        comment["start_line"] = 1;
        comment["original_start_line"] = 1;
        comment["start_side"] = "RIGHT";
        comment["in_reply_to_id"] = 900;
        return Synthetic.Input(pullRequest: pr, reviewComments: new JsonArray(comment));
    }
}
