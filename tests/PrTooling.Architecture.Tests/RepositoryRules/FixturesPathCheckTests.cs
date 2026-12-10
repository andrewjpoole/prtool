using System.Diagnostics;

namespace PrTooling.Architecture.Tests.RepositoryRules;

/// <summary>
/// M0-plan WI-01 (h): runs eng/check-fixtures-paths.sh against a temporary git repository,
/// never this one, so nothing under fixtures/raw/ ever enters this repository's history.
/// Files are empty. Processes start with an argument list, never a shell command line.
/// </summary>
public sealed class FixturesPathCheckTests : IDisposable
{
    private static readonly string Script = Path.Combine(RepoLayout.Root, "eng", "check-fixtures-paths.sh");

    private readonly string _repo = Path.Combine(Path.GetTempPath(), "prtool-fixtures-check-" + Guid.NewGuid().ToString("N"));
    private readonly string _emptyGitConfig;

    public FixturesPathCheckTests()
    {
        Directory.CreateDirectory(_repo);
        _emptyGitConfig = Path.Combine(_repo, ".test-gitconfig");
        File.WriteAllText(_emptyGitConfig, string.Empty);
        Run("git", "init", "--quiet", _repo).AssertSuccess();
    }

    [Fact]
    public void Passes_with_only_synthetic_fixtures_and_the_readme()
    {
        Track("fixtures/synthetic/diff/add.diff");
        Track("fixtures/synthetic/validator/case.json");
        Track("fixtures/README.md");
        Track("src/unrelated.txt");

        ProcessResult result = RunCheck();

        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public void Passes_with_no_fixtures_at_all()
    {
        Assert.Equal(0, RunCheck().ExitCode);
    }

    [Theory]
    [InlineData("fixtures/raw/x.json")]
    [InlineData("fixtures/other/x.txt")]
    [InlineData("fixtures/x.json")]
    [InlineData("fixtures/synthetic.json")]
    public void Fails_when_a_file_outside_synthetic_is_force_added(string path)
    {
        Track("fixtures/synthetic/ok.diff");
        Track(path);

        ProcessResult result = RunCheck();

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(path, result.StandardError, StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_on_a_differently_cased_fixtures_directory()
    {
        Track("Fixtures/Raw/x.json");

        Assert.NotEqual(0, RunCheck().ExitCode);
    }

    [Fact]
    public void Fails_closed_outside_a_git_repository()
    {
        string notARepo = Path.Combine(Path.GetTempPath(), "prtool-not-a-repo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(notARepo);
        try
        {
            Assert.NotEqual(0, Run("bash", Script, notARepo).ExitCode);
        }
        finally
        {
            Directory.Delete(notARepo, recursive: true);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_repo, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup of a temporary directory.
        }
    }

    private ProcessResult RunCheck() => Run("bash", Script, _repo);

    /// <summary>Creates an empty file and force-adds it to the temporary repository's index.</summary>
    private void Track(string relativePath)
    {
        string full = Path.Combine(_repo, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, []);
        Run("git", "-C", _repo, "add", "--force", "--", relativePath).AssertSuccess();
    }

    private ProcessResult Run(string fileName, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Isolate from the developer's git configuration (hooks, templates, signing).
        startInfo.Environment["GIT_CONFIG_GLOBAL"] = _emptyGitConfig;
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using Process process = Process.Start(startInfo)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} did not finish within 30 seconds.");
        }

        return new ProcessResult(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
    {
        public void AssertSuccess() => Assert.True(ExitCode == 0, $"Command failed ({ExitCode}): {StandardError}");
    }
}
