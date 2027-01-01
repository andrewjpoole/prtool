using System.Text;
using PrTooling.Cli.Lsp;
using PrTooling.Cli.Stories;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.GitHub;
using PrTooling.GitHub.Git;
using PrTooling.GitHub.Processes;
using PrTooling.Lsp;

namespace PrTooling.Cli.Tests;

/// <summary>Code-navigation worktree, restore and doctor (docs/design/lsp.md, slice 1), against a fake process boundary: no git, network or language server runs.</summary>
public sealed class LspCliTests : IDisposable
{
    private const string Head = "2222222222222222222222222222222222222222";
    private readonly ConfigTestTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly PullRequestRef Pr = new(RepositoryName.TryParse("example-org/example-repo", out RepositoryName? r) ? r : throw new InvalidOperationException(), 42);

    private string WorkRoot => Path.Combine(PurgeCommand.RealPath(_tree.Root)!, ".prtool", "work");

    /// <summary>A git that only records, and writes the checked-out files where --work-tree points.</summary>
    private static FakeProcessRunner FakeGit() => new(r =>
    {
        string? workTree = r.Arguments.FirstOrDefault(a => a.StartsWith("--work-tree=", StringComparison.Ordinal));
        if (workTree is not null && r.Arguments.Contains("checkout"))
        {
            string dir = workTree["--work-tree=".Length..];
            File.WriteAllText(Path.Combine(dir, "Fixture.sln"), "sln");
            Directory.CreateDirectory(Path.Combine(dir, "src"));
            File.WriteAllText(Path.Combine(dir, "src", "a.cs"), "class A {}");
            if (!OperatingSystem.IsWindows())
            {
                File.CreateSymbolicLink(Path.Combine(dir, "outside-link"), _tree_outside);
            }
        }

        return new ProcessResult(ProcessOutcome.Exited, 0, string.Empty, string.Empty);
    });

    private static string _tree_outside = string.Empty;

    private WorktreeManager Manager(FakeProcessRunner runner) =>
        new(new GitClient(runner, new GitOptions("/opt/fake/bin/git"), new InterimStderrRedactor()), WorkRoot);

