using System.Diagnostics;
using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests;

/// <summary>Every command that reads a file the user names refuses a FIFO, a directory and a device at once instead of blocking.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class UserFileFifoTests : IDisposable
{
    private readonly ConfigTestTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private static string Repo(string relative)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return Path.Combine(dir.FullName, relative);
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found.");
    }

    private static string Snapshot => Repo("fixtures/synthetic/viewer/fixtures/raw/example-org/example-repo/42");

    private string Story => _tree.WriteFile(Path.Combine(_tree.Root, "work", "story.json"), File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")));

    private async Task<string> MakeFifo()
    {
        string fifo = Path.Combine(_tree.Root, "work", $"fifo{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.GetDirectoryName(fifo)!);
        using var mk = Process.Start(new ProcessStartInfo("mkfifo", fifo) { UseShellExecute = false })!;
        await mk.WaitForExitAsync(TestContext.Current.CancellationToken);
        return fifo;
    }

    private async Task<int> ExitWithin5s(string fifo, params string[] args)
    {
        CliHost host = _tree.Host(new FakeProcessRunner(), _tree.Root);
        Task<int> run = Task.Run(async () =>
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            return await CliApp.RunAsync(args, stdout, stderr, _ => null, host);
        });
        Task finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        if (finished != run)
        {
            await using (var unblock = new FileStream(fifo, FileMode.Open, FileAccess.Write))
            {
                unblock.Write("{}"u8);
            }

            await run;
        }

        Assert.True(finished == run, "the command blocked reading a FIFO");
        return await run;
    }

    [Fact]
    public async Task A_fifo_story_or_ops_file_is_refused_with_exit_2_by_every_reader_and_never_blocks()
    {
        string fifo = await MakeFifo();
        string story = Story;
        string ops = _tree.WriteFile(Path.Combine(_tree.Root, "work", "ops.json"), "[]");

        Assert.Equal(2, await ExitWithin5s(fifo, "story", "edit", "--story", fifo, "--snapshot", Snapshot, "--ops", ops));
        Assert.Equal(2, await ExitWithin5s(fifo, "story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", fifo));
        Assert.Equal(2, await ExitWithin5s(fifo, "story", "render", "--story", fifo, "--snapshot", Snapshot));
        Assert.Equal(2, await ExitWithin5s(fifo, "rabbit-hole", "list", "--story", fifo));
        Assert.Equal(2, await ExitWithin5s(fifo, "rabbit-hole", "add", "--story", fifo, "--snapshot", Snapshot, "--spec", story));
        Assert.Equal(2, await ExitWithin5s(fifo, "rabbit-hole", "remove", "--story", fifo, "--snapshot", Snapshot, "--id", "t1"));
        Assert.Equal(2, await ExitWithin5s(fifo, "validate", "--story", fifo, "--snapshot", Snapshot));
        Assert.Equal(2, await ExitWithin5s(fifo, "coverage", "--story", fifo, "--snapshot", Snapshot));
    }

    [Fact]
    public async Task A_directory_and_a_device_are_refused_and_a_symlink_to_a_regular_file_still_works()
    {
        string story = Story;
        string link = Path.Combine(_tree.Root, "work", "link.json");
        File.CreateSymbolicLink(link, story);

        Assert.Equal(2, await ExitWithin5s(story, "rabbit-hole", "list", "--story", Path.GetDirectoryName(story)!));
        Assert.Equal(2, await ExitWithin5s(story, "rabbit-hole", "list", "--story", "/dev/zero"));
        Assert.Equal(0, await ExitWithin5s(story, "rabbit-hole", "list", "--story", link));
    }
}
