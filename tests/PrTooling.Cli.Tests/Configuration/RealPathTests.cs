using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PrTooling.Cli.Configuration;

namespace PrTooling.Cli.Tests.Configuration;

/// <summary>
/// The fixtures/.prtool refusal runs on the real path read from the open handle, not only on the
/// spelling given (Faramir WI-15 B1; ADR-0001 §2.1; threat model T-CR-8), and on the given path
/// even when a link resolves somewhere safe (Elrond WI-16 W5-R3). Every tree is a private
/// temporary directory; nothing is created in the repository.
/// </summary>
public sealed class RealPathTests
{
    private const ConfigKeys Fetch = ConfigKeys.AllowedRepositories;

    // "fixtures" spelled with U+FB01 (LATIN SMALL LIGATURE FI) and with U+017F (LATIN SMALL LETTER
    // LONG S). APFS treats both as the same name as "fixtures"; an ordinal comparison does not.
    private const string LigatureFixtures = "ﬁxtures";
    private const string LongSFixtures = "fixtureſ";

    [Theory]
    [InlineData(LigatureFixtures)]
    [InlineData(LongSFixtures)]
    public async Task A_folded_spelling_of_fixtures_in_config_exits_2_and_starts_no_process(string spelling)
    {
        using var tree = new ConfigTestTree();
        string real = tree.WriteFile(Path.Combine("fixtures", "raw", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        string folded = Path.Combine(tree.Root, spelling, "raw", "prtool.local.json");
        SkipUnlessFoldingVolume(folded);
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, string stdout, string stderr) = await CheckCommandTests.RunAsync(tree, runner, "check", "--config", folded);

        AssertRefusedForFixtures(exitCode, stdout, stderr, runner);
        Assert.Contains(Path.Combine("fixtures", "raw", "prtool.local.json"), stderr, StringComparison.Ordinal);
        Assert.DoesNotContain(spelling, stderr, StringComparison.Ordinal);
        Assert.True(File.Exists(real));
    }

    [Theory]
    [InlineData(LigatureFixtures)]
    [InlineData(LongSFixtures)]
    public async Task A_directory_link_whose_target_folds_to_fixtures_exits_2_and_starts_no_process(string spelling)
    {
        using var tree = new ConfigTestTree();
        tree.WriteFile(Path.Combine("fixtures", "raw", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        string foldedTarget = Path.Combine(tree.Root, spelling, "raw");
        SkipUnlessFoldingVolume(foldedTarget);
        string link = Path.Combine(tree.Root, "innocent");
        Directory.CreateSymbolicLink(link, foldedTarget);
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, string stdout, string stderr) = await CheckCommandTests.RunAsync(
            tree, runner, "check", "--config", Path.Combine(link, "prtool.local.json"));

        AssertRefusedForFixtures(exitCode, stdout, stderr, runner);
    }

    [Fact]
    public async Task The_config_line_prints_the_real_spelling_from_the_handle()
    {
        // On a case-insensitive volume "safedir" opens "SafeDir"; the visibility line must show
        // the name the file really has, not the spelling typed.
        using var tree = new ConfigTestTree();
        string real = tree.WriteFile(Path.Combine("SafeDir", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        string typed = Path.Combine(tree.Root, "safedir", "prtool.local.json");
        Assert.SkipUnless(OperatingSystem.IsMacOS() && File.Exists(typed), "Needs a case-insensitive macOS volume.");
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, _, string stderr) = await CheckCommandTests.RunAsync(tree, runner, "check", "--config", typed);

        Assert.Equal(0, exitCode);
        string configLine = CheckCommandTests.Lines(stderr)[0];
        Assert.StartsWith("prtool: config ", configLine, StringComparison.Ordinal);
        Assert.Contains(Path.Combine("SafeDir", "prtool.local.json"), configLine, StringComparison.Ordinal);
        Assert.DoesNotContain("safedir", configLine, StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine("SafeDir", "prtool.local.json"), LocalConfigLoader.Load(tree.StartDirectory, typed, Fetch).Path, StringComparison.Ordinal);
        Assert.True(File.Exists(real));
    }

    [Fact]
    public void The_real_path_check_refuses_an_open_file_under_fixtures_on_its_own()
    {
        // Calls the handle check directly, so it is exercised on every OS (Linux: /proc/self/fd;
        // macOS: F_GETPATH; Windows: GetFinalPathNameByHandle) without the earlier spelling checks.
        using var tree = new ConfigTestTree();
        string path = tree.WriteFile(Path.Combine("fixtures", "raw", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        using SafeFileHandle handle = File.OpenHandle(path);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => SecureConfigFile.RealPath(handle, path));

        LocalConfigLoaderTests.AssertActionable(ex, "refused: it is under a 'fixtures' directory");
    }

    [Fact]
    public void The_real_path_of_a_safe_open_file_is_its_full_path()
    {
        using var tree = new ConfigTestTree();
        string path = tree.WriteFile(Path.Combine("cfg", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        using SafeFileHandle handle = File.OpenHandle(path);

        string real = SecureConfigFile.RealPath(handle, path);

        Assert.True(Path.IsPathFullyQualified(real), real);
        Assert.EndsWith(Path.Combine("cfg", "prtool.local.json"), real, StringComparison.Ordinal);
        Assert.Equal(File.ReadAllText(path), File.ReadAllText(real));
    }

    [Fact]
    public void A_handle_with_no_readable_path_is_refused()
    {
        // A pipe has no filesystem path: F_GETPATH fails, /proc/self/fd reads "pipe:[n]", and
        // GetFinalPathNameByHandle fails. The check must fail closed, not fall back to the spelling.
        using var pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        using var handle = new SafeFileHandle(pipe.SafePipeHandle.DangerousGetHandle(), ownsHandle: false);
        string opened = Path.Combine(Path.GetTempPath(), "prtool.local.json");

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => SecureConfigFile.RealPath(handle, opened));

        LocalConfigLoaderTests.AssertActionable(ex, "refused: its real path cannot be read from the open file");
    }

    [Fact]
    public async Task A_windows_short_name_for_prtool_exits_2_and_starts_no_process()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "8.3 short names exist only on Windows.");
        using var tree = new ConfigTestTree();
        string real = tree.WriteFile(Path.Combine(".prtool", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        string shortDirectory = ShortName(Path.GetDirectoryName(real)!);
        Assert.SkipWhen(
            string.Equals(Path.GetFileName(shortDirectory), ".prtool", StringComparison.OrdinalIgnoreCase),
            "8.3 short names are disabled on this volume.");
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, string stdout, string stderr) = await CheckCommandTests.RunAsync(
            tree, runner, "check", "--config", Path.Combine(shortDirectory, "prtool.local.json"));

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains("refused: it is under a '.prtool' directory", stderr, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Theory]
    [InlineData("fixtures")]
    [InlineData(".prtool")]
    public async Task A_link_named_fixtures_or_prtool_to_a_safe_directory_is_refused(string name)
    {
        // W5-R3: the resolved and real paths are both safe here, so only the check on the given
        // path can refuse it (ADR-0001 §2.1: given and link-resolved path).
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating a symbolic link needs extra rights on Windows.");
        using var tree = new ConfigTestTree();
        string real = tree.WriteFile(Path.Combine("safe", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        string link = Path.Combine(tree.Root, name);
        Directory.CreateSymbolicLink(link, Path.GetDirectoryName(real)!);
        string viaLink = Path.Combine(link, "prtool.local.json");
        var runner = FakeProcessRunner.HealthyGh();

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, viaLink, Fetch));
        (int exitCode, string stdout, string stderr) = await CheckCommandTests.RunAsync(tree, runner, "check", "--config", viaLink);

        LocalConfigLoaderTests.AssertActionable(ex, $"refused: it is under a '{name}' directory");
        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains($"refused: it is under a '{name}' directory", stderr, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);

        // Control: the same file through a neutral link name loads.
        string neutral = Path.Combine(tree.Root, "neutral");
        Directory.CreateSymbolicLink(neutral, Path.GetDirectoryName(real)!);
        Assert.Single(LocalConfigLoader.Load(tree.StartDirectory, Path.Combine(neutral, "prtool.local.json"), Fetch).AllowedRepositories!);
    }

    private static void AssertRefusedForFixtures(int exitCode, string stdout, string stderr, FakeProcessRunner runner)
    {
        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, stdout);
        string line = Assert.Single(CheckCommandTests.Lines(stderr));
        Assert.StartsWith("error: ", line, StringComparison.Ordinal);
        Assert.Contains("refused: it is under a 'fixtures' directory", line, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    private static void SkipUnlessFoldingVolume(string foldedPath) =>
        Assert.SkipUnless(
            OperatingSystem.IsMacOS() && Path.Exists(foldedPath),
            "Needs macOS on a volume that folds Unicode names (APFS case-insensitive).");

    private static string ShortName(string path)
    {
        char[] buffer = new char[1024];
        uint length = NativeMethods.GetShortPathName(path, buffer, (uint)buffer.Length);
        Assert.SkipWhen(length == 0 || length >= buffer.Length, "GetShortPathName failed.");
        return new string(buffer, 0, (int)length);
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint GetShortPathName(string longPath, [Out] char[] shortPath, uint bufferLength);
    }
}
