using System.Security.Cryptography;
using System.Text;
using PrTooling.Core.Model;

namespace PrTooling.Store.Tests;

/// <summary>The context partition: round trip, tamper detection, links, caps, text rule, separation from the other partitions.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class ContextFilesTests : IDisposable
{
    private const string Sha = "3333333333333333333333333333333333333333";
    private static readonly byte[] Text = Encoding.UTF8.GetBytes("line one\nline two\n");

    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Snapshot() => SnapshotWriter.Write(_temp.Raw, Synthetic.Input()).SnapshotDirectory;

    private static string Index(string snapshot) => Path.Combine(snapshot, "context", "index.json");

    private static ContextAddResult Add(ContextFiles files, string path = "src/b.cs", byte[]? content = null, string owner = "other-org", string repo = "other-repo") =>
        files.Add(owner, repo, Sha, path, content ?? Text, Synthetic.FetchedAt);

    [Fact]
    public void A_file_round_trips_with_exact_bytes_and_a_listed_entry()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);

        Assert.Equal(ContextAddOutcome.Added, Add(files).Outcome);

        Assert.Equal(Text, ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
        ContextFileEntry entry = Assert.Single(ContextFiles.Open(snapshot).List());
        Assert.Equal(new ContextFileEntry("other-org", "other-repo", Sha, "src/b.cs", Text.Length, Convert.ToHexStringLower(SHA256.HashData(Text)), Synthetic.FetchedAt), entry);
        Assert.Equal(Text, File.ReadAllBytes(Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "src", "b.cs")));
    }

    [Fact]
    public void Bytes_are_stored_exactly_with_no_normalisation()
    {
        byte[] odd = [.. "\ufeffa\r\nb\r\n\tc  \n"u8.ToArray()];
        string snapshot = Snapshot();

        Add(ContextFiles.Open(snapshot), "odd.txt", odd);

        Assert.Equal(odd, ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "odd.txt"));
    }

    [Fact]
    public void Owner_and_repository_match_case_insensitively_and_are_stored_lower_case_but_the_path_is_exact()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files, "Src/B.cs", owner: "Other-Org", repo: "Other-Repo");

        Assert.NotNull(files.TryRead("OTHER-ORG", "other-repo", Sha, "Src/B.cs"));
        Assert.Null(files.TryRead("other-org", "other-repo", Sha, "src/b.cs"));
        Assert.True(Directory.Exists(Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "Src")));
        Assert.Equal("other-org", files.List()[0].Owner);
    }

    [Fact]
    public void Re_adding_is_idempotent_and_writes_nothing()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        byte[] before = File.ReadAllBytes(Index(snapshot));

        Assert.Equal(ContextAddOutcome.AlreadyCached, Add(files).Outcome);

        Assert.Equal(before, File.ReadAllBytes(Index(snapshot)));
    }

    [Fact]
    public void Absent_files_and_malformed_arguments_read_as_null()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);

        Assert.Null(files.TryRead("other-org", "other-repo", Sha, "src/b.cs"));
        Assert.False(Directory.Exists(Path.Combine(snapshot, "context")));
        Add(files);
        Assert.Null(files.TryRead("other-org", "other-repo", Sha, "src/c.cs"));
        Assert.Null(files.TryRead("other-org", "other-repo", "4444444444444444444444444444444444444444", "src/b.cs"));
        Assert.Null(files.TryRead("other-org", "other-repo", Sha, "../b.cs"));
        Assert.Null(files.TryRead("other-org", "other-repo", "main", "src/b.cs"));
        Assert.Null(files.TryRead("../x", "other-repo", Sha, "src/b.cs"));
        Assert.Null(files.TryRead("other-org", "..", Sha, "src/b.cs"));
    }

    [Fact]
    public void Files_are_0600_directories_0700_and_the_index_is_0600_with_no_temporary_left()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot), "a/b/c.cs");

        const UnixFileMode file = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        const UnixFileMode directory = file | UnixFileMode.UserExecute;
        Assert.Equal(file, File.GetUnixFileMode(Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "a", "b", "c.cs")));
        Assert.Equal(file, File.GetUnixFileMode(Index(snapshot)));
        foreach (string dir in new[] { "context", "context/other-org", "context/other-org/other-repo", $"context/other-org/other-repo/{Sha}", $"context/other-org/other-repo/{Sha}/a", $"context/other-org/other-repo/{Sha}/a/b" })
        {
            Assert.Equal(directory, File.GetUnixFileMode(Path.Combine(snapshot, dir)));
        }

        Assert.Equal(["index.json"], Directory.GetFiles(Path.Combine(snapshot, "context")).Select(Path.GetFileName).ToArray());
    }

    [Fact]
    public void The_index_has_the_documented_shape()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));

        string json = File.ReadAllText(Index(snapshot));
        Assert.StartsWith("{\n  \"version\": 1,\n  \"entries\": [\n    {\n      \"owner\": \"other-org\",", json, StringComparison.Ordinal);
        Assert.Contains("\"fetchedAt\": \"2026-12-09T12:00:00Z\"", json, StringComparison.Ordinal);
        Assert.Contains($"\"sha256\": \"{Convert.ToHexStringLower(SHA256.HashData(Text))}\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void The_manifest_does_not_list_context_files_and_is_not_changed()
    {
        string snapshot = Snapshot();
        byte[] manifest = File.ReadAllBytes(Path.Combine(snapshot, "manifest.json"));

        Add(ContextFiles.Open(snapshot));

        Assert.Equal(manifest, File.ReadAllBytes(Path.Combine(snapshot, "manifest.json")));
        Assert.DoesNotContain("context", Encoding.UTF8.GetString(manifest), StringComparison.Ordinal);
        _ = AuthorVisibleSnapshot.Open(snapshot).ReadDiff();
    }

    [Fact]
    public void The_author_visible_reader_cannot_reach_a_context_file()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot), "src/a.cs");
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(snapshot);

        // The touched file src/a.cs is the author-visible one; the context copy under another path is unreachable.
        Assert.NotNull(reader.TryReadFile(Side.Head, "src/a.cs"));
        Assert.Null(reader.TryReadFile(Side.Head, "context/index.json"));
        Assert.Null(reader.TryReadFile(Side.Head, $"context/other-org/other-repo/{Sha}/src/a.cs"));
        Assert.Throws<ArgumentException>(() => reader.TryReadFile(Side.Head, "../context/index.json"));
    }

    [Fact]
    public void A_directory_that_is_not_a_snapshot_gets_no_context_directory()
    {
        string notSnapshot = Path.Combine(_temp.Path, "plain");
        Directory.CreateDirectory(notSnapshot);

        Assert.Throws<SnapshotException>(() => Add(ContextFiles.Open(notSnapshot)));

        Assert.False(Directory.Exists(Path.Combine(notSnapshot, "context")));
    }

    // Tamper detection.

    [Fact]
    public void A_modified_file_is_refused_on_read()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string file = Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "src", "b.cs");
        File.WriteAllBytes(file, Encoding.UTF8.GetBytes("line one\nline 2wo\n"));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
    }

    [Fact]
    public void A_file_with_a_different_size_is_refused_on_read()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        File.AppendAllText(Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "src", "b.cs"), "x");

        SnapshotException ex = Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
        Assert.Contains("size", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_file_that_the_index_lists_is_refused_not_treated_as_absent()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        File.Delete(Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "src", "b.cs"));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
    }

    [Fact]
    public void A_modified_index_hash_or_size_is_refused_on_read()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string text = File.ReadAllText(Index(snapshot));

        File.WriteAllText(Index(snapshot), text.Replace(Convert.ToHexStringLower(SHA256.HashData(Text))[..8], "00000000", StringComparison.Ordinal));
        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));

        File.WriteAllText(Index(snapshot), text.Replace($"\"size\": {Text.Length}", $"\"size\": {Text.Length + 1}", StringComparison.Ordinal));
        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"owner\":\"o\"}]}")]
    [InlineData("{\"version\":1,\"version\":1,\"entries\":[]}")]
    public void A_malformed_index_is_refused(string index)
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        File.WriteAllText(Index(snapshot), index);

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
    }

    [Theory]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"../b.cs\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"/etc/passwd\"")]
    [InlineData("\"owner\": \"other-org\"", "\"owner\": \"Other-Org\"")]
    [InlineData("\"owner\": \"other-org\"", "\"owner\": \"../x\"")]
    [InlineData("\"repo\": \"other-repo\"", "\"repo\": \"..\"")]
    [InlineData("\"fetchedAt\": \"2026-12-09T12:00:00Z\"", "\"fetchedAt\": \"yesterday\"")]
    [InlineData("\"size\": 18", "\"size\": -1")]
    [InlineData("\"size\": 18", "\"size\": 99999999")]
    public void An_index_entry_that_breaks_a_rule_is_refused(string from, string to)
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string text = File.ReadAllText(Index(snapshot));
        Assert.Contains(from, text, StringComparison.Ordinal);
        File.WriteAllText(Index(snapshot), text.Replace(from, to, StringComparison.Ordinal));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
    }

    [Fact]
    public void A_duplicate_index_entry_is_refused()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string text = File.ReadAllText(Index(snapshot));
        int start = text.IndexOf("    {", StringComparison.Ordinal);
        int end = text.IndexOf("    }", StringComparison.Ordinal) + "    }".Length;
        string entry = text[start..end];
        File.WriteAllText(Index(snapshot), text.Replace(entry, entry + ",\n" + entry, StringComparison.Ordinal));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
    }

    // Links.

    [Fact]
    public void A_link_as_the_cached_file_is_refused()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string file = Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "src", "b.cs");
        string target = Path.Combine(_temp.Path, "elsewhere.cs");
        File.WriteAllBytes(target, Text);
        File.Delete(file);
        File.CreateSymbolicLink(file, target);

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
    }

    [Fact]
    public void A_link_as_a_directory_on_the_path_is_refused_for_reads_and_writes()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        string dir = Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "src");
        string moved = Path.Combine(_temp.Path, "moved-src");
        Directory.Move(dir, moved);
        Directory.CreateSymbolicLink(dir, moved);

        Assert.Throws<SnapshotException>(() => files.TryRead("other-org", "other-repo", Sha, "src/b.cs"));
        Assert.Throws<SnapshotException>(() => Add(files, "src/c.cs"));
        Assert.False(File.Exists(Path.Combine(moved, "c.cs")));
    }

    [Fact]
    public void A_linked_context_directory_is_refused()
    {
        string snapshot = Snapshot();
        string elsewhere = Path.Combine(_temp.Path, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(snapshot, "context"), elsewhere);

        Assert.Throws<SnapshotException>(() => Add(ContextFiles.Open(snapshot)));
        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, "src/b.cs"));
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
    }

    [Fact]
    public void A_link_as_the_index_is_refused_and_its_target_is_not_replaced()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        string target = Path.Combine(_temp.Path, "index-target.json");
        File.Move(Index(snapshot), target);
        File.CreateSymbolicLink(Index(snapshot), target);
        byte[] before = File.ReadAllBytes(target);

        Assert.Throws<SnapshotException>(() => files.List());
        Assert.Throws<SnapshotException>(() => Add(files, "src/c.cs"));

        Assert.Equal(before, File.ReadAllBytes(target));
    }

    // Caps and the text rule.

    [Fact]
    public void A_file_over_one_megabyte_is_refused_and_exactly_one_megabyte_is_allowed()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);

        ContextAddResult big = Add(files, "big.txt", new byte[ContextFiles.MaxFileBytes + 1].Select(_ => (byte)'a').ToArray());
        ContextAddResult exact = Add(files, "exact.txt", new byte[ContextFiles.MaxFileBytes].Select(_ => (byte)'a').ToArray());

        Assert.Equal(ContextAddOutcome.Refused, big.Outcome);
        Assert.Contains("larger", big.Reason, StringComparison.Ordinal);
        Assert.Equal(ContextAddOutcome.Added, exact.Outcome);
        Assert.False(File.Exists(Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "big.txt")));
    }

    [Fact]
    public void The_200_file_cap_refuses_the_201st_and_still_allows_a_re_read()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        for (int i = 0; i < ContextFiles.MaxFiles; i++)
        {
            Assert.Equal(ContextAddOutcome.Added, Add(files, $"f/{i}.txt", [(byte)'x']).Outcome);
        }

        ContextAddResult over = Add(files, "f/over.txt", [(byte)'x']);

        Assert.Equal(ContextAddOutcome.Refused, over.Outcome);
        Assert.Contains("200", over.Reason, StringComparison.Ordinal);
        Assert.Equal(ContextAddOutcome.AlreadyCached, Add(files, "f/0.txt", [(byte)'x']).Outcome);
        Assert.False(File.Exists(Path.Combine(snapshot, "context", "other-org", "other-repo", Sha, "f", "over.txt")));
        Assert.Equal(ContextFiles.MaxFiles, files.List().Count);
    }

    [Fact]
    public void The_20_megabyte_total_cap_refuses_the_file_that_would_cross_it()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        byte[] megabyte = new byte[ContextFiles.MaxFileBytes];
        Array.Fill(megabyte, (byte)'a');
        for (int i = 0; i < 19; i++)
        {
            Assert.Equal(ContextAddOutcome.Added, Add(files, $"m/{i}.txt", megabyte).Outcome);
        }

        // 19 MB cached: one more 1 MB file reaches exactly 20 MB and is allowed; the next is refused.
        Assert.Equal(ContextAddOutcome.Added, Add(files, "m/19.txt", megabyte).Outcome);
        ContextAddResult over = Add(files, "m/20.txt", [(byte)'a']);

        Assert.Equal(ContextAddOutcome.Refused, over.Outcome);
        Assert.Contains("exceed", over.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { 0x61, 0x00, 0x62 })]
    [InlineData(new byte[] { 0x4d, 0x5a, 0x90, 0x00 })]
    [InlineData(new byte[] { 0xff, 0xfe, 0xfd })]
    [InlineData(new byte[] { 0xc3, 0x28 })]
    [InlineData(new byte[] { 0xed, 0xa0, 0x80 })]
    public void Binary_or_invalid_text_is_refused(byte[] content)
    {
        string snapshot = Snapshot();

        ContextAddResult result = Add(ContextFiles.Open(snapshot), "bin.dat", content);

        Assert.Equal(ContextAddOutcome.Refused, result.Outcome);
        Assert.False(Directory.Exists(Path.Combine(snapshot, "context")));
    }

    [Fact]
    public void An_empty_file_and_multibyte_text_are_allowed()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);

        Assert.Equal(ContextAddOutcome.Added, Add(files, "empty.txt", []).Outcome);
        Assert.Equal(ContextAddOutcome.Added, Add(files, "utf8.txt", Encoding.UTF8.GetBytes("caf\u00e9 \u65e5\u672c \ud83d\ude00")).Outcome);
        Assert.Empty(files.TryRead("other-org", "other-repo", Sha, "empty.txt")!);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("/x")]
    [InlineData("a/../x")]
    [InlineData("a\\x")]
    [InlineData("a\nb")]
    [InlineData("")]
    public void A_hostile_path_is_refused_and_nothing_is_written(string path)
    {
        string snapshot = Snapshot();

        ContextAddResult result = Add(ContextFiles.Open(snapshot), path);

        Assert.Equal(ContextAddOutcome.Refused, result.Outcome);
        Assert.False(Directory.Exists(Path.Combine(snapshot, "context")));
    }

    [Theory]
    [InlineData("o", "r", "main")]
    [InlineData("../o", "r", Sha)]
    [InlineData("o", "..", Sha)]
    [InlineData("o", "r", "333")]
    public void A_malformed_owner_repository_or_commit_is_an_argument_error(string owner, string repo, string sha)
    {
        ContextFiles files = ContextFiles.Open(Snapshot());

        Assert.Throws<ArgumentException>(() => files.Add(owner, repo, sha, "a.txt", Text, Synthetic.FetchedAt));
    }

    [Fact]
    public void A_path_that_is_a_file_and_a_directory_is_refused()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files, "a");

        Assert.Throws<SnapshotException>(() => Add(files, "a/b"));
        Assert.Single(files.List());
    }

    [Fact]
    public void Two_commits_of_the_same_path_are_separate_entries()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);

        files.Add("o", "r", Sha, "a.txt", "one"u8, Synthetic.FetchedAt);
        files.Add("o", "r", "4444444444444444444444444444444444444444", "a.txt", "two"u8, Synthetic.FetchedAt);

        Assert.Equal("one"u8.ToArray(), files.TryRead("o", "r", Sha, "a.txt"));
        Assert.Equal("two"u8.ToArray(), files.TryRead("o", "r", "4444444444444444444444444444444444444444", "a.txt"));
    }

    [Fact]
    public void A_manifest_that_lists_a_context_file_is_refused()
    {
        string snapshot = Snapshot();
        string manifest = Path.Combine(snapshot, "manifest.json");
        string text = File.ReadAllText(manifest);
        File.WriteAllText(manifest, text.Replace("\"partition\": \"author-visible\"", "\"partition\": \"context\"", StringComparison.Ordinal));

        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open(snapshot));
    }
}
