using System.Text;
using PrTooling.Core.Model;
using PrTooling.Store.Io;

namespace PrTooling.Store.Tests;

/// <summary>
/// WI-06 acceptance (b) and (c), plus the RA-4 canonical-path rule. One row per rejected shape
/// (RA-2), each on the read path and the write path, and each input fails exactly one rule.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class PathSafetyTests
{
    public static TheoryData<string> RejectedRelativePaths() => new(
        "../eval-only/x",           // parent traversal at the start
        "author-visible/../eval-only/reviews.json", // traversal in the middle
        "/etc/passwd",              // absolute
        "author-visible\\diff.patch", // backslash
        "author-visible/diff.patch\0", // NUL
        "author-visible//diff.patch", // empty segment
        "./author-visible/diff.patch", // dot segment
        "author-visible/");          // trailing '/'

    [Theory]
    [MemberData(nameof(RejectedRelativePaths))]
    public void SafeDirectory_refuses_the_path_on_read(string relative)
    {
        using var temp = new TempDir();
        SafeDirectory directory = SafeDirectory.Open(temp.Path);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => directory.ReadFile(relative, 1024));
        Assert.Contains("snapshot path must be relative", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(RejectedRelativePaths))]
    public void SafeDirectory_refuses_the_path_on_write(string relative)
    {
        using var temp = new TempDir();
        SafeDirectory directory = SafeDirectory.Open(temp.Path);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => directory.CreateFile(relative, "x"u8));
        Assert.Contains("snapshot path must be relative", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    public static TheoryData<string> RejectedRepoPaths() => new(
        "../x.cs", "a/../../x.cs", "/abs.cs", "a\\b.cs", "a\0b.cs", "a//b.cs", "./a.cs", "a/");

    [Theory]
    [MemberData(nameof(RejectedRepoPaths))]
    public void The_author_reader_refuses_the_path_without_touching_the_filesystem(string path)
    {
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.Throws<ArgumentException>(() => reader.TryReadFile(Side.Head, path));
    }

    [Theory]
    [MemberData(nameof(RejectedRepoPaths))]
    public void The_writer_refuses_a_touched_file_with_the_path(string path)
    {
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input(files: [new TouchedFile(Side.Head, path, "x"u8.ToArray())]);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        Assert.Contains("touched file path", ex.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(temp.Raw, "example-org", "example-repo", "42")));
    }

    [Fact]
    public void The_author_reader_cannot_read_eval_only_x()
    {
        // Acceptance (b): "../eval-only/x" from the author-visible files root, both sides.
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.Throws<ArgumentException>(() => reader.TryReadFile(Side.Head, "../eval-only/x"));
        Assert.Throws<ArgumentException>(() => reader.TryReadFile(Side.Base, "../../../eval-only/reviews.json"));
    }

    [Fact]
    public void The_author_reader_does_not_follow_a_planted_link_to_eval_only_data()
    {
        // A stored path that is listed in the manifest but has been replaced by a link to eval-only data.
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        string stored = Path.Combine(snapshot, "author-visible", "files", "head", "src", "a.cs");
        File.Delete(stored);
        File.CreateSymbolicLink(stored, Path.Combine(snapshot, "eval-only", "reviews.json"));

        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(snapshot);
        Assert.Throws<SnapshotException>(() => reader.TryReadFile(Side.Head, "src/a.cs"));
    }

    [Fact]
    public void A_link_in_a_directory_component_is_refused_on_read()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        string src = Path.Combine(snapshot, "author-visible", "files", "head", "src");
        Directory.Move(src, src + "-real");
        Directory.CreateSymbolicLink(src, src + "-real");

        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(snapshot);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => reader.TryReadFile(Side.Head, "src/a.cs"));
        Assert.Contains("symbolic link", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_in_a_directory_component_is_refused_on_write()
    {
        using var temp = new TempDir();
        string outside = Path.Combine(temp.Path, "outside");
        Directory.CreateDirectory(outside);
        string inside = Path.Combine(temp.Path, "inside");
        Directory.CreateDirectory(inside);
        Directory.CreateSymbolicLink(Path.Combine(inside, "author-visible"), outside);

        SafeDirectory directory = SafeDirectory.Open(inside);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => directory.CreateFile("author-visible/pr.json", "{}"u8));
        Assert.Contains("symbolic link", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Fact]
    public void A_dangling_link_at_the_file_name_is_refused_on_write()
    {
        using var temp = new TempDir();
        string outside = Path.Combine(temp.Path, "outside.json");
        string inside = Path.Combine(temp.Path, "inside");
        Directory.CreateDirectory(inside);
        File.CreateSymbolicLink(Path.Combine(inside, "pr.json"), outside);

        SafeDirectory directory = SafeDirectory.Open(inside);
        Assert.Throws<SnapshotException>(() => directory.CreateFile("pr.json", "{}"u8));
        Assert.False(File.Exists(outside));
    }

    [Fact]
    public void The_canonical_check_refuses_a_link_that_the_component_pre_check_does_not_see()
    {
        // Isolates RA-4's handle check from the component pre-check: open through a directory link
        // by giving the reader a root whose canonical path differs from the opened file's real path.
        using var temp = new TempDir();
        string real = Path.Combine(temp.Path, "real");
        Directory.CreateDirectory(real);
        File.WriteAllBytes(Path.Combine(real, "f.txt"), "x"u8.ToArray());
        string other = Path.Combine(temp.Path, "other");
        Directory.CreateDirectory(other);
        SafeDirectory directory = SafeDirectory.Open(other);

        // Swap 'other' for a link to 'real' after the canonical root was taken.
        Directory.Delete(other);
        Directory.CreateSymbolicLink(other, real);

        SnapshotException ex = Assert.Throws<SnapshotException>(() => directory.ReadFile("f.txt", 1024));
        Assert.Contains("real path", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_write_puts_no_bytes_at_the_out_of_root_target()
    {
        // Elrond WI-06 A3: the canonical check runs before any byte is written. The root is swapped
        // for a link after its canonical path was taken, so the create lands outside; the refusal
        // must come before stream.Write.
        using var temp = new TempDir();
        string outside = Path.Combine(temp.Path, "outside");
        Directory.CreateDirectory(outside);
        string other = Path.Combine(temp.Path, "other");
        Directory.CreateDirectory(other);
        SafeDirectory directory = SafeDirectory.Open(other);
        Directory.Delete(other);
        Directory.CreateSymbolicLink(other, outside);

        SnapshotException ex = Assert.Throws<SnapshotException>(() => directory.CreateFile("f.txt", "SECRET-BYTES"u8));
        Assert.Contains("real path", ex.Message, StringComparison.Ordinal);
        string landed = Path.Combine(outside, "f.txt");
        Assert.True(!File.Exists(landed) || new FileInfo(landed).Length == 0, "no bytes are written once the canonical check refuses");
    }

    [Fact]
    public void A_fifo_in_a_snapshot_is_refused_without_blocking()
    {
        // Faramir WI-06 A1, Elrond A2: a planted FIFO must not hang the reader (O_NONBLOCK), and is
        // refused as not a regular file.
        using var temp = new TempDir();
        string fifo = Path.Combine(temp.Path, "f.txt");
        MakeFifo(fifo);
        SafeDirectory directory = SafeDirectory.Open(temp.Path);

        Exception? thrown = null;
        var reader = new Thread(() =>
        {
            try
            {
                directory.ReadFile("f.txt", 1024);
            }
            catch (Exception ex)
            {
                thrown = ex;
            }
        })
        { IsBackground = true };
        reader.Start();
        bool finished = reader.Join(TimeSpan.FromSeconds(10));
        if (!finished)
        {
            // Release the blocked open (a writer opening the FIFO unblocks the reader), then fail.
            using (new FileStream(fifo, FileMode.Open, FileAccess.Write))
            {
            }

            reader.Join(TimeSpan.FromSeconds(10));
        }

        Assert.True(finished, "reading a FIFO blocked: the open is not O_NONBLOCK");
        Assert.IsType<SnapshotException>(thrown);
    }

    [Fact]
    public void The_no_follow_open_refuses_a_final_link_on_its_own()
    {
        // Isolates O_NOFOLLOW from the component pre-check and the canonical check, which both
        // also refuse this link when reached through ReadFile.
        using var temp = new TempDir();
        string target = Path.Combine(temp.Path, "target.txt");
        File.WriteAllText(target, "x");
        string link = Path.Combine(temp.Path, "link.txt");
        File.CreateSymbolicLink(link, target);

        using (Microsoft.Win32.SafeHandles.SafeFileHandle? regular = NoFollowOpen.ForRead(target))
        {
            Assert.NotNull(regular);
        }

        Assert.Null(NoFollowOpen.ForRead(link));
    }

    private static void MakeFifo(string path)
    {
        var start = new System.Diagnostics.ProcessStartInfo("mkfifo") { UseShellExecute = false };
        start.ArgumentList.Add("-m");
        start.ArgumentList.Add("600");
        start.ArgumentList.Add(path);
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(30)), "mkfifo did not finish");
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void A_case_folded_alias_is_refused_where_the_filesystem_folds_case()
    {
        // APFS (default) folds case: "SRC/A.CS" opens the stored "src/a.cs". The handle's real path
        // has the stored spelling, so the ordinal canonical check refuses the alias.
        using var temp = new TempDir();
        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        File.WriteAllBytes(Path.Combine(temp.Path, "src", "a.cs"), "x"u8.ToArray());
        bool folds = File.Exists(Path.Combine(temp.Path, "SRC", "A.CS"));
        Assert.SkipUnless(folds, "this filesystem is case-sensitive, so no alias exists");

        SafeDirectory directory = SafeDirectory.Open(temp.Path);
        Assert.Equal("x"u8.ToArray(), directory.ReadFile("src/a.cs", 1024));
        Assert.Throws<SnapshotException>(() => directory.ReadFile("SRC/A.CS", 1024));
    }

    [Fact]
    public void The_author_reader_returns_null_for_a_case_alias_of_a_stored_file()
    {
        // Lookups go through the manifest (ordinal), so an alias is unknown on every filesystem.
        using var temp = new TempDir();
        IAuthorVisibleSnapshotReader reader = AuthorVisibleSnapshot.Open(SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory);
        Assert.NotNull(reader.TryReadFile(Side.Head, "src/a.cs"));
        Assert.Null(reader.TryReadFile(Side.Head, "SRC/a.cs"));
    }

    [Fact]
    public void Two_touched_files_that_alias_on_the_filesystem_are_refused_not_merged()
    {
        using var temp = new TempDir();
        string probe = Path.Combine(temp.Path, "Probe");
        Directory.CreateDirectory(probe);
        bool folds = Directory.Exists(Path.Combine(temp.Path, "probe"));
        Assert.SkipUnless(folds, "this filesystem is case-sensitive, so both files are stored");

        SnapshotInput input = Synthetic.Input(files:
        [
            new TouchedFile(Side.Head, "Readme.md", Encoding.UTF8.GetBytes("one")),
            new TouchedFile(Side.Head, "README.md", Encoding.UTF8.GetBytes("two")),
        ]);
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        Assert.False(Directory.Exists(Path.Combine(temp.Raw, "example-org", "example-repo", "42")));
    }

    [Fact]
    public void An_owner_directory_whose_case_differs_is_refused_where_the_filesystem_folds_case()
    {
        // The staging directory's canonical path (on-disk case) must equal the spelled one, so a
        // second spelling of an owner never writes into the first one's directory.
        using var temp = new TempDir();
        Directory.CreateDirectory(Path.Combine(temp.Raw, "Example-Org", "example-repo"), SafeDirectory.DirectoryMode);
        File.SetUnixFileMode(temp.Raw, SafeDirectory.DirectoryMode);
        File.SetUnixFileMode(Path.Combine(temp.Raw, "Example-Org"), SafeDirectory.DirectoryMode);
        bool folds = Directory.Exists(Path.Combine(temp.Raw, "example-org"));
        Assert.SkipUnless(folds, "this filesystem is case-sensitive, so the two owners are distinct directories");

        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input()));
        Assert.Contains("staging directory", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(temp.Raw, "Example-Org", "example-repo")));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void A_dot_repository_name_is_refused(string repo)
    {
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input() with { PrRef = Synthetic.PrRef with { Repo = repo } };
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        Assert.False(Directory.Exists(temp.Raw));
    }

    [Fact]
    public void A_relative_snapshot_root_is_refused()
    {
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write("fixtures/raw", Synthetic.Input()));
        Assert.Throws<SnapshotException>(() => AuthorVisibleSnapshot.Open("fixtures/raw/example-org/example-repo/42"));
    }

    [Fact]
    public void A_snapshot_root_that_is_a_link_is_refused_on_write()
    {
        using var temp = new TempDir();
        string outside = Path.Combine(temp.Path, "elsewhere");
        Directory.CreateDirectory(outside, SafeDirectory.DirectoryMode);
        Directory.CreateSymbolicLink(temp.Raw, outside);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input()));
        Assert.Contains("symbolic link", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Fact]
    public void An_owner_directory_that_is_a_link_is_refused_on_write()
    {
        using var temp = new TempDir();
        Directory.CreateDirectory(temp.Raw, SafeDirectory.DirectoryMode);
        string outside = Path.Combine(temp.Path, "elsewhere");
        Directory.CreateDirectory(outside, SafeDirectory.DirectoryMode);
        Directory.CreateSymbolicLink(Path.Combine(temp.Raw, "example-org"), outside);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input()));
        Assert.Contains("symbolic link", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }
}
