using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Validation;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests;

/// <summary><c>prtool files show</c>: touched files (both sides), cached context files, ranges, the cap, hints and sanitising. Never fetches.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class FilesShowCommandTests : IDisposable
{
    private const string PrHead = "2222222222222222222222222222222222222222";
    private const string OtherSha = "5555555555555555555555555555555555555555";
    private const string Touched = "src/Widgets/WidgetOptions.cs";

    private readonly ConfigTestTree _tree = new();
    private readonly string _bin;
    private readonly string _snapshot;

    public FilesShowCommandTests()
    {
        _bin = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "bin"));
        File.WriteAllText(Path.Combine(_bin, "gh"), string.Empty);
        _snapshot = Path.Combine(_tree.Root, "raw", "example-org", "example-repo", "42");
        CopyDirectory(Repo("fixtures/synthetic/viewer/fixtures/raw/example-org/example-repo/42"), _snapshot);
    }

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

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string directory in Directory.GetDirectories(from))
        {
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }

    private static string FileJson(string text) =>
        new JsonObject { ["type"] = "file", ["encoding"] = "base64", ["size"] = Encoding.UTF8.GetByteCount(text), ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)), ["sha"] = "abc" }.ToJsonString();

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(FakeProcessRunner? runner, params string[] args)
    {
        CliHost host = _tree.Host(runner ?? new FakeProcessRunner(), _tree.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, n => n == "PATH" ? _bin : null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
    }

    private Task<(int ExitCode, string Output, string Error)> Show(FakeProcessRunner? runner, params string[] rest) =>
        RunAsync(runner, ["files", "show", "--snapshot", _snapshot, .. rest]);

    /// <summary>Caches <paramref name="text"/> as a context file of the PR's repository through the real fetch path and a fake gh.</summary>
    private async Task Cache(string path, string text, params string[] repoArgs)
    {
        var gh = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.Exited, 0, FileJson(text), string.Empty));
        (int code, _, string error) = await RunAsync(gh, ["files", "fetch", "--snapshot", _snapshot, .. repoArgs, path]);
        Assert.True(code == 0, error);
    }

    private void AddBaseFile(string path, string text)
    {
        string relative = "author-visible/files/base/" + path;
        string full = Path.Combine(_snapshot, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        string manifestPath = Path.Combine(_snapshot, "manifest.json");
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        manifest["files"]!.AsArray().Add(new JsonObject
        {
            ["path"] = relative,
            ["partition"] = "author-visible",
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))),
        });
        File.WriteAllText(manifestPath, manifest.ToJsonString());
    }

    [Fact]
    public async Task A_touched_file_shows_with_right_aligned_line_numbers_on_the_head_side_by_default()
    {
        string expected = File.ReadAllText(Path.Combine(_snapshot, "author-visible", "files", "head", Touched));

        (int code, string output, string error) = await Show(null, "--path", Touched);

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, error);
        string[] rows = output.TrimEnd('\n').Split('\n');
        Assert.Equal(expected.TrimEnd('\n').Split('\n').Select((line, i) => $"{i + 1,4} | {line}"), rows);
        Assert.StartsWith("   1 | ", rows[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_base_side_of_a_touched_file_is_shown_and_a_missing_base_file_says_so()
    {
        AddBaseFile(Touched, "old one\nold two\n");

        (int code, string output, _) = await Show(null, "--path", Touched, "--side", "base");
        Assert.Equal(0, code);
        Assert.Equal("   1 | old one\n   2 | old two\n", output);

        (int missing, _, string error) = await Show(null, "--path", "src/Feature01/Handler01.cs", "--side", "base");
        Assert.Equal(1, missing);
        Assert.Contains("not available on the base side", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cached_context_file_of_the_PRs_repository_shows_without_repo_and_sha_and_with_them()
    {
        await Cache("lib/util.cs", "alpha\nbeta\ngamma\n");

        (int implicitCode, string implicitOut, _) = await Show(null, "--path", "lib/util.cs");
        (int explicitCode, string explicitOut, _) = await Show(null, "--path", "lib/util.cs", "--repo", "Example-Org/Example-Repo", "--sha", PrHead);

        Assert.Equal(0, implicitCode);
        Assert.Equal("   1 | alpha\n   2 | beta\n   3 | gamma\n", implicitOut);
        Assert.Equal(0, explicitCode);
        Assert.Equal(implicitOut, explicitOut);
    }

    [Fact]
    public async Task A_context_file_of_another_repository_needs_repo_and_sha_and_is_read_from_the_cache_only()
    {
        await Cache("lib/x.cs", "one\ntwo\n", "--repo", "other-org/other-repo", "--ref", OtherSha);
        var idle = new FakeProcessRunner();

        (int code, string output, _) = await Show(idle, "--path", "lib/x.cs", "--repo", "Other-Org/Other-Repo", "--sha", OtherSha, "--json");

        Assert.Equal(0, code);
        Assert.Empty(idle.Requests);
        JsonNode json = JsonNode.Parse(output)!;
        Assert.Equal("other-org/other-repo", json["repo"]!.GetValue<string>());
        Assert.Equal(OtherSha, json["sha"]!.GetValue<string>());
        Assert.Equal("head", json["side"]!.GetValue<string>());
        Assert.Equal(2, json["totalLines"]!.GetValue<int>());

        (int noSha, _, string noShaError) = await Show(null, "--path", "lib/x.cs", "--repo", "other-org/other-repo");
        Assert.Equal(2, noSha);
        Assert.Contains("needs --sha", noShaError, StringComparison.Ordinal);
        (int sideBase, _, _) = await Show(null, "--path", "lib/x.cs", "--repo", "other-org/other-repo", "--sha", OtherSha, "--side", "base");
        Assert.Equal(2, sideBase);
    }

    [Fact]
    public async Task An_uncached_file_exits_1_and_names_the_fetch_command_and_never_calls_gh()
    {
        var idle = new FakeProcessRunner();

        (int own, _, string ownError) = await Show(idle, "--path", "lib/none.cs");
        (int other, _, string otherError) = await Show(idle, "--path", "lib/none.cs", "--repo", "other-org/other-repo", "--sha", OtherSha);

        Assert.Equal(1, own);
        Assert.Contains("prtool files fetch --snapshot", ownError, StringComparison.Ordinal);
        Assert.Contains("lib/none.cs", ownError, StringComparison.Ordinal);
        Assert.Equal(1, other);
        Assert.Contains($"--repo other-org/other-repo --ref {OtherSha} lib/none.cs", otherError, StringComparison.Ordinal);
        Assert.Empty(idle.Requests);
    }

    [Fact]
    public async Task Eval_only_files_and_unsafe_paths_are_never_read()
    {
        (int evalCode, string evalOut, _) = await Show(null, "--path", "eval-only/pr-raw.json");
        (int dots, string dotsOut, _) = await Show(null, "--path", "../manifest.json");
        (int absolute, string absoluteOut, _) = await Show(null, "--path", "/etc/passwd");
        (int manifest, string manifestOut, _) = await Show(null, "--path", "manifest.json");

        Assert.Equal([1, 1, 1, 1], [evalCode, dots, absolute, manifest]);
        Assert.Equal(string.Empty, evalOut + dotsOut + absoluteOut + manifestOut);
    }

    [Fact]
    public async Task Lines_select_a_range_clamp_the_end_and_refuse_a_start_after_the_last_line()
    {
        await Cache("big.txt", string.Concat(Enumerable.Range(1, 10).Select(i => $"line{i}\n")));

        (_, string range, _) = await Show(null, "--path", "big.txt", "--lines", "3-5");
        (_, string single, _) = await Show(null, "--path", "big.txt", "--lines", "7");
        (_, string clamped, string clampedError) = await Show(null, "--path", "big.txt", "--lines", "9-99");
        (int past, string pastOut, string pastError) = await Show(null, "--path", "big.txt", "--lines", "11-12");

        Assert.Equal("   3 | line3\n   4 | line4\n   5 | line5\n", range);
        Assert.Equal("   7 | line7\n", single);
        Assert.Equal("   9 | line9\n  10 | line10\n", clamped);
        Assert.Equal(string.Empty, clampedError);
        Assert.Equal(2, past);
        Assert.Equal(string.Empty, pastOut);
        Assert.Contains("after the last line (10)", pastError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("5-3")]
    [InlineData("a-b")]
    [InlineData("-3")]
    [InlineData("3-")]
    [InlineData("1-2-3")]
    [InlineData("1,2")]
    [InlineData("99999999999")]
    public async Task A_malformed_lines_value_is_a_usage_error(string lines)
    {
        (int code, _, string error) = await Show(null, "--path", Touched, "--lines", lines);

        Assert.Equal(2, code);
        Assert.Contains("--lines", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_default_cap_is_400_lines_and_the_message_says_how_to_get_the_rest_and_max_lines_raises_it()
    {
        await Cache("long.txt", string.Concat(Enumerable.Range(1, 1000).Select(i => $"l{i}\n")));

        (int code, string output, _) = await Show(null, "--path", "long.txt");
        string[] rows = output.TrimEnd('\n').Split('\n');

        Assert.Equal(0, code);
        Assert.Equal(401, rows.Length);
        Assert.Equal("   1 | l1", rows[0]);
        Assert.Equal(" 400 | l400", rows[399]);
        Assert.Equal("[lines 401-1000 of 1000 not shown (400 lines per call, at most 2000): use --lines 401-800]", rows[400]);

        (_, string more, _) = await Show(null, "--path", "long.txt", "--lines", "401-800");
        Assert.DoesNotContain("not shown", more, StringComparison.Ordinal);
        Assert.StartsWith(" 401 | l401\n", more, StringComparison.Ordinal);

        (_, string tenOnly, _) = await Show(null, "--path", "long.txt", "--lines", "1-50", "--max-lines", "10");
        Assert.Contains("[lines 11-50 of 1000 not shown", tenOnly, StringComparison.Ordinal);

        (int all, string everything, _) = await Show(null, "--path", "long.txt", "--max-lines", "2000");
        Assert.Equal(0, all);
        Assert.DoesNotContain("not shown", everything, StringComparison.Ordinal);
        Assert.EndsWith("1000 | l1000\n", everything, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("2001")]
    [InlineData("-1")]
    [InlineData("x")]
    public async Task A_max_lines_outside_1_to_2000_is_a_usage_error(string value)
    {
        (int code, _, _) = await Show(null, "--path", Touched, "--max-lines", value);

        Assert.Equal(2, code);
    }

    [Fact]
    public async Task Json_gives_path_side_repo_sha_total_from_to_and_lines()
    {
        (int code, string output, _) = await Show(null, "--path", Touched, "--lines", "2-3", "--json");

        Assert.Equal(0, code);
        JsonNode json = JsonNode.Parse(output)!;
        Assert.Equal(Touched, json["path"]!.GetValue<string>());
        Assert.Equal("head", json["side"]!.GetValue<string>());
        Assert.Equal("example-org/example-repo", json["repo"]!.GetValue<string>());
        Assert.Equal(PrHead, json["sha"]!.GetValue<string>());
        Assert.Equal(6, json["totalLines"]!.GetValue<int>());
        Assert.Equal(2, json["from"]!.GetValue<int>());
        Assert.Equal(3, json["to"]!.GetValue<int>());
        JsonArray lines = json["lines"]!.AsArray();
        Assert.Equal([2, 3], lines.Select(l => l!["n"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Hostile_text_is_sanitised_but_keeps_its_line_structure()
    {
        string hostile = "a\u202Eb\u0007c\n\u2028d\u2029e\u0085f\n\u001b[31mred\r\nlast";
        await Cache("evil.txt", hostile);

        (int code, string output, _) = await Show(null, "--path", "evil.txt");
        (_, string json, _) = await Show(null, "--path", "evil.txt", "--json");

        Assert.Equal(0, code);
        Assert.Equal("   1 | a\uFFFDb\uFFFDc\n   2 | \uFFFDd\uFFFDe\uFFFDf\n   3 | \uFFFD[31mred\n   4 | last\n", output);
        foreach (char c in output)
        {
            Assert.True(c is '\n' || !char.IsControl(c), $"control character U+{(int)c:X4} in output");
        }

        Assert.DoesNotContain(JsonNode.Parse(json)!["lines"]!.AsArray(), l => l!["text"]!.GetValue<string>().Any(char.IsControl));
        Assert.Equal(4, JsonNode.Parse(json)!["totalLines"]!.GetValue<int>());
    }

    [Fact]
    public async Task Show_and_the_shared_file_text_helper_agree_on_lines_and_the_fetch_command()
    {
        string hostile = "a\u202Eb\u0007c\n\u2028d\u2029e\u0085f\n\u001b[31mred\r\nlast\n\n";
        await Cache("evil.txt", hostile);
        var file = Cli.Files.FileText.Of(Encoding.UTF8.GetBytes(hostile));

        (_, string json, _) = await Show(null, "--path", "evil.txt", "--json");
        (_, _, string error) = await Show(null, "--path", "lib/none.cs");
        (_, _, string otherError) = await Show(null, "--path", "lib/none.cs", "--repo", "other-org/other-repo", "--sha", OtherSha);

        JsonNode parsed = JsonNode.Parse(json)!;
        Assert.Equal(file.TotalLines, parsed["totalLines"]!.GetValue<int>());
        Assert.Equal(Enumerable.Range(1, file.TotalLines).Select(file.Line), parsed["lines"]!.AsArray().Select(l => l!["text"]!.GetValue<string>()));
        Assert.Contains(Cli.Files.FileText.FetchCommand(_snapshot, null, null, "lib/none.cs"), error, StringComparison.Ordinal);
        Assert.Contains(Cli.Files.FileText.FetchCommand(_snapshot, "other-org/other-repo", OtherSha, "lib/none.cs"), otherError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hostile_paths_are_echoed_sanitised_in_the_hint()
    {
        (int code, string output, string error) = await Show(null, "--path", "dir/\u202Eevil\nname.txt");

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, output);
        Assert.DoesNotContain('\u202E', error);
        Assert.Single(error.TrimEnd((char)10).Split((char)10));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("a", 1)]
    [InlineData("a\n", 1)]
    [InlineData("\n", 1)]
    [InlineData("\n\n", 2)]
    [InlineData("a\n\nb", 3)]
    [InlineData("a\r\nb\r\n", 2)]
    [InlineData("x\n\ny\n\n", 4)]
    public async Task Total_lines_equal_the_validators_line_count_for_every_ending(string text, int expected)
    {
        string name = $"count{expected}-{text.Length}-{(text.Length > 0 ? (int)text[^1] : 0)}.txt";
        await Cache(name, text);

        (int code, string json, string error) = await Show(null, "--path", name, "--json");

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, error);
        JsonNode node = JsonNode.Parse(json)!;
        long validatorCount = TextLines.Count(Encoding.UTF8.GetBytes(text));
        Assert.Equal(validatorCount, node["totalLines"]!.GetValue<long>());
        Assert.Equal(expected, validatorCount);
        Assert.Equal(expected, node["lines"]!.AsArray().Count);
        Assert.Equal(Enumerable.Range(1, expected), node["lines"]!.AsArray().Select(l => l!["n"]!.GetValue<int>()));
    }

    [Fact]
    public async Task An_empty_file_prints_a_note_and_a_range_on_it_is_not_an_error()
    {
        await Cache("empty.txt", string.Empty);

        (int code, string output, _) = await Show(null, "--path", "empty.txt");

        Assert.Equal(0, code);
        Assert.Equal("(the file is empty: 0 lines)\n", output);
    }

    [Fact]
    public async Task Usage_errors_exit_2()
    {
        Assert.Equal(2, (await RunAsync(null, "files", "show", "--path", Touched)).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "files", "show", "--snapshot", _snapshot)).ExitCode);
        Assert.Equal(2, (await Show(null, "--path", Touched, "--side", "both")).ExitCode);
        Assert.Equal(2, (await Show(null, "--path", Touched, "--sha", OtherSha)).ExitCode);
        Assert.Equal(2, (await Show(null, "--path", Touched, "--repo", "other-org/other-repo", "--sha", "main")).ExitCode);
        Assert.Equal(2, (await Show(null, "--path", Touched, "--repo", "not a repo", "--sha", OtherSha)).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "files", "show", "--snapshot", Path.Combine(_tree.Root, "nope"), "--path", Touched)).ExitCode);
        Assert.Equal(2, (await Show(null, "--path", Touched, "--bogus")).ExitCode);
    }
}
