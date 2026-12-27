using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Validation;

namespace PrTooling.Cli.Tests;

/// <summary>
/// Hostile input to <c>prtool files show</c>: line numbering parity with the validator, range and cap edges, sanitising, paths
/// that must never be readable, a tampered cache and the repo/sha combinations. It must never start a process.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class FilesShowAdversarialTests : IDisposable
{
    private const string Touched = "src/Widgets/WidgetOptions.cs";
    private readonly AuthoringCliFixture _f = new();

    public void Dispose() => _f.Dispose();

    private Task<(int ExitCode, string Output, string Error)> Show(FakeProcessRunner? runner, params string[] rest) =>
        _f.RunAsync(runner, ["files", "show", "--snapshot", _f.Snapshot, .. rest]);

    private async Task<JsonNode> ShowJson(string path, params string[] more)
    {
        (int code, string output, string error) = await Show(null, ["--path", path, "--json", .. more]);
        Assert.True(code == 0, error);
        return JsonNode.Parse(output)!;
    }

    [Theory]
    [InlineData("a\nb\nc\n", 3)]
    [InlineData("a\nb\nc", 3)]
    [InlineData("a\r\nb\r\nc\r\n", 3)]
    [InlineData("a\r\nb\r\nc", 3)]
    [InlineData("\n\n\n", 3)]
    [InlineData("a\n\n\nb\n", 4)]
    [InlineData("a\rb\rc", 1)]
    [InlineData("a\rb\nc\r", 2)]
    [InlineData("a\u2028b\u2029c\u0085d", 1)]
    [InlineData("\uFEFFa\nb\n", 2)]
    [InlineData("\n", 1)]
    [InlineData("x", 1)]
    [InlineData("", 0)]
    public async Task Line_numbering_is_the_validators_for_every_line_ending_including_a_bom_and_exotic_breaks(string text, int expected)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        _f.PutSnapshotFile("head", Touched, bytes);

        JsonNode json = await ShowJson(Touched);

        Assert.Equal(expected, TextLines.Count(bytes));
        Assert.Equal(expected, json["totalLines"]!.GetValue<int>());
        Assert.Equal(Enumerable.Range(1, expected), json["lines"]!.AsArray().Select(l => l!["n"]!.GetValue<int>()));
        Assert.Equal(expected == 0 ? 0 : 1, json["from"]!.GetValue<int>() == 1 && expected > 0 ? 1 : 0);
    }

    [Fact]
    public async Task A_lone_cr_or_exotic_break_never_starts_a_new_numbered_row_in_text_output()
    {
        _f.PutSnapshotFile("head", Touched, Encoding.UTF8.GetBytes("a\rb\u2028c\u0085d\nlast"));

        (int code, string output, _) = await Show(null, "--path", Touched);

        Assert.Equal(0, code);
        Assert.Equal("   1 | a\uFFFDb\uFFFDc\uFFFDd\n   2 | last\n", output);
    }

    [Fact]
    public async Task A_crlf_file_loses_only_the_final_cr_of_each_row_and_a_row_of_only_cr_is_empty()
    {
        _f.PutSnapshotFile("head", Touched, Encoding.UTF8.GetBytes("one\r\n\r\nthree\r\n"));

        JsonNode json = await ShowJson(Touched);

        Assert.Equal(["one", string.Empty, "three"], json["lines"]!.AsArray().Select(l => l!["text"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("1-1", 1, 1)]
    [InlineData("1", 1, 1)]
    [InlineData("5-5", 5, 5)]
    [InlineData("10", 10, 10)]
    [InlineData("10-10", 10, 10)]
    [InlineData("10-999999999", 10, 10)]
    [InlineData("1-999999999", 1, 10)]
    public async Task Lines_edges_select_the_expected_rows(string lines, int from, int to)
    {
        await _f.Cache("ten.txt", string.Concat(Enumerable.Range(1, 10).Select(i => $"r{i}\n")));

        JsonNode json = await ShowJson("ten.txt", "--lines", lines);

        Assert.Equal((from, to), (json["from"]!.GetValue<int>(), json["to"]!.GetValue<int>()));
        Assert.Equal(to - from + 1, json["lines"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0-5")]
    [InlineData("5-4")]
    [InlineData("01")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("1\n")]
    [InlineData("1000000000")]
    [InlineData("\uFF11")]
    [InlineData("1e2")]
    [InlineData("0x1")]
    [InlineData("")]
    public async Task Lines_that_are_not_a_plain_positive_range_are_usage_errors(string lines)
    {
        (int code, string output, string error) = await Show(null, "--path", Touched, "--lines", lines);

        Assert.Equal(2, code);
        Assert.Equal(string.Empty, output);
        Assert.Contains("--lines", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_start_past_the_end_is_exit_2_with_the_real_last_line_and_nothing_on_stdout()
    {
        await _f.Cache("three.txt", "a\nb\nc");

        (int past, string output, string error) = await Show(null, "--path", "three.txt", "--lines", "4");
        (int huge, _, string hugeError) = await Show(null, "--path", "three.txt", "--lines", "999999999-999999999");
        (int last, string lastOut, _) = await Show(null, "--path", "three.txt", "--lines", "3");

        Assert.Equal((2, string.Empty), (past, output));
        Assert.Contains("after the last line (3)", error, StringComparison.Ordinal);
        Assert.Equal(2, huge);
        Assert.Contains("after the last line (3)", hugeError, StringComparison.Ordinal);
        Assert.Equal((0, "   3 | c\n"), (last, lastOut));
    }

    [Theory]
    [InlineData("1", 3, "[lines 2-3 of 3 not shown (1 lines per call, at most 2000): use --lines 2-2]")]
    [InlineData("2", 3, "[lines 3-3 of 3 not shown (2 lines per call, at most 2000): use --lines 3-3]")]
    [InlineData("3", 3, null)]
    [InlineData("2000", 3, null)]
    public async Task Max_lines_edges_and_the_truncation_message_is_exact(string max, int total, string? message)
    {
        await _f.Cache("t.txt", string.Concat(Enumerable.Range(1, total).Select(i => $"r{i}\n")));

        (int code, string output, _) = await Show(null, "--path", "t.txt", "--max-lines", max);

        Assert.Equal(0, code);
        string[] rows = output.TrimEnd('\n').Split('\n');
        Assert.Equal(message is null ? total : int.Parse(max, System.Globalization.CultureInfo.InvariantCulture) + 1, rows.Length);
        Assert.Equal(message, message is null ? null : rows[^1]);
    }

    [Fact]
    public async Task A_2500_line_file_at_max_lines_2000_says_exactly_what_remains_and_following_the_hint_reaches_the_end()
    {
        await _f.Cache("long.txt", string.Concat(Enumerable.Range(1, 2500).Select(i => $"r{i}\n")));

        (_, string output, _) = await Show(null, "--path", "long.txt", "--max-lines", "2000");
        string[] rows = output.TrimEnd('\n').Split('\n');

        Assert.Equal(2001, rows.Length);
        Assert.Equal("[lines 2001-2500 of 2500 not shown (2000 lines per call, at most 2000): use --lines 2001-2500]", rows[^1]);
        (_, string rest, _) = await Show(null, "--path", "long.txt", "--lines", "2001-2500", "--max-lines", "2000");
        Assert.DoesNotContain("not shown", rest, StringComparison.Ordinal);
        Assert.EndsWith("2500 | r2500\n", rest, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_range_cut_by_max_lines_reports_the_remaining_part_of_the_requested_range_only()
    {
        await _f.Cache("r.txt", string.Concat(Enumerable.Range(1, 100).Select(i => $"r{i}\n")));

        (_, string output, _) = await Show(null, "--path", "r.txt", "--lines", "10-60", "--max-lines", "20");

        Assert.Contains("[lines 30-60 of 100 not shown (20 lines per call, at most 2000): use --lines 30-49]", output, StringComparison.Ordinal);
        Assert.StartsWith("  10 | r10\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_output_is_the_text_output_in_data_form_and_is_one_line_of_valid_json_for_hostile_content()
    {
        _f.PutSnapshotFile("head", Touched, Encoding.UTF8.GetBytes("q\"uote\\back\u001b[31m\ttab\n\u202Ebidi\u0000nul\n"));

        (_, string text, _) = await Show(null, "--path", Touched);
        (_, string json, _) = await Show(null, "--path", Touched, "--json");

        Assert.Single(json.TrimEnd('\n').Split('\n'));
        JsonNode node = JsonNode.Parse(json)!;
        string[] rows = text.TrimEnd('\n').Split('\n');
        string[] fromJson = [.. node["lines"]!.AsArray().Select(l => $"{l!["n"]!.GetValue<int>(),4} | {l["text"]!.GetValue<string>()}")];
        Assert.Equal(rows, fromJson);
        Assert.DoesNotContain(text + json, c => c is '\u001b' or '\u0000' or '\u202E');
        Assert.Equal("q\"uote\\back\uFFFD[31m\ttab", node["lines"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_one_megabyte_file_and_a_one_megabyte_line_are_numbered_and_capped_without_failure()
    {
        string many = string.Concat(Enumerable.Repeat("0123456789abcdef\n", 64 * 1024));
        _f.PutSnapshotFile("head", Touched, Encoding.UTF8.GetBytes(many));
        JsonNode json = await ShowJson(Touched);
        Assert.Equal(64 * 1024, json["totalLines"]!.GetValue<int>());
        Assert.Equal(400, json["lines"]!.AsArray().Count);

        _f.PutSnapshotFile("head", Touched, Encoding.UTF8.GetBytes(new string('x', 1024 * 1024) + "\nnext\n"));
        (int code, string output, _) = await Show(null, "--path", Touched, "--lines", "2");
        Assert.Equal((0, "   2 | next\n"), (code, output));
    }

    [Fact]
    public async Task Invalid_utf8_in_a_touched_file_keeps_the_line_structure_and_never_throws()
    {
        _f.PutSnapshotFile("head", Touched, [.. "a"u8, 0xFF, 0xFE, (byte)'\n', 0xC3, (byte)'\n', .. "z"u8]);

        JsonNode json = await ShowJson(Touched);

        Assert.Equal(3, json["totalLines"]!.GetValue<int>());
        Assert.Equal(3, json["lines"]!.AsArray().Count);
        Assert.Equal("z", json["lines"]![2]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_side_base_of_a_file_the_PR_added_and_the_side_head_of_a_file_it_deleted_are_not_available()
    {
        _f.PutSnapshotFile("base", "gone/deleted.cs", "old\n"u8.ToArray());

        (int added, string addedOut, string addedError) = await Show(null, "--path", "src/Feature01/Handler01.cs", "--side", "base");
        (int deleted, string deletedOut, string deletedError) = await Show(null, "--path", "gone/deleted.cs");
        (int deletedBase, string deletedBaseOut, _) = await Show(null, "--path", "gone/deleted.cs", "--side", "base");

        Assert.Equal((1, 1, 0), (added, deleted, deletedBase));
        Assert.Equal(string.Empty, addedOut + deletedOut);
        Assert.Contains("not available on the base side", addedError, StringComparison.Ordinal);
        Assert.Contains("not available on the head side", deletedError, StringComparison.Ordinal);
        Assert.Equal("   1 | old\n", deletedBaseOut);
    }

    [Theory]
    [InlineData("eval-only/pr-raw.json")]
    [InlineData("eval-only/../eval-only/pr-raw.json")]
    [InlineData("EVAL-ONLY/pr-raw.json")]
    [InlineData("./eval-only/pr-raw.json")]
    [InlineData("../eval-only/pr-raw.json")]
    [InlineData("%2e%2e/eval-only/pr-raw.json")]
    [InlineData("..%2feval-only%2fpr-raw.json")]
    [InlineData("src/../../eval-only/pr-raw.json")]
    [InlineData("author-visible/pr.json")]
    [InlineData("author-visible/diff.patch")]
    [InlineData("author-visible/files/head/src/Widgets/WidgetOptions.cs")]
    [InlineData("manifest.json")]
    [InlineData("/eval-only/pr-raw.json")]
    [InlineData("\\eval-only\\pr-raw.json")]
    [InlineData("context/index.json")]
    [InlineData("eval-only")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a\u0000b")]
    public async Task Paths_outside_the_author_visible_set_are_never_readable_and_the_error_has_no_file_content(string path)
    {
        var idle = new FakeProcessRunner();

        (int code, string output, string error) = await Show(idle, "--path", path);
        (int sideBase, string baseOut, _) = await Show(idle, "--path", path, "--side", "base");
        (int other, string otherOut, _) = await Show(idle, "--path", path, "--repo", "other-org/other-repo", "--sha", AuthoringCliFixture.OtherSha);

        Assert.All(new[] { code, sideBase, other }, c => Assert.True(c is 1 or 2));
        Assert.Equal(string.Empty, output + baseOut + otherOut);
        Assert.DoesNotContain("\"number\"", error, StringComparison.Ordinal);
        Assert.Empty(idle.Requests);
    }

    [Fact]
    public async Task A_symlink_planted_in_the_author_visible_tree_or_the_cache_is_never_followed_to_eval_only_data()
    {
        string head = Path.Combine(_f.Snapshot, "author-visible", "files", "head");
        string evalOnly = Path.Combine(_f.Snapshot, "eval-only", "pr-raw.json");
        File.CreateSymbolicLink(Path.Combine(head, "planted.json"), evalOnly);
        Directory.CreateSymbolicLink(Path.Combine(head, "planteddir"), Path.Combine(_f.Snapshot, "eval-only"));
        string marker = File.ReadAllText(evalOnly)[..Math.Min(40, File.ReadAllText(evalOnly).Length)].Trim();

        (int file, string fileOut, string fileError) = await Show(null, "--path", "planted.json");
        (int dir, string dirOut, string dirError) = await Show(null, "--path", "planteddir/pr-raw.json");

        Assert.All(new[] { file, dir }, c => Assert.NotEqual(0, c));
        Assert.Equal(string.Empty, fileOut + dirOut);
        Assert.DoesNotContain(marker, fileError + dirError, StringComparison.Ordinal);

        await _f.Cache("lib/c.cs", "ok\n");
        string cached = Directory.GetFiles(Path.Combine(_f.Snapshot, "context"), "c.cs", SearchOption.AllDirectories).Single();
        File.Delete(cached);
        File.CreateSymbolicLink(cached, evalOnly);
        (int cacheCode, string cacheOut, string cacheError) = await Show(null, "--path", "lib/c.cs");
        Assert.NotEqual(0, cacheCode);
        Assert.Equal(string.Empty, cacheOut);
        Assert.DoesNotContain(marker, cacheError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tampered_cached_file_or_index_is_a_clean_error_without_the_tampered_text()
    {
        await _f.Cache("lib/c.cs", "genuine\n");
        string cached = Directory.GetFiles(Path.Combine(_f.Snapshot, "context"), "c.cs", SearchOption.AllDirectories).Single();
        File.SetUnixFileMode(cached, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(cached, "TAMPERED-TEXT\n");

        (int code, string output, string error) = await Show(null, "--path", "lib/c.cs");

        Assert.Equal(2, code);
        Assert.Equal(string.Empty, output);
        Assert.DoesNotContain("TAMPERED-TEXT", error, StringComparison.Ordinal);
        Assert.Single(error.TrimEnd('\n').Split('\n'));

        string index = Path.Combine(_f.Snapshot, "context", "index.json");
        File.SetUnixFileMode(index, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(index, "{ not json TAMPERED-INDEX");
        (int indexCode, string indexOut, string indexError) = await Show(null, "--path", "lib/c.cs");
        Assert.Equal((2, string.Empty), (indexCode, indexOut));
        Assert.DoesNotContain("TAMPERED-INDEX", indexError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Repo_and_sha_combinations()
    {
        await _f.Cache("lib/c.cs", "one\n");
        await _f.Cache("lib/o.cs", "other\n", "--repo", "other-org/other-repo", "--ref", AuthoringCliFixture.OtherSha);
        string head = AuthoringCliFixture.PrHead;

        (int same, string sameOut, _) = await Show(null, "--path", "lib/c.cs", "--repo", "example-org/example-repo");
        (int sameSha, string sameShaOut, _) = await Show(null, "--path", "lib/c.cs", "--repo", "EXAMPLE-ORG/Example-Repo", "--sha", head);
        (int otherSha, _, string otherShaError) = await Show(null, "--path", "lib/c.cs", "--repo", "example-org/example-repo", "--sha", AuthoringCliFixture.OtherSha);
        (int shaOnly, _, _) = await Show(null, "--path", "lib/c.cs", "--sha", head);
        (int upper, _, string upperError) = await Show(null, "--path", "lib/c.cs", "--repo", "example-org/example-repo", "--sha", new string((char)65, 40));
        (int shortSha, _, _) = await Show(null, "--path", "lib/c.cs", "--repo", "example-org/example-repo", "--sha", head[..39]);
        (int otherOk, string otherOkOut, _) = await Show(null, "--path", "lib/o.cs", "--repo", "OTHER-org/other-REPO", "--sha", AuthoringCliFixture.OtherSha);
        (int otherWrongSha, _, _) = await Show(null, "--path", "lib/o.cs", "--repo", "other-org/other-repo", "--sha", head);
        (int otherNoSha, _, string otherNoShaError) = await Show(null, "--path", "lib/o.cs", "--repo", "other-org/other-repo");

        Assert.Equal((0, "   1 | one\n", 0, "   1 | one\n"), (same, sameOut, sameSha, sameShaOut));
        Assert.Equal(1, otherSha);
        Assert.Contains("prtool files fetch", otherShaError, StringComparison.Ordinal);
        Assert.Equal(2, shaOnly);
        Assert.Equal(2, upper);
        Assert.Contains("--sha", upperError, StringComparison.Ordinal);
        Assert.Equal(2, shortSha);
        Assert.Equal((0, "   1 | other\n"), (otherOk, otherOkOut));
        Assert.Equal(1, otherWrongSha);
        Assert.Equal(2, otherNoSha);
        Assert.Contains("needs --sha", otherNoShaError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_context_file_is_not_shown_for_the_base_side_even_in_the_PRs_own_repository()
    {
        await _f.Cache("lib/c.cs", "one\n");

        (int code, string output, _) = await Show(null, "--path", "lib/c.cs", "--side", "base");

        Assert.Equal(1, code);
        Assert.Equal(string.Empty, output);
    }

    [Fact]
    public async Task Hostile_text_in_any_argument_is_sanitised_in_every_error_and_never_forges_a_line()
    {
        string evil = "x\u001b[31mRED\u202E\nforged: line";

        (_, _, string pathError) = await Show(null, "--path", evil);
        (_, _, string repoError) = await Show(null, "--path", "a", "--repo", "o/r", "--sha", AuthoringCliFixture.OtherSha + "\n" + evil);
        (_, _, string linesError) = await Show(null, "--path", Touched, "--lines", evil);
        (_, _, string sideError) = await Show(null, "--path", Touched, "--side", evil);
        (_, _, string repoNameError) = await Show(null, "--path", "a", "--repo", evil, "--sha", AuthoringCliFixture.OtherSha);

        foreach (string error in new[] { pathError, repoError, linesError, sideError, repoNameError })
        {
            Assert.DoesNotContain(error, c => c is '\u001b' or '\u202E');
            Assert.DoesNotContain("\nforged: line", error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Showing_never_starts_a_process_even_for_misses()
    {
        var idle = new FakeProcessRunner();

        await Show(idle, "--path", Touched);
        await Show(idle, "--path", "lib/none.cs");
        await Show(idle, "--path", "lib/none.cs", "--repo", "other-org/other-repo", "--sha", AuthoringCliFixture.OtherSha);

        Assert.Empty(idle.Requests);
    }

    [Fact]
    public async Task The_files_fetch_note_names_the_exact_command_with_the_resolved_ref_sanitised_and_is_absent_for_the_PRs_own_repository()
    {
        var gh = new FakeProcessRunner(_ => new PrTooling.GitHub.Processes.ProcessResult(PrTooling.GitHub.Processes.ProcessOutcome.Exited, 0, AuthoringCliFixture.FileJson("a\n"), string.Empty));

        (int own, _, string ownError) = await _f.RunAsync(gh, "files", "fetch", "--snapshot", _f.Snapshot, "lib/own.cs");
        (int other, string otherOut, string otherError) = await _f.RunAsync(gh, "files", "fetch", "--snapshot", _f.Snapshot, "--repo", "Other-Org/Other-Repo", "--ref", AuthoringCliFixture.OtherSha, "lib/x.cs", "lib/y\u001b[31m.cs");

        Assert.True(own == 0, ownError);
        Assert.DoesNotContain("to repeat exactly", ownError, StringComparison.Ordinal);
        Assert.True(other == 1, otherError);
        string note = otherError.Split('\n').Single(l => l.StartsWith("note: to repeat exactly", StringComparison.Ordinal));
        Assert.Contains($"--ref {AuthoringCliFixture.OtherSha}", note, StringComparison.Ordinal);
        Assert.Contains($"--snapshot {_f.Snapshot}", note, StringComparison.Ordinal);
        Assert.Contains("lib/x.cs", note, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', otherError);
        Assert.Contains("source:", otherOut, StringComparison.Ordinal);
    }
}
