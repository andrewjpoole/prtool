using PrTooling.Cli.Configuration;

namespace PrTooling.Cli.Tests.Configuration;

/// <summary>
/// M0-plan WI-05 (e) file checks (threat model T-CR-8) plus Faramir's WI-00 advisories:
/// A1 parent directory mode, A3 case-insensitive fixtures/.prtool and resolved links,
/// A4 symlink and 0666 for the solution-root file as well as for --config.
/// </summary>
public sealed class ConfigFileCheckTests
{
    private const ConfigKeys Fetch = ConfigKeys.AllowedRepositories;

    private const UnixFileMode Mode0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode Mode0666 = Mode0600 | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
    private const UnixFileMode Mode0620 = Mode0600 | UnixFileMode.GroupWrite;
    private const UnixFileMode Mode0602 = Mode0600 | UnixFileMode.OtherWrite;

    [Theory]
    [InlineData("fixtures")]
    [InlineData(".prtool")]
    [InlineData("Fixtures")]
    [InlineData("FIXTURES")]
    [InlineData(".PRTOOL")]
    public void Config_under_a_fixtures_or_prtool_directory_is_refused(string directory)
    {
        using var tree = new ConfigTestTree();
        string path = tree.WriteFile(Path.Combine("snapshots", directory, "raw", "prtool.local.json"), ConfigTestTree.OnlyRepositories);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, path, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "refused: it is under a");
    }

    [Fact]
    public void A_solution_root_under_fixtures_is_refused()
    {
        // A benchmark checkout under fixtures/ that holds its own PrTooling.slnx cannot win.
        using var tree = new ConfigTestTree();
        string root = Path.Combine(tree.Root, "fixtures", "raw", "checkout");
        string start = ConfigTestTree.CreatePrivateDirectory(Path.Combine(root, "bin"));
        File.WriteAllText(Path.Combine(root, "PrTooling.slnx"), "<Solution />\n");
        tree.WriteFile(Path.Combine(root, "prtool.local.json"), ConfigTestTree.OnlyRepositories);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(start, null, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "refused: it is under a 'fixtures' directory");
    }

    [Fact]
    public void Config_reached_through_a_directory_link_into_fixtures_is_refused()
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string real = tree.WriteFile(Path.Combine("fixtures", "cfg", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        string link = Path.Combine(tree.Root, "innocent");
        Directory.CreateSymbolicLink(link, Path.GetDirectoryName(real)!);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() =>
            LocalConfigLoader.Load(tree.StartDirectory, Path.Combine(link, "prtool.local.json"), Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "refused: it is under a 'fixtures' directory");
    }

    [Fact]
    public void Config_reached_through_a_safe_directory_link_loads_from_its_real_path()
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string real = tree.WriteFile(Path.Combine("real", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        string link = Path.Combine(tree.Root, "linked");
        Directory.CreateSymbolicLink(link, Path.GetDirectoryName(real)!);

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, Path.Combine(link, "prtool.local.json"), Fetch);

        Assert.EndsWith(Path.Combine("real", "prtool.local.json"), config.Path, StringComparison.Ordinal);
        Assert.DoesNotContain("linked", config.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Config_that_is_a_symbolic_link_is_refused()
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string target = tree.WriteFile(Path.Combine("real", "target.json"), ConfigTestTree.OnlyRepositories);
        string link = Path.Combine(tree.Root, "real", "prtool.local.json");
        File.CreateSymbolicLink(link, target);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, link, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "symbolic link");
    }

    [Fact]
    public void Solution_root_file_that_is_a_symbolic_link_is_refused()
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string target = tree.WriteFile(Path.Combine("real", "target.json"), ConfigTestTree.OnlyRepositories);
        File.CreateSymbolicLink(tree.SolutionConfigPath, target);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "symbolic link");
    }

    [Fact]
    public void A_dangling_solution_root_link_is_refused_as_a_link()
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        File.CreateSymbolicLink(tree.SolutionConfigPath, Path.Combine(tree.Root, "does-not-exist.json"));

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "symbolic link");
    }

    [Fact]
    public void The_open_itself_refuses_a_symbolic_link_without_the_earlier_checks()
    {
        // Closes the check-then-open gap (Faramir A2): even if a link appears after the path
        // checks, the O_NOFOLLOW open fails instead of reading the link target.
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string target = tree.WriteFile(Path.Combine("real", "target.json"), ConfigTestTree.OnlyRepositories);
        string link = Path.Combine(tree.Root, "real", "prtool.local.json");
        File.CreateSymbolicLink(link, target);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => SecureConfigFile.Open(link).Dispose());

        LocalConfigLoaderTests.AssertActionable(ex, "refused: it is a symbolic link");
        using Microsoft.Win32.SafeHandles.SafeFileHandle handle = SecureConfigFile.Open(target);
        Assert.False(handle.IsInvalid);
    }

    [Theory]
    [InlineData("0666")]
    [InlineData("0620")]
    [InlineData("0602")]
    public void Config_writable_by_group_or_other_is_refused(string mode)
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string path = tree.WriteFile(Path.Combine("cfg", "prtool.local.json"), ConfigTestTree.OnlyRepositories, Mode(mode));

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, path, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "it is writable by group or other users");
    }

    [Theory]
    [InlineData("0666")]
    [InlineData("0620")]
    public void Solution_root_file_writable_by_group_or_other_is_refused(string mode)
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        tree.WriteFile(tree.SolutionConfigPath, ConfigTestTree.OnlyRepositories, Mode(mode));

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "it is writable by group or other users");
    }

    [Theory]
    [InlineData(UnixFileMode.GroupWrite)]
    [InlineData(UnixFileMode.OtherWrite)]
    [InlineData(UnixFileMode.OtherWrite | UnixFileMode.StickyBit)]
    public void A_parent_directory_writable_by_group_or_other_is_refused(UnixFileMode extra)
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string path = tree.WriteFile(Path.Combine("shared", "prtool.local.json"), ConfigTestTree.OnlyRepositories);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Path.GetDirectoryName(path)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | extra);
        }

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, path, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "its directory is writable by group or other users");
    }

    [Fact]
    public void A_0600_file_in_a_0700_directory_loads()
    {
        SkipOnWindows();
        using var tree = new ConfigTestTree();
        string path = tree.WriteFile(Path.Combine("cfg", "prtool.local.json"), ConfigTestTree.OnlyRepositories, Mode0600);

        Assert.Single(LocalConfigLoader.Load(tree.StartDirectory, path, Fetch).AllowedRepositories!);
    }

    [Fact]
    public void A_directory_named_like_the_file_is_refused()
    {
        using var tree = new ConfigTestTree();
        ConfigTestTree.CreatePrivateDirectory(tree.SolutionConfigPath);

        Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));
    }

    [Fact]
    public void An_unreadable_file_fails_closed()
    {
        SkipOnWindows();
        Assert.SkipWhen(Environment.UserName == "root", "root can read a 0000 file.");
        using var tree = new ConfigTestTree();
        string path = tree.WriteFile(Path.Combine("cfg", "prtool.local.json"), ConfigTestTree.OnlyRepositories, UnixFileMode.None);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, path, Fetch));

        LocalConfigLoaderTests.AssertActionable(ex, "cannot be opened");
    }

    private static UnixFileMode Mode(string octal) => octal switch
    {
        "0666" => Mode0666,
        "0620" => Mode0620,
        "0602" => Mode0602,
        _ => throw new ArgumentOutOfRangeException(nameof(octal)),
    };

    private static void SkipOnWindows() =>
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes and symbolic links; the Windows mode check is a recorded residual (T-CR-8).");
}