    [Fact]
    public async Task A_worktree_needs_consent_runs_exactly_init_fetch_checkout_is_private_and_is_reused()
    {
        string outside = Path.Combine(_tree.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "keep");
        _tree_outside = outside;
        FakeProcessRunner runner = FakeGit();
        WorktreeManager manager = Manager(runner);

        _ = await Assert.ThrowsAsync<ArgumentNullException>(() => manager.CreateAsync(Pr, Head, null!, Ct));
        Assert.Empty(runner.Requests);

        Worktree made = await manager.CreateAsync(Pr, Head, WorktreeConsent.Accepted(), Ct);

        Assert.False(made.Reused);
        Assert.Equal(["init", "fetch", "checkout"], runner.Requests.Select(q => q.Arguments.Contains("checkout") ? "checkout" : q.Arguments.Contains("fetch") ? "fetch" : "init"));
        ProcessRequest fetch = runner.Requests[1];
        Assert.Equal(["fetch", "--depth=1", "https://github.com/example-org/example-repo.git", Head], fetch.Arguments.Skip(fetch.Arguments.ToList().IndexOf("fetch")));
        Assert.DoesNotContain(runner.Requests, q => q.Arguments.Any(a => a.Contains("blob:none", StringComparison.Ordinal)));
        Assert.True(File.Exists(Path.Combine(made.Directory, "src", "a.cs")));
        Assert.StartsWith(WorkRoot, made.Directory, StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(made.Directory));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(made.SessionDirectory));
        }

        Assert.True((await manager.CreateAsync(Pr, Head, WorktreeConsent.Accepted(), Ct)).Reused);
        Assert.Equal(3, runner.Requests.Count);

        // Removing the PR removes the worktree, and a link inside it is removed as a link, never followed.
        string raw = Path.Combine(_tree.Root, "raw");
        string stories = Path.Combine(_tree.Root, "stories");
        string reviews = Path.Combine(_tree.Root, "reviews");
        foreach (string dir in new[] { raw, stories, reviews })
        {
            Directory.CreateDirectory(dir);
        }

        PrRemoval.Result result = PrRemoval.Run(PurgeCommand.RealPath(raw)!, PurgeCommand.RealPath(stories)!, PurgeCommand.RealPath(reviews)!, "example-org", "example-repo", "42", WorkRoot);

        Assert.Equal(PrRemoval.Outcome.Removed, result.Outcome);
        Assert.False(Directory.Exists(Path.Combine(WorkRoot, "example-org")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(outside, "precious.txt")));
    }

    [Fact]
    public async Task Restore_runs_one_restore_with_a_built_environment_in_the_worktree_and_refuses_an_ambiguous_root()
    {
        string work = Path.Combine(_tree.Root, "wt");
        string session = Path.Combine(_tree.Root, "sess");
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(session);
        File.WriteAllText(Path.Combine(work, "A.sln"), string.Empty);
        File.WriteAllText(Path.Combine(work, "package-lock.json"), "{}");
        var wt = new Worktree(work, session, Head, Reused: false);
        Environment.SetEnvironmentVariable("GH_TOKEN", "s3cret-value");
        try
        {
            var runner = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.Exited, 0, "ok", string.Empty));
            Assert.Equal(["csharp", "typescript"], DependencyRestore.Detect(work));

            RestoreResult cs = await DependencyRestore.RunAsync(runner, wt, "csharp", "/opt/dotnet/dotnet", null, "/opt/dotnet:/usr/bin", "/opt/dotnet", new InterimStderrRedactor(), Ct);
            RestoreResult ts = await DependencyRestore.RunAsync(runner, wt, "typescript", null, "/opt/node/npm", "/opt/node:/usr/bin", null, new InterimStderrRedactor(), Ct);

            Assert.True(cs.Ok && ts.Ok);
            Assert.Equal(["restore", Path.Combine(work, "A.sln"), "--nologo", "--verbosity", "minimal"], runner.Requests[0].Arguments);
            Assert.Equal(["ci", "--ignore-scripts", "--no-audit", "--no-fund"], runner.Requests[1].Arguments);
            Assert.All(runner.Requests, q =>
            {
                Assert.Equal(work, q.WorkingDirectory);
                Assert.Empty(q.InheritedAllowlist!);
                Assert.DoesNotContain(q.Environment.Keys, LspEnvironment.IsSecretLike);
                Assert.DoesNotContain(q.Environment.Values, v => v?.Contains("s3cret", StringComparison.Ordinal) == true);
                Assert.StartsWith(session, q.Environment["HOME"], StringComparison.Ordinal);
                Assert.True(q.Timeout <= TimeSpan.FromMinutes(10));
            });

            File.WriteAllText(Path.Combine(work, "B.slnx"), string.Empty);
            RestoreResult ambiguous = await DependencyRestore.RunAsync(runner, wt, "csharp", "/opt/dotnet/dotnet", null, "/x", null, new InterimStderrRedactor(), Ct);
            Assert.False(ambiguous.Ok);
            Assert.Equal(2, runner.Requests.Count);

            var failing = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.Exited, 1, string.Empty, "error: boom ghp_0123456789abcdefghijklmnopqrstuvwxyz"));
            File.Delete(Path.Combine(work, "B.slnx"));
            RestoreResult failed = await DependencyRestore.RunAsync(failing, wt, "csharp", "/opt/dotnet/dotnet", null, "/x", null, new InterimStderrRedactor(), Ct);
            Assert.False(failed.Ok);
            Assert.DoesNotContain("ghp_", failed.Summary, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GH_TOKEN", null);
        }
    }

    [Fact]
    public async Task Doctor_reports_ok_missing_and_mismatched_pins_prints_install_text_and_exits_non_zero_for_a_required_server()
    {
        string dir = Path.Combine(_tree.Root, "tools");
        Directory.CreateDirectory(dir);
        string good = Path.Combine(dir, "good");
        string bad = Path.Combine(dir, "bad");
        File.WriteAllText(good, "server-a");
        File.WriteAllText(bad, "server-b");
        string goodHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("server-a")));
        var runner = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.Exited, 0, "tool 1.2.3\n", string.Empty));
        LspServerDefinition Def(string id, string file, string? pin, bool required, string version = "1.2.3") =>
            new(id, "x", version, file, [], [new LspPin(file, pin)], ["--version"], "install " + id + " like so", required);

        async Task<(int Exit, string Text)> Run(params LspServerDefinition[] servers)
        {
            var sw = new StringWriter();
            int exit = await LspDoctor.RunAsync(servers, runner, "/usr/bin", null, Path.Combine(_tree.Root, "scratch"), new InterimStderrRedactor(), sw, Ct);
            return (exit, sw.ToString());
        }

        (int okExit, string ok) = await Run(Def("a", good, goodHash, true));
        Assert.Equal(0, okExit);
        Assert.Contains("a (x, pinned 1.2.3): OK", ok, StringComparison.Ordinal);
        Assert.DoesNotContain("How to install", ok, StringComparison.Ordinal);

        (int mismatchExit, string mismatch) = await Run(Def("b", bad, goodHash, true));
        Assert.Equal(1, mismatchExit);
        Assert.Contains("PIN-MISMATCH", mismatch, StringComparison.Ordinal);
        Assert.Contains("install b like so", mismatch, StringComparison.Ordinal);

        (int missingExit, string missing) = await Run(Def("c", Path.Combine(dir, "nope"), goodHash, true));
        Assert.Equal(1, missingExit);
        Assert.Contains("MISSING", missing, StringComparison.Ordinal);

        (int optionalExit, _) = await Run(Def("d", Path.Combine(dir, "nope"), goodHash, false), Def("a", good, goodHash, true));
        Assert.Equal(0, optionalExit);

        (int wrongVersionExit, string wrongVersion) = await Run(Def("e", good, goodHash, true, version: "9.9.9"));
        Assert.Equal(1, wrongVersionExit);
        Assert.Contains("VERSION-MISMATCH", wrongVersion, StringComparison.Ordinal);

        Assert.All(runner.Requests, q =>
        {
            Assert.Equal(["--version"], q.Arguments);
            Assert.Empty(q.InheritedAllowlist!);
        });
    }

    [Fact]
    public async Task Prepare_without_accepting_the_warning_prints_it_and_starts_nothing()
    {
        var runner = new FakeProcessRunner();
        CliHost host = _tree.Host(runner);
        var output = new StringWriter();

        int exit = await LspCommand.PrepareAsync(host, _ => "/usr/bin", "example-org/example-repo#42", Head, restore: true, accept: false, rootOption: _tree.Root, output, new StringWriter(), Ct);

        Assert.Equal(1, exit);
        Assert.Contains("Only enable it for PRs you trust", output.ToString(), StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
        Assert.False(Directory.Exists(Path.Combine(_tree.Root, ".prtool")));
    }
}
