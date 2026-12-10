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
    private const ConfigKeys LlmPing = ConfigKeys.LlmAllowedHosts;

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

    public static TheoryData<string, string> InvalidHostFiles { get; } = new()
    {
        { """{ "allowedRepositories": ["example-org/example-repo"] }""", "llm.allowedHosts: is missing" },
        { """{ "llm": { } }""", "llm.allowedHosts: is missing" },
        { """{ "llm": { "allowedHosts": [] } }""", "llm.allowedHosts: is empty" },
        { """{ "llm": { "allowedHosts": "gateway.example.net" } }""", "llm.allowedHosts: must be an array" },
        { """{ "llm": { "allowedHosts": ["https://gateway.example.net"] } }""", "llm.allowedHosts: 'https://gateway.example.net' is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["gateway.example.net/v1"] } }""", "llm.allowedHosts: 'gateway.example.net/v1' is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["gateway.example.net:443"] } }""", "llm.allowedHosts: 'gateway.example.net:443' is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["gateway .example.net"] } }""", "llm.allowedHosts: 'gateway .example.net' is not a bare hostname" },
        { """{ "llm": { "allowedHosts": [" gateway.example.net"] } }""", "is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["gateway.example.net\t"] } }""", "is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["user@gateway.example.net"] } }""", "is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["*.example.net"] } }""", "is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["gateway.example.net."] } }""", "is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["-gateway.example.net"] } }""", "is not a bare hostname" },
        { """{ "llm": { "allowedHosts": [""] } }""", "is not a bare hostname" },
        { """{ "llm": { "allowedHosts": ["llm-gateway.example.com"] } }""", "llm.allowedHosts: still holds the template placeholder 'llm-gateway.example.com'" },
        { """{ "llm": { "allowedHosts": ["LLM-Gateway.Example.Com"] } }""", "template placeholder" },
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
        { """{ "allowedRepositories": ["example-org/example-repo"], "llm": { "allowedHosts": ["gateway.example.net"], "model": "x" } }""", "llm.model: unknown key" },
        { """{ "allowedRepositories": ["example-org/example-repo"], "llm": "gateway.example.net" }""", "llm: must be an object" },
        { """{ "allowedRepositories": ["example-org/example-repo"], "allowedRepositories": ["example-org/other-repo"] }""", "allowedRepositories: appears more than once" },
        { """{ "allowedRepositories": ["example-org/example-repo"], "llm": { "allowedHosts": ["a.example.net"], "allowedHosts": ["b.example.net"] } }""", "llm.allowedHosts: appears more than once" },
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
    [MemberData(nameof(InvalidHostFiles))]
    public void Invalid_llm_allowedHosts_fail_closed_naming_the_key(string json, string expected)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(json);

        LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, LlmPing));

        AssertActionable(ex, expected);
        Assert.Contains("llm.allowedHosts", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public void Malformed_files_and_unknown_or_duplicate_keys_fail_for_every_key_set(string json, string expected)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(json);

        foreach (ConfigKeys keys in new[] { Fetch, LlmPing, Fetch | LlmPing })
        {
            LocalConfigException ex = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, keys));
            AssertActionable(ex, expected);
        }
    }

    [Fact]
    public void A_file_with_only_allowedRepositories_loads_for_fetch_and_fails_for_llm_ping()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);

        LocalConfig fetch = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch);
        LocalConfigException ping = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, LlmPing));

        Assert.Equal([ConfigTestTree.ValidRepository], fetch.AllowedRepositories!.Select(r => r.ToString()));
        Assert.Null(fetch.LlmAllowedHosts);
        AssertActionable(ping, "llm.allowedHosts: is missing");
    }

    [Fact]
    public void A_file_with_only_llm_allowedHosts_loads_for_llm_ping_and_fails_for_fetch()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyHosts);

        LocalConfig ping = LocalConfigLoader.Load(tree.StartDirectory, null, LlmPing);
        LocalConfigException fetch = Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, Fetch));

        Assert.Equal([ConfigTestTree.ValidHost], ping.LlmAllowedHosts);
        Assert.Null(ping.AllowedRepositories);
        AssertActionable(fetch, "allowedRepositories: is missing");
    }

    [Fact]
    public void A_command_does_not_validate_a_key_it_does_not_use()
    {
        // "A command checks only the keys it needs": a placeholder host does not stop fetch.
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig("""{ "allowedRepositories": ["example-org/example-repo"], "llm": { "allowedHosts": ["llm-gateway.example.com"] } }""");

        LocalConfig fetch = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch);

        Assert.Single(fetch.AllowedRepositories!);
        Assert.Throws<LocalConfigException>(() => LocalConfigLoader.Load(tree.StartDirectory, null, LlmPing));
    }

    [Fact]
    public void A_valid_file_loads_and_the_stderr_line_shows_path_sha256_and_values()
    {
        using var tree = new ConfigTestTree();
        string path = tree.WriteSolutionConfig(ConfigTestTree.ValidBoth);
        string expectedSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch | LlmPing);
        string line = config.VisibilityLine();

        Assert.Equal(expectedSha, config.Sha256);
        Assert.EndsWith(Path.Combine("solution", "prtool.local.json"), config.Path, StringComparison.Ordinal);
        Assert.Equal(
            $"prtool: config {config.Path} sha256={expectedSha} allowedRepositories=[example-org/example-repo] llm.allowedHosts=[gateway.example.net]",
            line);
        Assert.DoesNotContain('\n', line);
    }

    [Fact]
    public void The_stderr_line_shows_only_the_keys_the_command_uses()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.ValidBoth);

        string fetch = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch).VisibilityLine();
        string ping = LocalConfigLoader.Load(tree.StartDirectory, null, LlmPing).VisibilityLine();

        Assert.Contains("allowedRepositories=[example-org/example-repo]", fetch, StringComparison.Ordinal);
        Assert.DoesNotContain("allowedHosts", fetch, StringComparison.Ordinal);
        Assert.Contains("llm.allowedHosts=[gateway.example.net]", ping, StringComparison.Ordinal);
        Assert.DoesNotContain("allowedRepositories", ping, StringComparison.Ordinal);
    }

    [Fact]
    public void Hosts_are_lower_cased_and_duplicates_removed()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig("""{ "allowedRepositories": ["example-org/example-repo", "Example-Org/Example-Repo"], "llm": { "allowedHosts": ["Gateway.Example.NET", "gateway.example.net"] } }""");

        LocalConfig config = LocalConfigLoader.Load(tree.StartDirectory, null, Fetch | LlmPing);

        Assert.Single(config.AllowedRepositories!);
        Assert.Equal(["gateway.example.net"], config.LlmAllowedHosts);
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
        tree.WriteSolutionConfig(ConfigTestTree.ValidBoth);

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
