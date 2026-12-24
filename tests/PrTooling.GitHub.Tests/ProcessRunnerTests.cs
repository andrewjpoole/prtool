using System.Diagnostics;
using System.Runtime.InteropServices;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>
/// The real <see cref="ProcessRunner"/> against standard Unix utilities (never gh). Skipped on
/// Windows, where these binaries do not exist.
/// </summary>
public sealed class ProcessRunnerTests
{
    private static readonly IReadOnlyDictionary<string, string?> NoChanges = new Dictionary<string, string?>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Arguments_are_passed_as_a_list_and_never_interpreted_by_a_shell()
    {
        string echo = Tool("echo");
        string[] arguments = ["a; echo injected", "$(id)", "`id`", "|", "&&", "*"];

        ProcessResult result = await new ProcessRunner().RunAsync(Request(echo, arguments), Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Join(' ', arguments), result.StandardOutput.TrimEnd('\n'));
    }

    [Fact]
    public async Task Environment_changes_set_and_remove_variables()
    {
        string env = Tool("env");
        var changes = new Dictionary<string, string?> { ["PRTOOL_TEST_SET"] = "1", ["GH_PAGER"] = string.Empty, ["HOME"] = null };

        ProcessResult result = await new ProcessRunner().RunAsync(Request(env, [], changes), Ct);

        string[] lines = result.StandardOutput.Split('\n');
        Assert.Contains("PRTOOL_TEST_SET=1", lines);
        Assert.Contains("GH_PAGER=", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("HOME=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_inherited_allowlist_drops_every_other_inherited_variable_and_keeps_exact_and_prefix_matches()
    {
        string env = Tool("env");
        const string Prefixed = "GCM_PRTOOL_TEST_KEPT";
        const string Dropped = "PRTOOL_TEST_DROPPED";
        Environment.SetEnvironmentVariable(Prefixed, "kept");
        Environment.SetEnvironmentVariable(Dropped, "dropped");
        try
        {
            var request = new ProcessRequest(env, [], new Dictionary<string, string?> { ["PRTOOL_TEST_SET"] = "1" }, TimeSpan.FromSeconds(30), 1024 * 1024, ["PATH", "GCM_*"]);
            ProcessResult result = await new ProcessRunner().RunAsync(request, Ct);

            string[] names = [.. result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l[..l.IndexOf('=', StringComparison.Ordinal)])];
            Assert.Contains("PATH", names);
            Assert.Contains(Prefixed, names);
            Assert.Contains("PRTOOL_TEST_SET", names);
            Assert.DoesNotContain(Dropped, names);
            Assert.DoesNotContain("HOME", names);
            Assert.All(names, n => Assert.True(n is "PATH" or "PRTOOL_TEST_SET" || n.StartsWith("GCM_", StringComparison.Ordinal) || n is "PWD" or "_" or "SHLVL" or "OLDPWD", n));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Prefixed, null);
            Environment.SetEnvironmentVariable(Dropped, null);
        }
    }

    [Fact]
    public async Task A_process_past_its_timeout_is_killed()
    {
        string sleep = Tool("sleep");
        var watch = Stopwatch.StartNew();

        ProcessResult result = await new ProcessRunner().RunAsync(Request(sleep, ["30"], timeout: TimeSpan.FromMilliseconds(300)), Ct);

        Assert.Equal(ProcessOutcome.TimedOut, result.Outcome);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task Output_beyond_the_bound_kills_the_process()
    {
        string yes = Tool("yes");

        ProcessResult result = await new ProcessRunner().RunAsync(Request(yes, [], maxOutputBytes: 4096), Ct);

        Assert.Equal(ProcessOutcome.OutputLimitExceeded, result.Outcome);
        Assert.True(result.StandardOutput.Length <= 4096);
    }

    [Fact]
    public async Task Non_zero_exit_code_is_returned()
    {
        ProcessResult result = await new ProcessRunner().RunAsync(Request(Tool("false"), []), Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.NotEqual(0, result.ExitCode);
    }

    [Fact]
    public async Task A_missing_executable_is_not_found()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths.");
        string missing = Path.Combine(Path.GetTempPath(), "prtool-missing-" + Guid.NewGuid().ToString("N"), "gh");

        ProcessResult result = await new ProcessRunner().RunAsync(Request(missing, []), Ct);

        Assert.Equal(ProcessOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task A_bare_executable_name_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new ProcessRunner().RunAsync(Request("gh", []), Ct));
    }

    [Fact]
    public async Task Caller_cancellation_kills_the_process_and_throws()
    {
        string sleep = Tool("sleep");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(Request(sleep, ["30"]), cts.Token));
    }

    // Elrond WI-16 W5-R1: the kill must reach the child and a grandchild. Each script records a
    // pid, keeps it alive far longer than the test waits, and sends the sleeper's output to
    // /dev/null so a surviving process cannot hold the runner's pipes open and hide the outcome.
    // "exec" makes the recorded pid the runner's own child; "&" makes it a grandchild.
    public static TheoryData<string> LongRunningScripts { get; } = new(
        "echo $$ > \"$1\"; exec sleep 600 >/dev/null 2>&1 </dev/null",
        "sleep 600 >/dev/null 2>&1 </dev/null & echo $! > \"$1\"; wait");

    [Theory]
    [MemberData(nameof(LongRunningScripts))]
    public async Task A_timed_out_child_and_grandchild_are_killed(string script)
    {
        string sh = Tool("sh");
        using var pidFile = new PidFile();
        try
        {
            ProcessResult result = await new ProcessRunner()
                .RunAsync(Request(sh, ["-c", script, "sh", pidFile.Path], timeout: TimeSpan.FromSeconds(2)), Ct)
                .WaitAsync(TimeSpan.FromSeconds(30), Ct);

            Assert.Equal(ProcessOutcome.TimedOut, result.Outcome);
            await AssertGoneAsync(pidFile.ReadPid());
        }
        finally
        {
            pidFile.KillIfAlive();
        }
    }

    [Theory]
    [MemberData(nameof(LongRunningScripts))]
    public async Task On_caller_cancellation_the_child_and_grandchild_are_killed(string script)
    {
        string sh = Tool("sh");
        using var pidFile = new PidFile();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        try
        {
            Task<ProcessResult> run = new ProcessRunner().RunAsync(Request(sh, ["-c", script, "sh", pidFile.Path]), cts.Token);
            await pidFile.WaitForPidAsync();
            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), Ct));
            await AssertGoneAsync(pidFile.ReadPid());
        }
        finally
        {
            pidFile.KillIfAlive();
        }
    }

    private static async Task AssertGoneAsync(int pid)
    {
        // Allow time for the reaper (an orphaned grandchild is reaped by init/launchd).
        var watch = Stopwatch.StartNew();
        while (IsAlive(pid) && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(50, Ct);
        }

        Assert.False(IsAlive(pid), $"process {pid} is still running after the runner returned");
    }

    private static bool IsAlive(int pid)
    {
        if (NativeMethods.Kill(pid, 0) != 0 && Marshal.GetLastPInvokeError() == ESrch)
        {
            return false;
        }

        // A killed process that nobody has reaped yet is a zombie: dead, but kill(pid, 0) still
        // succeeds. This happens to an orphaned grandchild when PID 1 does not reap (a container
        // whose entry point is a shell). A process that was never killed is never a zombie here.
        if (OperatingSystem.IsLinux())
        {
            try
            {
                string stat = File.ReadAllText($"/proc/{pid}/stat");
                char state = stat[stat.LastIndexOf(')') + 2];
                return state is not ('Z' or 'X');
            }
            catch (IOException)
            {
                return false;
            }
        }

        return true;
    }

    // <errno.h> ESRCH: no such process (3 on Linux and macOS).
    private const int ESrch = 3;

    /// <summary>A temporary file the script writes a pid to; kills that pid on cleanup.</summary>
    private sealed class PidFile : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "prtool-pid-" + Guid.NewGuid().ToString("N"));

        public async Task WaitForPidAsync()
        {
            var watch = Stopwatch.StartNew();
            while (TryReadPid() is null)
            {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "the script never wrote its pid");
                await Task.Delay(20, Ct);
            }
        }

        public int ReadPid() => TryReadPid() ?? throw new InvalidOperationException("the script never wrote its pid");

        public void KillIfAlive()
        {
            if (TryReadPid() is int pid && IsAlive(pid))
            {
                _ = NativeMethods.Kill(pid, 9);
            }
        }

        public void Dispose() => File.Delete(Path);

        private int? TryReadPid()
        {
            try
            {
                string text = File.ReadAllText(Path).Trim();
                return int.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out int pid) && pid > 1 ? pid : null;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }
    }

    private static class NativeMethods
    {
        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Kill(int pid, int signal);
    }

    private static ProcessRequest Request(
        string fileName,
        string[] arguments,
        IReadOnlyDictionary<string, string?>? environment = null,
        TimeSpan? timeout = null,
        int maxOutputBytes = 1024 * 1024) =>
        new(fileName, arguments, environment ?? NoChanges, timeout ?? TimeSpan.FromSeconds(30), maxOutputBytes);

    private static string Tool(string name)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses standard Unix utilities.");
        foreach (string directory in new[] { "/bin", "/usr/bin" })
        {
            string path = Path.Combine(directory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        Assert.Skip($"{name} not found in /bin or /usr/bin.");
        return string.Empty;
    }
}
