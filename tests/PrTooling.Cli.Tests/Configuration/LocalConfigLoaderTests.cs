using System.Security.Cryptography;
using PrTooling.Cli.Configuration;

namespace PrTooling.Cli.Tests.Configuration;

/// <summary>
/// M0-plan WI-05 (e), loader level: content validation, key scoping, the positive path and the
/// location rule. File-check cases are in <see cref="ConfigFileCheckTests"/>; command-level
/// cases (exit code 2, no gh process) in <see cref="CheckCommandTests"/>.
/// </summary>
public sealed class LocalConfigLoaderTests
{
    private const ConfigKeys Fetch = ConfigKeys.AllowedRepositories;

    public static TheoryData<string, string> InvalidRepositoryFiles { get; } = new()
    {
        { """{ }""", "allowedRepositories: is missing" },
        { """{ "allowedRepositories": [] }""", "allowedRepositories: is empty" },
        { """{ "allowedRepositories": "example-org/example-repo" }""", "allowedRepositories: must be an array" },
        { """{ "allowedRepositories": [42] }""", "allowedRepositories: must be an array" },
        { """{ "allowedRepositories": [null] }""", "allowedRepositories: must be an array" },
        { """{ "allowedRepositories": ["example-org"] }""", "allowedRepositories: 'example-org' is not a valid owner/repo" },
        { """{ "allowedRepositories": ["example-org/example-repo/extra"] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": ["https://github.com/example-org/example-repo"] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": ["github.com/example-org/example-repo"] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": [" example-org/example-repo"] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": ["example-org/example-repo\n"] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": ["example-org/*"] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": ["example-org/.."] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": [""] }""", "is not a valid owner/repo" },
        { """{ "allowedRepositories": ["your-org/your-repo"] }""", "allowedRepositories: still holds the template placeholder 'your-org/your-repo'" },
        { """{ "allowedRepositories": ["example-org/example-repo", "Your-Org/Your-Repo"] }""", "template placeholder" },
    };

    public static TheoryData<string, string> InvalidFiles { get; } = new()
    {
        { "", "is not valid JSON" },
        { "{", "is not valid JSON" },
        { """{ "allowedRepositories": ["example-org/example-repo"], }""", "is not valid JSON" },
        { "{ // comment\n \"allowedRepositories\": [\"example-org/example-repo\"] }", "is not valid JSON" },
        { """[ "example-org/example-repo" ]""", "the file must hold one JSON object" },
        { """{ "allowedRepositories": ["example-org/example-repo"], "extra": true }""", "extra: unknown key" },
        { """{ "allowedRepositories": ["example-org/example-repo"], "AllowedRepositories": [] }""", "AllowedRepositories: unknown key" },
        { ConfigTestTree.LegacyWithLlm, "llm: is no longer supported: prtool has no LLM client of its own; remove the llm section" },
        { """{ "allowedRepositories": ["example-org/example-repo"], "llm": "gateway.example.net" }""", "llm: is no longer supported" },
        { """{ "llm": { } }""", "llm: is no longer supported" },
        { """{ "allowedRepositories": ["example-org/example-repo"], "allowedRepositories": ["example-org/other-repo"] }""", "allowedRepositories: appears more than once" },
    };

    [Theory]
    [MemberData(nameof(InvalidRepositoryFiles))]
    public void Invalid_allowedRepositories_fail_closed_naming_the_key(string json, string expected)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(json);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        AssertActionable(ex, expected);
    }

    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public void Malformed_files_and_unknown_or_duplicate_keys_fail(string json, string expected)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(json);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        AssertActionable(ex, expected);
    }

    [Fact]
    public void Duplicate_repositories_are_removed()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig("""{ "allowedRepositories": ["example-org/example-repo", "Example-Org/Example-Repo"] }""");

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch);

        Assert.Single(config.AllowedRepositories!);
    }

    [Fact]
    public void A_valid_file_loads_and_the_stderr_line_shows_path_sha256_and_values()
    {
        using var tree = new ConfigTestTree();
        string path = tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);
        string expectedSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch);
        string line = config.VisibilityLine();

        Assert.Equal(expectedSha, config.Sha256);
        Assert.EndsWith(Path.Combine("solution", "prtool.local.json"), config.Path, StringComparison.Ordinal);
        Assert.Equal(
            $"prtool: config {config.Path} sha256={expectedSha} allowedRepositories=[example-org/example-repo]",
            line);
        Assert.DoesNotContain('\n', line);
    }

    [Fact]
    public void A_utf8_bom_is_accepted_and_hashed_as_written()
    {
        using var tree = new ConfigTestTree();
        string path = tree.WriteSolutionConfig("﻿" + ConfigTestTree.OnlyRepositories);

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), config.Sha256);
    }

    [Fact]
    public void A_missing_solution_root_file_fails_closed_and_points_to_the_example()
    {
        using var tree = new ConfigTestTree();

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        AssertActionable(ex, "the file does not exist");
        Assert.Contains(tree.SolutionConfigPath, ex.Message, StringComparison.Ordinal);
        Assert.Contains("--config", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_config_file_fails_closed()
    {
        using var tree = new ConfigTestTree();
        string missing = Path.Combine(tree.Root, "elsewhere", "missing.json");

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, missing, Fetch));

        AssertActionable(ex, "the file does not exist");
    }

    [Fact]
    public void No_solution_root_above_the_start_directory_and_no_config_fails_closed_naming_config()
    {
        using var tree = new ConfigTestTree(withSolution: false);
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        AssertActionable(ex, "no PrTooling.slnx at or above the prtool binary");
        Assert.Contains("pass --config <path>", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Config_overrides_the_solution_root_file()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig("""{ "allowedRepositories": ["example-org/example-repo"] }""");
        string other = tree.WriteFile(Path.Combine("elsewhere", "prtool.json"), """{ "allowedRepositories": ["example-org/second-repo"] }""");

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, other, Fetch);

        Assert.Equal(["example-org/second-repo"], config.AllowedRepositories!.Select(r => r.ToString()));
    }

    [Fact]
    public void The_loader_takes_only_absolute_paths()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);

        Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, "prtool.local.json", Fetch));
        Assert.Throws<ArgumentException>(() => LocalConfigLoader.Load("relative/start", null, Fetch));
    }

    [Fact]
    public void A_file_larger_than_the_bound_is_refused()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig("""{ "allowedRepositories": ["example-org/example-repo"] }""" + new string(' ', 70 * 1024));

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        AssertActionable(ex, "larger than");
    }

    internal static void AssertActionable(LocalConfigException ex, string expected)
    {
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
        Assert.StartsWith("error: local configuration", ex.Message, StringComparison.Ordinal);
        Assert.EndsWith("See prtool.example.json for the format.", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', ex.Message);
        Assert.DoesNotContain('\r', ex.Message);
        Assert.Equal(2, LocalConfigException.ExitCode);
    }
}
