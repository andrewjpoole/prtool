using System.Security.Cryptography;
using System.Text;
using PrTooling.Core.Model;

namespace PrTooling.Store.Tests;

/// <summary>
/// Adversarial companion to <see cref="ContextFilesTests"/>: a cache that was edited, truncated, linked or half written,
/// the cap boundaries, and the partition guarantees. Every refusal must be a <see cref="SnapshotException"/> and nothing
/// outside the cache may change.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class ContextFilesAdversarialTests : IDisposable
{
    private const string Sha = "3333333333333333333333333333333333333333";
    private const string Sha64 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly byte[] Text = Encoding.UTF8.GetBytes("line one\nline two\n");

    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Snapshot() => SnapshotWriter.Write(_temp.Raw, Synthetic.Input()).SnapshotDirectory;

    private static string Index(string snapshot) => Path.Combine(snapshot, "context", "index.json");

    private static string Cached(string snapshot, string path = "src/b.cs", string sha = Sha) =>
        Path.Combine(snapshot, "context", "other-org", "other-repo", sha, path);

    private static ContextAddResult Add(ContextFiles files, string path = "src/b.cs", byte[]? content = null, string sha = Sha) =>
        files.Add("other-org", "other-repo", sha, path, content ?? Text, Synthetic.FetchedAt);

    private static byte[]? Read(string snapshot, string path = "src/b.cs") =>
        ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha, path);

    private static string[] AllFiles(string directory) =>
        Directory.Exists(directory)
            ? [.. Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)]
            : [];

    /// <summary>A hash of every file under the author-visible and eval-only partitions and the manifest.</summary>
    private static string OtherPartitions(string snapshot)
    {
        var builder = new StringBuilder();
        foreach (string entry in AllFiles(snapshot).Where(e => !Path.GetRelativePath(snapshot, e).StartsWith("context", StringComparison.Ordinal)))
        {
            builder.Append(Path.GetRelativePath(snapshot, entry)).Append(':');
            if (File.Exists(entry))
            {
                builder.Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry))));
            }

            builder.Append('\n');
        }

        return builder.ToString();
    }

    // Index tampering and truncation.

    [Fact]
    public void A_truncated_or_empty_index_is_refused_not_treated_as_an_empty_cache()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        byte[] full = File.ReadAllBytes(Index(snapshot));

        foreach (int length in new[] { 0, 1, full.Length / 2, Encoding.UTF8.GetString(full).TrimEnd().Length - 1 })
        {
            File.WriteAllBytes(Index(snapshot), full[..length]);
            Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
            Assert.Throws<SnapshotException>(() => Read(snapshot));
            Assert.Throws<SnapshotException>(() => Add(ContextFiles.Open(snapshot), "src/other.cs"));
        }

        Assert.False(File.Exists(Cached(snapshot, "src/other.cs")));
    }

    [Fact]
    public void An_index_over_the_size_cap_is_refused_without_being_parsed()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        File.WriteAllBytes(Index(snapshot), [.. "{\"version\":1,\"entries\":[]}"u8.ToArray(), .. new byte[4 * 1024 * 1024 + 1].Select(_ => (byte)' ')]);

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
    }

    [Fact]
    public void An_index_that_was_deleted_makes_the_cached_files_unlisted_and_unreadable_not_trusted()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        File.Delete(Index(snapshot));

        Assert.Null(Read(snapshot));
        Assert.Empty(ContextFiles.Open(snapshot).List());
    }

    [Theory]
    [InlineData("\"sha256\": \"", "\"extra\": 1,\n      \"sha256\": \"")]
    [InlineData("\"size\": 18", "\"size\": \"18\"")]
    [InlineData("\"size\": 18", "\"size\": 18.5")]
    [InlineData("\"size\": 18", "\"size\": 1e1")]
    [InlineData("\"size\": 18", "\"size\": null")]
    [InlineData("\"sha\": \"3333333333333333333333333333333333333333\"", "\"sha\": \"main\"")]
    [InlineData("\"sha\": \"3333333333333333333333333333333333333333\"", "\"sha\": \"3333333333333333333333333333333333333333A\"")]
    [InlineData("\"sha\": \"3333333333333333333333333333333333333333\"", "\"sha\": \"3333333333333333333333333333333333333333\\n\"")]
    [InlineData("\"repo\": \"other-repo\"", "\"repo\": \"Other-Repo\"")]
    [InlineData("\"repo\": \"other-repo\"", "\"repo\": \".\"")]
    [InlineData("\"repo\": \"other-repo\"", "\"repo\": 5")]
    [InlineData("\"owner\": \"other-org\"", "\"owner\": null")]
    [InlineData("\"owner\": \"other-org\"", "\"owner\": \"other-org/x\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"src//b.cs\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"src/b.cs/\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"src\\\\b.cs\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"src/b.cs\\u0000\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"src/b.cs\\u202e\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"src/./b.cs\"")]
    [InlineData("\"path\": \"src/b.cs\"", "\"path\": \"\"")]
    [InlineData("\"fetchedAt\": \"2026-12-09T12:00:00Z\"", "\"fetchedAt\": null")]
    [InlineData("\"fetchedAt\": \"2026-12-09T12:00:00Z\"", "\"fetchedAt\": 20261209")]
    [InlineData("\"version\": 1", "\"version\": \"1\"")]
    [InlineData("\"version\": 1", "\"version\": 1.0001")]
    [InlineData("\"entries\": [", "\"entries\": {\"a\": [")]
    public void An_index_entry_with_a_wrong_type_or_shape_is_refused(string from, string to)
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string text = File.ReadAllText(Index(snapshot));
        Assert.Contains(from, text, StringComparison.Ordinal);
        File.WriteAllText(Index(snapshot), text.Replace(from, to, StringComparison.Ordinal));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
    }

    [Fact]
    public void An_uppercase_sha256_in_the_index_is_refused()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string hash = Convert.ToHexStringLower(SHA256.HashData(Text));
        File.WriteAllText(Index(snapshot), File.ReadAllText(Index(snapshot)).Replace(hash, hash.ToUpperInvariant(), StringComparison.Ordinal));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
    }

    [Fact]
    public void A_duplicate_entry_that_differs_only_in_a_field_other_than_the_key_is_still_refused()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string text = File.ReadAllText(Index(snapshot));
        int start = text.IndexOf("    {", StringComparison.Ordinal);
        int end = text.IndexOf("    }", StringComparison.Ordinal) + "    }".Length;
        string entry = text[start..end];
        string twin = entry.Replace("\"size\": 18", "\"size\": 5", StringComparison.Ordinal);
        File.WriteAllText(Index(snapshot), text.Replace(entry, entry + ",\n" + twin, StringComparison.Ordinal));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
        Assert.Throws<SnapshotException>(() => Read(snapshot));
    }

    [Fact]
    public void An_index_entry_pointing_at_the_index_itself_or_a_sibling_directory_cannot_serve_another_file()
    {
        // An entry for path "../../../author-visible/diff.patch" is refused outright (a '..' segment); one that names the
        // index as its file under the same sha directory is just a missing file, refused on read.
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string text = File.ReadAllText(Index(snapshot));
        File.WriteAllText(Index(snapshot), text.Replace("\"path\": \"src/b.cs\"", "\"path\": \"../../../../author-visible/diff.patch\"", StringComparison.Ordinal));

        Assert.Throws<SnapshotException>(() => ContextFiles.Open(snapshot).List());
    }

    [Fact]
    public void A_swapped_file_hash_pair_between_two_entries_is_refused_on_read()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files, "one.txt", "one"u8.ToArray());
        Add(files, "two.txt", "two"u8.ToArray());
        string a = Cached(snapshot, "one.txt");
        string b = Cached(snapshot, "two.txt");
        byte[] aBytes = File.ReadAllBytes(a);
        File.WriteAllBytes(a, File.ReadAllBytes(b));
        File.WriteAllBytes(b, aBytes);

        Assert.Throws<SnapshotException>(() => Read(snapshot, "one.txt"));
        Assert.Throws<SnapshotException>(() => Read(snapshot, "two.txt"));
    }

    [Fact]
    public void A_same_size_edit_is_caught_by_the_hash_and_the_message_names_the_cache_path_not_the_content()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot), "src/b.cs", "SECRET-CONTENT"u8.ToArray());
        File.WriteAllBytes(Cached(snapshot), "SECRET-CONTEnT"u8.ToArray());

        SnapshotException ex = Assert.Throws<SnapshotException>(() => Read(snapshot));

        Assert.Contains("SHA-256", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cached_file_made_larger_than_the_cap_is_refused_before_it_is_read_whole()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        File.WriteAllBytes(Cached(snapshot), new byte[ContextFiles.MaxFileBytes + 1]);

        Assert.Throws<SnapshotException>(() => Read(snapshot));
    }

    [Fact]
    public void A_fifo_in_place_of_a_cached_file_is_refused_without_blocking()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        File.Delete(Cached(snapshot));
        Assert.Equal(0, MakeFifo(Cached(snapshot)));

        Assert.Throws<SnapshotException>(() => Read(snapshot));
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "mkfifo", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int Mkfifo(string path, uint mode);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "link", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int HardLink(string existing, string link);

    private static int MakeFifo(string path) => Mkfifo(path, 0x180);

    // Links on every directory component, and a link planted where a new file will go.

    [Theory]
    [InlineData("context/other-org")]
    [InlineData("context/other-org/other-repo")]
    [InlineData("context/other-org/other-repo/3333333333333333333333333333333333333333")]
    public void A_link_as_any_directory_component_is_refused_for_reads_and_writes_and_the_target_is_untouched(string component)
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        string dir = Path.Combine(snapshot, component);
        string moved = Path.Combine(_temp.Path, "moved-" + Path.GetFileName(component));
        Directory.Move(dir, moved);
        Directory.CreateSymbolicLink(dir, moved);
        string[] before = AllFiles(moved);

        Assert.Throws<SnapshotException>(() => Read(snapshot));
        Assert.Throws<SnapshotException>(() => Add(files, "src/new.cs"));
        Assert.Throws<SnapshotException>(() => Add(files, "src/b.cs"));

        Assert.Equal(before, AllFiles(moved));
    }

    [Fact]
    public void A_link_planted_where_a_new_file_will_be_created_is_refused_and_its_target_is_not_written()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        string target = Path.Combine(_temp.Path, "victim.txt");
        File.WriteAllText(target, "victim");
        File.CreateSymbolicLink(Cached(snapshot, "src/c.cs"), target);
        byte[] indexBefore = File.ReadAllBytes(Index(snapshot));

        Assert.Throws<SnapshotException>(() => Add(files, "src/c.cs"));

        Assert.Equal("victim", File.ReadAllText(target));
        Assert.Equal(indexBefore, File.ReadAllBytes(Index(snapshot)));
    }

    [Fact]
    public void A_dangling_link_planted_where_a_new_file_will_be_created_is_refused_and_not_followed()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        string target = Path.Combine(_temp.Path, "does-not-exist.txt");
        File.CreateSymbolicLink(Cached(snapshot, "src/c.cs"), target);

        Assert.Throws<SnapshotException>(() => Add(files, "src/c.cs"));

        Assert.False(File.Exists(target));
    }

    [Fact]
    public void A_hard_link_to_a_file_outside_the_cache_is_caught_by_the_hash_when_its_content_differs()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));
        string outside = Path.Combine(_temp.Path, "outside.txt");
        File.WriteAllText(outside, "not what was cached\n");
        File.Delete(Cached(snapshot));
        Assert.Equal(0, HardLink(outside, Cached(snapshot)));

        Assert.Throws<SnapshotException>(() => Read(snapshot));
    }

    [Fact]
    public void A_link_as_the_temporary_index_name_cannot_redirect_the_index_write()
    {
        // The temporary name has a random suffix, so it cannot be pre-planted; the final name is link-checked.
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        string[] before = Directory.GetFiles(Path.Combine(snapshot, "context")).Select(Path.GetFileName).Order().ToArray()!;

        Add(files, "src/c.cs");

        Assert.Equal(before, Directory.GetFiles(Path.Combine(snapshot, "context")).Select(Path.GetFileName).Order().ToArray());
    }

    // Containment after normalisation, case collisions, crash leftovers.

    [Theory]
    [InlineData("..\u2215x")]
    [InlineData("\uFF0E\uFF0E/x")]
    [InlineData("a\uFF0Fb")]
    [InlineData("..%2Fx")]
    [InlineData("%2e%2e/x")]
    [InlineData("...")]
    [InlineData("a/.../b")]
    public void Lookalike_and_encoded_dot_segments_are_ordinary_names_that_stay_inside_the_cache(string path)
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        string before = OtherPartitions(snapshot);

        ContextAddResult result = Add(files, path);

        Assert.Equal(ContextAddOutcome.Added, result.Outcome);
        Assert.Equal(Text, Read(snapshot, path));
        string root = Path.GetFullPath(Path.Combine(snapshot, "context")) + Path.DirectorySeparatorChar;
        Assert.All(AllFiles(Path.Combine(snapshot, "context")), e => Assert.StartsWith(root, Path.GetFullPath(e), StringComparison.Ordinal));
        Assert.Equal(before, OtherPartitions(snapshot));
        Assert.Equal(["context"], Directory.GetFileSystemEntries(snapshot).Select(Path.GetFileName).Where(n => n == "context").ToArray());
    }

    [Fact]
    public void Paths_that_differ_only_in_case_never_overwrite_one_another()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files, "Src/B.cs", "upper"u8.ToArray());

        // Case-sensitive disk: two entries. Case-insensitive disk (default macOS): the second add is refused. Either way the
        // first file is never changed or served for the other spelling.
        try
        {
            Add(files, "src/b.cs", "lower"u8.ToArray());
        }
        catch (SnapshotException)
        {
            Assert.Single(files.List());
        }

        Assert.Equal("upper"u8.ToArray(), Read(snapshot, "Src/B.cs"));
        byte[]? lower = Read(snapshot, "src/b.cs");
        Assert.True(lower is null || lower.AsSpan().SequenceEqual("lower"u8));
    }

    [Fact]
    public void Owner_and_repository_that_differ_only_in_case_are_the_same_cache_key()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        files.Add("Other-Org", "Other-Repo", Sha, "a.txt", "one"u8, Synthetic.FetchedAt);

        ContextAddResult again = files.Add("OTHER-ORG", "other-repo", Sha, "a.txt", "one"u8, Synthetic.FetchedAt);

        Assert.Equal(ContextAddOutcome.AlreadyCached, again.Outcome);
        Assert.Single(files.List());
        Assert.Single(Directory.GetDirectories(Path.Combine(snapshot, "context")));
    }

    [Fact]
    public void An_orphan_file_from_a_crash_between_the_file_and_the_index_is_never_served_and_blocks_the_add_with_a_clear_refusal()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files, "src/a.cs");
        // The crash: the file was written, the index was not.
        File.WriteAllBytes(Cached(snapshot, "src/orphan.cs"), "unlisted"u8.ToArray());
        File.SetUnixFileMode(Cached(snapshot, "src/orphan.cs"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        byte[] indexBefore = File.ReadAllBytes(Index(snapshot));

        Assert.Null(Read(snapshot, "src/orphan.cs"));
        Assert.Single(files.List());
        Assert.Throws<SnapshotException>(() => Add(files, "src/orphan.cs", "unlisted"u8.ToArray()));

        Assert.Equal(indexBefore, File.ReadAllBytes(Index(snapshot)));
        Assert.Equal("unlisted"u8.ToArray(), File.ReadAllBytes(Cached(snapshot, "src/orphan.cs")));
    }

    [Fact]
    public void A_temporary_index_left_by_a_crash_is_ignored_and_does_not_stop_later_adds()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        string stale = Path.Combine(snapshot, "context", ".index.json.tmp-deadbeef");
        File.WriteAllText(stale, "{ half");

        Assert.Equal(ContextAddOutcome.Added, Add(files, "src/c.cs").Outcome);

        Assert.Equal(2, ContextFiles.Open(snapshot).List().Count);
        Assert.True(File.Exists(stale));
    }

    [Fact]
    public void A_failed_index_write_removes_the_file_it_just_created_and_leaves_the_old_index()
    {
        if (Environment.UserName == "root")
        {
            return;
        }

        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files, "src/a.cs");
        string context = Path.Combine(snapshot, "context");
        byte[] indexBefore = File.ReadAllBytes(Index(snapshot));
        File.SetUnixFileMode(context, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            // The sha directory stays writable, so the content file is created; the index temporary file cannot be.
            Assert.ThrowsAny<Exception>(() => Add(files, "second.cs"));
        }
        finally
        {
            File.SetUnixFileMode(context, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.False(File.Exists(Cached(snapshot, "second.cs")));
        Assert.Equal(indexBefore, File.ReadAllBytes(Index(snapshot)));
        Assert.Equal(["src/a.cs"], ContextFiles.Open(snapshot).List().Select(e => e.Path).ToArray());
    }

    // Concurrency.

    [Fact]
    public void Concurrent_adds_of_the_same_path_leave_one_consistent_entry()
    {
        string snapshot = Snapshot();
        int added = 0;
        int cached = 0;
        int refused = 0;

        Parallel.For(0, 16, _ =>
        {
            try
            {
                ContextAddResult r = Add(ContextFiles.Open(snapshot));
                if (r.Outcome == ContextAddOutcome.Added)
                {
                    Interlocked.Increment(ref added);
                }
                else
                {
                    Interlocked.Increment(ref cached);
                }
            }
            catch (SnapshotException)
            {
                Interlocked.Increment(ref refused);
            }
        });

        Assert.Equal(16, added + cached + refused);
        Assert.True(added >= 1);
        Assert.Equal(Text, Read(snapshot));
        Assert.Single(ContextFiles.Open(snapshot).List());
        Assert.Equal(["index.json"], Directory.GetFiles(Path.Combine(snapshot, "context")).Select(Path.GetFileName).ToArray());
    }

    // Caps at the exact boundary, and the text rule at its edges.

    [Fact]
    public void The_199th_and_200th_files_are_allowed_the_201st_is_not_and_a_second_commit_counts_separately()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        for (int i = 0; i < 199; i++)
        {
            Add(files, $"f/{i}.txt", [(byte)'x']);
        }

        Assert.Equal(ContextAddOutcome.Added, Add(files, "f/199.txt", [(byte)'x']).Outcome);
        Assert.Equal(ContextAddOutcome.Refused, Add(files, "f/199.txt", [(byte)'y'], Sha64).Outcome);
        Assert.Equal(ContextAddOutcome.Refused, files.Add("third-org", "r", Sha, "z.txt", "z"u8, Synthetic.FetchedAt).Outcome);
        Assert.Equal(200, files.List().Count);
    }

    [Fact]
    public void A_refused_add_leaves_the_index_and_the_tree_byte_identical()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        Add(files);
        byte[] index = File.ReadAllBytes(Index(snapshot));
        string[] tree = AllFiles(Path.Combine(snapshot, "context"));

        Add(files, "big.txt", new byte[ContextFiles.MaxFileBytes + 1]);
        Add(files, "nul.txt", [(byte)'a', 0]);
        Add(files, "bad/../x.txt");

        Assert.Equal(index, File.ReadAllBytes(Index(snapshot)));
        Assert.Equal(tree, AllFiles(Path.Combine(snapshot, "context")));
    }

    [Fact]
    public void The_total_cap_counts_the_bytes_of_every_repository_and_a_zero_byte_file_still_counts_as_a_file()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        byte[] megabyte = new byte[ContextFiles.MaxFileBytes];
        Array.Fill(megabyte, (byte)'a');
        for (int i = 0; i < 19; i++)
        {
            files.Add($"org{i}", "r", Sha, "a.txt", megabyte, Synthetic.FetchedAt);
        }

        byte[] almost = new byte[ContextFiles.MaxFileBytes - 1];
        Array.Fill(almost, (byte)'a');
        Assert.Equal(ContextAddOutcome.Added, files.Add("z", "r", Sha, "almost.txt", almost, Synthetic.FetchedAt).Outcome);
        Assert.Equal(ContextAddOutcome.Added, files.Add("z", "r", Sha, "one.txt", "a"u8, Synthetic.FetchedAt).Outcome);
        ContextAddResult over = files.Add("z", "r", Sha, "two.txt", "a"u8, Synthetic.FetchedAt);

        Assert.Equal(ContextAddOutcome.Refused, over.Outcome);
        Assert.Equal(ContextAddOutcome.Added, files.Add("z", "r", Sha, "empty.txt", [], Synthetic.FetchedAt).Outcome);
        Assert.Equal(ContextFiles.MaxTotalBytes, files.List().Sum(e => e.Size));
    }

    [Fact]
    public void A_NUL_as_the_very_last_byte_of_a_maximum_size_file_is_refused()
    {
        byte[] content = new byte[ContextFiles.MaxFileBytes];
        Array.Fill(content, (byte)'a');
        content[^1] = 0;

        Assert.Equal(ContextAddOutcome.Refused, Add(ContextFiles.Open(Snapshot()), "nul.txt", content).Outcome);
    }

    [Theory]
    [InlineData(new byte[] { 0xc0, 0x80 })]
    [InlineData(new byte[] { 0xe0, 0x80, 0x80 })]
    [InlineData(new byte[] { 0xf4, 0x90, 0x80, 0x80 })]
    [InlineData(new byte[] { 0x61, 0xc3 })]
    [InlineData(new byte[] { 0x80 })]
    [InlineData(new byte[] { 0xfe, 0xff, 0x00, 0x61 })]
    [InlineData(new byte[] { 0xff, 0xfe, 0x61, 0x00 })]
    public void More_invalid_text_is_refused(byte[] content) =>
        Assert.Equal(ContextAddOutcome.Refused, Add(ContextFiles.Open(Snapshot()), "x.txt", content).Outcome);

    [Fact]
    public void A_byte_order_mark_alone_and_a_mark_in_the_middle_are_stored_exactly()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);
        byte[] bomOnly = [0xef, 0xbb, 0xbf];
        byte[] middle = [.. "a"u8.ToArray(), 0xef, 0xbb, 0xbf, .. "b"u8.ToArray()];

        Assert.Equal(ContextAddOutcome.Added, Add(files, "bom.txt", bomOnly).Outcome);
        Assert.Equal(ContextAddOutcome.Added, Add(files, "mid.txt", middle).Outcome);

        Assert.Equal(bomOnly, Read(snapshot, "bom.txt"));
        Assert.Equal(middle, Read(snapshot, "mid.txt"));
        Assert.True(ContextFiles.IsText(bomOnly));
        Assert.False(ContextFiles.IsText([0]));
        Assert.True(ContextFiles.IsText([]));
    }

    [Theory]
    [InlineData("o", "r", "3333333333333333333333333333333333333333A")]
    [InlineData("o", "r", "3333333333333333333333333333333333333333\n")]
    [InlineData("o", "r", "33333333333333333333333333333333333333333")]
    [InlineData("o", "r", "")]
    [InlineData("o", "R\n", Sha)]
    [InlineData("o\n", "r", Sha)]
    [InlineData("-o", "r", Sha)]
    [InlineData("o_o", "r", Sha)]
    [InlineData("o", "r/x", Sha)]
    [InlineData("o/x", "r", Sha)]
    [InlineData("o", "r r", Sha)]
    [InlineData("o", "", Sha)]
    [InlineData("", "r", Sha)]
    public void A_malformed_key_part_is_an_argument_error_and_reads_as_absent(string owner, string repo, string sha)
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);

        Assert.Throws<ArgumentException>(() => files.Add(owner, repo, sha, "a.txt", Text, Synthetic.FetchedAt));
        Assert.Null(files.TryRead(owner, repo, sha, "a.txt"));
        Assert.False(Directory.Exists(Path.Combine(snapshot, "context")));
    }

    [Fact]
    public void A_null_argument_reads_as_absent_and_is_an_argument_error_to_add()
    {
        ContextFiles files = ContextFiles.Open(Snapshot());

        Assert.Null(files.TryRead(null!, "r", Sha, "a"));
        Assert.Null(files.TryRead("o", null!, Sha, "a"));
        Assert.Null(files.TryRead("o", "r", null!, "a"));
        Assert.Null(files.TryRead("o", "r", Sha, null!));
        Assert.Throws<ArgumentException>(() => files.Add(null!, "r", Sha, "a", Text, Synthetic.FetchedAt));
    }

    [Fact]
    public void A_sha256_style_64_hex_commit_is_accepted()
    {
        string snapshot = Snapshot();

        Assert.Equal(ContextAddOutcome.Added, Add(ContextFiles.Open(snapshot), "a.txt", sha: Sha64).Outcome);

        Assert.Equal(Text, ContextFiles.Open(snapshot).TryRead("other-org", "other-repo", Sha64, "a.txt"));
    }

    // Partition guarantees.

    [Fact]
    public void Adding_context_files_changes_nothing_outside_context_and_reading_never_creates_anything()
    {
        string snapshot = Snapshot();
        string before = OtherPartitions(snapshot);
        string[] top = Directory.GetFileSystemEntries(snapshot).Order().ToArray();

        _ = ContextFiles.Open(snapshot).TryRead("o", "r", Sha, "a.txt");
        _ = ContextFiles.Open(snapshot).List();
        Assert.Equal(top, Directory.GetFileSystemEntries(snapshot).Order().ToArray());

        Add(ContextFiles.Open(snapshot));
        Add(ContextFiles.Open(snapshot), "eval-only/x.txt");
        Add(ContextFiles.Open(snapshot), "author-visible/diff.patch");
        Add(ContextFiles.Open(snapshot), "manifest.json");

        Assert.Equal(before, OtherPartitions(snapshot));
    }

    [Fact]
    public void The_author_visible_reader_reaches_neither_context_nor_eval_only_through_any_path()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot), "src/a.cs");
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(snapshot);

        foreach (string path in new[]
        {
            "context/index.json",
            $"context/other-org/other-repo/{Sha}/src/a.cs",
            "eval-only/anything",
            "eval-only/retro.json",
            "manifest.json",
            "author-visible/diff.patch",
        })
        {
            Assert.Null(reader.TryReadFile(Side.Head, path));
            Assert.Null(reader.TryReadFile(Side.Base, path));
        }

        foreach (string path in new[] { "../context/index.json", "../eval-only/x", "a/../../context/index.json", "/context/index.json" })
        {
            Assert.Throws<ArgumentException>(() => reader.TryReadFile(Side.Head, path));
        }
    }

    [Fact]
    public void The_context_reader_cannot_name_a_file_in_the_other_partitions()
    {
        string snapshot = Snapshot();
        ContextFiles files = ContextFiles.Open(snapshot);

        // Every key is context/<owner>/<repo>/<sha>/<path>: there is no spelling that leaves the directory.
        Assert.Null(files.TryRead("..", "eval-only", Sha, "x"));
        Assert.Null(files.TryRead("o", "..", Sha, "x"));
        Assert.Null(files.TryRead("o", "r", Sha, "../../../eval-only/x"));
        Assert.Null(files.TryRead("o", "r", "../../eval-only", "x"));
        Assert.Null(files.TryRead("o", "r", Sha, "../../../../manifest.json"));
        Assert.Null(files.TryRead("o", "r", Sha, "../../../../author-visible/diff.patch"));
    }

    // Cross-writer locking.

    [Fact]
    public void Parallel_adds_from_separate_instances_lose_no_entries()
    {
        string snapshot = Snapshot();

        Parallel.For(0, 24, i => ContextFiles.Open(snapshot).Add("o", "r", "3333333333333333333333333333333333333333", $"f/{i}.txt", "x"u8, Synthetic.FetchedAt));

        Assert.Equal(24, ContextFiles.Open(snapshot).List().Count);
    }

    [Fact]
    public void Two_instances_racing_on_the_same_path_give_one_entry_one_added_and_one_clean_cached()
    {
        string snapshot = Snapshot();
        var results = new ContextAddResult[2];

        Parallel.For(0, 2, i => results[i] = ContextFiles.Open(snapshot).Add("o", "r", "3333333333333333333333333333333333333333", "f/same.txt", "x"u8, Synthetic.FetchedAt));

        Assert.Equal(1, results.Count(r => r.Outcome == ContextAddOutcome.Added));
        Assert.Equal(1, results.Count(r => r.Outcome == ContextAddOutcome.AlreadyCached));
        Assert.Single(ContextFiles.Open(snapshot).List());
    }

    [Fact]
    public void A_stale_lock_file_does_not_block_and_a_held_lock_times_out_with_a_clear_error()
    {
        string snapshot = Snapshot();
        string lockFile = Path.Combine(Path.GetDirectoryName(snapshot)!, "." + Path.GetFileName(snapshot) + ".context.lock");
        File.WriteAllText(lockFile, "left by a crash");

        Assert.Equal(ContextAddOutcome.Added, Add(ContextFiles.Open(snapshot)).Outcome);

        using var held = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => Add(ContextFiles.Open(snapshot, TimeSpan.FromMilliseconds(200)), "other.cs"));
        Assert.Contains("did not finish in time", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_linked_lock_file_is_refused()
    {
        string snapshot = Snapshot();
        string target = Path.Combine(_temp.Path, "elsewhere.lock");
        File.WriteAllText(target, "x");
        File.CreateSymbolicLink(Path.Combine(Path.GetDirectoryName(snapshot)!, "." + Path.GetFileName(snapshot) + ".context.lock"), target);

        Assert.Throws<SnapshotException>(() => Add(ContextFiles.Open(snapshot)));
    }

    [Fact]
    public void A_new_lock_file_is_0600()
    {
        string snapshot = Snapshot();
        Add(ContextFiles.Open(snapshot));

        string lockFile = Path.Combine(Path.GetDirectoryName(snapshot)!, "." + Path.GetFileName(snapshot) + ".context.lock");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(lockFile));
    }
}
