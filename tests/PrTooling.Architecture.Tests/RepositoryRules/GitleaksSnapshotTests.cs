using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace PrTooling.Architecture.Tests.RepositoryRules;

/// <summary>
/// M0-plan WI-07 (snapshot scan): <c>eng/gitleaks.sh snapshot &lt;dir&gt;</c> against a temporary git
/// repository that holds copies of the script, pin and config (so its "raw root" is the temporary
/// one, never this repository's). The canary is a synthetic token assembled at run time, so no
/// token-shaped literal is committed. Skipped locally when the pinned gitleaks is not installed;
/// a failure in CI (where it is installed first).
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class GitleaksSnapshotTests : IDisposable
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private readonly string _repo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "prtool-snapshot-scan-" + Guid.NewGuid().ToString("N")));
    private readonly string _tmp;
    private readonly string _toolsDir;
    private readonly string _canary = "ghp_" + new string([.. Enumerable.Range(0, 36).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)])]);

    public GitleaksSnapshotTests()
    {
        _ = Directory.CreateDirectory(Path.Combine(_repo, "eng"));
        _tmp = Directory.CreateDirectory(Path.Combine(_repo, ".tmp")).FullName;
        foreach (string file in new[] { "eng/gitleaks.sh", "eng/gitleaks.pin", ".gitleaks.toml" })
        {
            File.Copy(Path.Combine(RepoLayout.Root, file), Path.Combine(_repo, file));
        }

        _toolsDir = Environment.GetEnvironmentVariable("GITLEAKS_TOOLS_DIR") ?? Path.Combine(RepoLayout.Root, ".prtool", "tools");
        Run("git", ["init", "--quiet", _repo], workingDirectory: _repo).AssertSuccess();
    }

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    private string Raw => Path.Combine(_repo, "fixtures", "raw");

    private string Snapshot => Path.Combine(Raw, "example-org", "example-repo", "7");

    private string AuthorVisible => Path.Combine(Snapshot, "author-visible");

    private string EvalOnly => Path.Combine(Snapshot, "eval-only");

    private static void RequireGitleaks(string toolsDir)
    {
        string pin = File.ReadAllText(Path.Combine(RepoLayout.Root, "eng", "gitleaks.pin"));
        string version = pin.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("GITLEAKS_VERSION=", StringComparison.Ordinal))["GITLEAKS_VERSION=".Length..].Trim('"', '\'');
        string binary = Path.Combine(toolsDir, "gitleaks", version, "gitleaks");
        if (!File.Exists(binary))
        {
            Assert.True(Environment.GetEnvironmentVariable("CI") != "true", $"gitleaks {version} must be installed in CI before the tests (eng/gitleaks.sh install).");
            Assert.Skip($"gitleaks {version} is not installed; run 'eng/gitleaks.sh install'.");
        }
    }

    private void PlantSnapshot(string authorVisibleText, string evalOnlyText)
    {
        _ = Directory.CreateDirectory(AuthorVisible);
        _ = Directory.CreateDirectory(EvalOnly);
        File.WriteAllText(Path.Combine(AuthorVisible, "config.txt"), authorVisibleText);
        File.WriteAllText(Path.Combine(EvalOnly, "reviews.json"), evalOnlyText);
    }

    private ProcessResult Scan(string directory)
    {
        RequireGitleaks(_toolsDir);
        return Run(
            "bash",
            [Path.Combine(_repo, "eng", "gitleaks.sh"), "snapshot", directory],
            _repo,
            new Dictionary<string, string> { ["GITLEAKS_TOOLS_DIR"] = _toolsDir, ["TMPDIR"] = _tmp });
    }

    private string TokenLine => $"token = \"{_canary}\"\n";

    private void AssertNoCanary(ProcessResult result)
    {
        foreach (string text in new[] { result.StandardOutput, result.StandardError })
        {
            Assert.DoesNotContain(_canary, text, StringComparison.Ordinal);
            Assert.DoesNotContain(_canary[..12], text, StringComparison.Ordinal);
            Assert.DoesNotContain(_canary[4..12], text, StringComparison.Ordinal);
            Assert.DoesNotContain("ghp_", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_canary_in_the_author_visible_partition_is_a_finding_and_no_part_of_it_is_printed_or_left_in_a_report_file()
    {
        PlantSnapshot(TokenLine, "[]\n");

        ProcessResult result = Scan(AuthorVisible);

        Assert.Equal(1, result.ExitCode);
        AssertNoCanary(result);

        // The finding names rule, line and the path relative to the scanned directory, nothing else.
        Assert.Contains("github-pat  line 1  config.txt", result.StandardError, StringComparison.Ordinal);
        Assert.All(
            result.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries),
            line => Assert.True(line.StartsWith("gitleaks.sh:", StringComparison.Ordinal) || line.StartsWith("  ", StringComparison.Ordinal), line));
        Assert.Empty(result.StandardOutput);

        // gitleaks's own stderr and stdout are discarded, and its report file is removed on exit:
        // the private TMPDIR holds nothing, and no file in the temporary repository except the planted one holds the canary.
        Assert.Empty(Directory.EnumerateFileSystemEntries(_tmp));
        string planted = Path.Combine(AuthorVisible, "config.txt");
        foreach (string file in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories).Where(f => f != planted && !f.Contains("/.git/", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain(_canary[4..], File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_clean_author_visible_partition_exits_0()
    {
        PlantSnapshot("nothing secret here\n", "[]\n");

        ProcessResult result = Scan(AuthorVisible);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("snapshot clean", result.StandardOutput, StringComparison.Ordinal);
        AssertNoCanary(result);
    }

    [Fact]
    public void Only_the_author_visible_partition_is_scanned_a_canary_in_eval_only_is_not_read()
    {
        PlantSnapshot("nothing secret here\n", TokenLine);

        ProcessResult result = Scan(AuthorVisible);

        Assert.Equal(0, result.ExitCode);
        AssertNoCanary(result);
    }

    [Fact]
    public void A_link_inside_the_partition_to_an_eval_only_file_is_not_followed()
    {
        PlantSnapshot("nothing secret here\n", TokenLine);
        File.CreateSymbolicLink(Path.Combine(AuthorVisible, "linked.json"), Path.Combine(EvalOnly, "reviews.json"));

        ProcessResult result = Scan(AuthorVisible);

        Assert.Equal(0, result.ExitCode);
        AssertNoCanary(result);
    }

    [Fact]
    public void The_raw_root_and_the_eval_only_directory_are_refused()
    {
        PlantSnapshot(TokenLine, TokenLine);

        foreach (string refused in new[] { Raw, EvalOnly, Snapshot, Path.Combine(_repo, "fixtures"), _repo })
        {
            ProcessResult result = Scan(refused);
            Assert.Equal(2, result.ExitCode);
            Assert.Contains("refused", result.StandardError, StringComparison.Ordinal);
            AssertNoCanary(result);
        }
    }

    [Fact]
    public void A_symbolic_link_to_the_raw_root_is_refused_by_its_canonical_path()
    {
        PlantSnapshot(TokenLine, TokenLine);
        string link = Path.Combine(_repo, "raw-link");
        Directory.CreateSymbolicLink(link, Raw);
        string linkNamedAuthorVisible = Path.Combine(_repo, "author-visible");
        Directory.CreateSymbolicLink(linkNamedAuthorVisible, Raw);
        string parentLink = Path.Combine(_repo, "snapshot-link");
        Directory.CreateSymbolicLink(parentLink, Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Snapshot)!)!)!);

        foreach (string refused in new[] { link, linkNamedAuthorVisible, parentLink, Path.Combine(link, "example-org", "example-repo", "7", "author-visible", "..", "eval-only") })
        {
            ProcessResult result = Scan(refused);
            Assert.Equal(2, result.ExitCode);
            Assert.Contains("refused", result.StandardError, StringComparison.Ordinal);
            AssertNoCanary(result);
        }
    }

    [Fact]
    public void A_link_named_author_visible_that_points_at_eval_only_is_refused()
    {
        PlantSnapshot("nothing secret here\n", TokenLine);
        string link = Path.Combine(_repo, "author-visible");
        Directory.CreateSymbolicLink(link, EvalOnly);

        ProcessResult result = Scan(link);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("eval-only", result.StandardError, StringComparison.Ordinal);
        AssertNoCanary(result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("--help")]
    public void A_missing_or_option_like_argument_is_refused(string argument)
    {
        ProcessResult result = Scan(argument);
        Assert.Equal(2, result.ExitCode);
    }

    private static ProcessResult Run(string fileName, IReadOnlyList<string> arguments, string? workingDirectory = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        var info = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? string.Empty,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
        {
            info.Environment[name] = value;
        }

        using Process process = Process.Start(info)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return new ProcessResult(process.ExitCode, output, error.Result);
    }

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
    {
        public void AssertSuccess() => Assert.True(ExitCode == 0, StandardError);
    }
}
