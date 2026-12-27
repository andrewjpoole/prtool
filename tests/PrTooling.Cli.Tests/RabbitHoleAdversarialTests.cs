using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests;

/// <summary>
/// Hostile input to <c>prtool rabbit-hole add|remove|list</c>: spec files, bounds of the schema, source normalisation, the
/// never-overwrite rule, chained edits, the context-file hint and the tab-separated list. Every refusal must write nothing and
/// must not quote the hostile text back.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class RabbitHoleAdversarialTests : IDisposable
{
    private readonly AuthoringCliFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static string Anchor(string path = "src/Widgets/WidgetOptions.cs", int start = 1, int end = 2) =>
        $$"""{"path":"{{path}}","side":"head","startLine":{{start}},"endLine":{{end}} }""";

    private static string Tour(string id, string steps) => $$"""{"id":"{{id}}","title":"T","steps":{{(steps == "[]" ? "[" + Step() + "]" : steps)}} }""";

    private static string Step(int? depth = null, string? note = null) =>
        "{\"anchor\":" + Anchor() + (depth is null ? string.Empty : $",\"depth\":{depth}") + (note is null ? string.Empty : $",\"note\":\"{note}\"") + "}";

    private async Task AssertRefusedWritingNothing(string specJson, int expectedExit, string forbiddenInOutput = "\u0001never")
    {
        (int code, string output, string error) = await _f.RunAsync(null, _f.Add(_f.Spec(specJson)));

        Assert.Equal(expectedExit, code);
        Assert.Empty(_f.Written());
        Assert.DoesNotContain(forbiddenInOutput, output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}],"ZZtop":1}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"a","side":"head","ZZtop":1}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"a","side":"head"},"ZZtop":1}]}""")]
    [InlineData("""{"id":"x1","title":"T","origin":{"path":"a","side":"head","ZZtop":1},"steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"a","side":"head","startLine":1,"endLine":1,"source":{"owner":"o","repo":"r","sha":"5555555555555555555555555555555555555555","ZZtop":1}}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"commentId":"cm1","ZZtop":1}]}""")]
    public async Task An_unknown_key_at_any_level_is_refused_without_quoting_it(string spec)
    {
        await AssertRefusedWritingNothing(spec, 1, "ZZtop");
    }

    [Theory]
    [InlineData("""{"id":"x1","id":"x2","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}],"steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"a","path":"b","side":"head"}}]}""")]
    public async Task A_duplicate_key_is_never_accepted_and_writes_nothing(string spec)
    {
        (int code, string output, _) = await _f.RunAsync(null, _f.Add(_f.Spec(spec)));

        Assert.NotEqual(0, code);
        Assert.Empty(_f.Written());
        Assert.Equal(string.Empty, output);
    }

    [Theory]
    [InlineData("""{"id":1,"title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    [InlineData("""{"id":"x1","title":null,"steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":{}}""")]
    [InlineData("""{"id":"x1","title":"T","steps":null}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[null]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":["a"]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"},"depth":"1"}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"},"depth":0.5}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"},"depth":-1}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"},"depth":99999999999999999999}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"},"note":5}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":"1","endLine":2}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"HEAD"}}]}""")]
    [InlineData("""{"id":"x1","title":"T","steps":[{"anchor":"src/Widgets/WidgetOptions.cs"}]}""")]
    [InlineData("""{"id":"x1","title":"T","summary":7,"steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    [InlineData("""{"id":"x1","title":"T","origin":"x","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    // origin:null is read as absent (benign): not listed.
    // [InlineData("""{"id":"x1","title":"T","origin":null,"steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")]
    public async Task A_wrong_type_is_refused_and_writes_nothing(string spec)
    {
        await AssertRefusedWritingNothing(spec, 1);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"depth":1}""")]
    [InlineData("""{"commentId":"cm1","groupId":"g0"}""")]
    [InlineData("""{"commentId":"cm1","anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}""")]
    [InlineData("""{"groupId":"g0","anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}""")]
    [InlineData("""{"commentId":"cm1","groupId":"g0","anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}""")]
    public async Task A_step_with_zero_or_two_or_three_variants_is_refused(string step)
    {
        await AssertRefusedWritingNothing(Tour("x1", "[" + step + "]"), 1);
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("A", true)]
    [InlineData("a-_9", true)]
    [InlineData("1a", false)]
    [InlineData("-a", false)]
    [InlineData("_a", false)]
    [InlineData("a b", false)]
    [InlineData("a/b", false)]
    [InlineData("a.b", false)]
    [InlineData("", false)]
    [InlineData("a\\n", false)]
    [InlineData("\u00e9a", false)]
    [InlineData("a\\u0000", false)]
    public async Task Id_pattern_edges(string id, bool ok)
    {
        (int code, _, _) = await _f.RunAsync(null, _f.Add(_f.Spec($$"""{"id":"{{id}}","title":"T","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"} } ]}""")));

        Assert.Equal(ok ? 0 : 1, code);
        Assert.Equal(ok ? 1 : 0, _f.Written().Length);
    }

    [Fact]
    public async Task An_id_of_64_characters_is_accepted_and_65_refused()
    {
        string sixtyFour = "a" + new string('b', 63);

        Assert.Equal(0, (await _f.RunAsync(null, _f.Add(_f.Spec(Tour(sixtyFour, "[]"))))).ExitCode);
        Assert.Equal(1, (await _f.RunAsync(null, _f.Add(_f.Spec(Tour(sixtyFour + "b", "[]"))))).ExitCode);
    }

    [Theory]
    [InlineData(4000, true)]
    [InlineData(4001, false)]
    public async Task A_step_note_of_4000_characters_is_accepted_and_4001_refused(int length, bool ok)
    {
        (int code, string output, string error) = await _f.RunAsync(null, _f.Add(_f.Spec(Tour("n1", "[" + Step(note: new string('n', length)) + "]"))));

        Assert.Equal(ok ? 0 : 1, code);
        Assert.Equal(ok ? 1 : 0, _f.Written().Length);
        Assert.DoesNotContain("nnnnnnnnnn", output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4000, true)]
    [InlineData(4001, false)]
    public async Task A_summary_of_4000_characters_is_accepted_and_4001_refused(int length, bool ok)
    {
        string spec = $$"""{"id":"s1","title":"T","summary":"{{new string('s', length)}}","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"} } ]}""";

        Assert.Equal(ok ? 0 : 1, (await _f.RunAsync(null, _f.Add(_f.Spec(spec)))).ExitCode);
    }

    [Fact]
    public async Task An_empty_note_and_an_empty_title_are_refused()
    {
        await AssertRefusedWritingNothing(Tour("e1", "[" + Step(note: string.Empty) + "]"), 1);
        await AssertRefusedWritingNothing("""{"id":"e2","title":"","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""", 1);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(31, true)]
    [InlineData(32, true)]
    [InlineData(33, false)]
    public async Task A_trail_dived_one_level_at_a_time_is_valid_to_depth_32_and_refused_at_33(int deepest, bool ok)
    {
        string steps = "[" + string.Join(',', Enumerable.Range(0, deepest + 1).Select(d => Step(depth: d))) + "]";

        (int code, string output, _) = await _f.RunAsync(null, _f.Add(_f.Spec(Tour("d1", steps))));

        Assert.Equal(ok ? 0 : 1, code);
        if (!ok)
        {
            Assert.Contains("/tours/1/steps/33", output, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,0,1", true)]
    [InlineData("0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,31,32", true)]
    [InlineData("0,1,2,0,2", false)]
    [InlineData("0,2", false)]
    [InlineData("1", false)]
    [InlineData("0,1,32", false)]
    public async Task The_stack_rule_holds_at_the_edges_of_the_range(string depths, bool ok)
    {
        string steps = "[" + string.Join(',', depths.Split(',').Select(d => Step(depth: int.Parse(d, System.Globalization.CultureInfo.InvariantCulture)))) + "]";

        (int code, string output, _) = await _f.RunAsync(null, _f.Add(_f.Spec(Tour("d2", steps))));

        Assert.Equal(ok ? 0 : 1, code);
        if (!ok)
        {
            Assert.Contains("INV-TOUR-2", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_trail_of_1500_steps_is_handled_and_the_spec_size_cap_is_exact()
    {
        string many = Tour("big", "[" + string.Join(',', Enumerable.Repeat(Step(), 1500)) + "]");
        (int manyCode, _, string manyError) = await _f.RunAsync(null, _f.Add(_f.Spec(many)));
        Assert.True(manyCode == 0, manyError);

        const int cap = 256 * 1024;
        string valid = Tour("cap", "[]");
        byte[] atCap = Encoding.UTF8.GetBytes(valid + new string(' ', cap - valid.Length));
        byte[] over = Encoding.UTF8.GetBytes(valid + new string(' ', cap - valid.Length + 1));
        Assert.Equal(cap, atCap.Length);

        (int okCode, _, string okError) = await _f.RunAsync(null, _f.Add(_f.SpecBytes(atCap)));
        (int overCode, _, string overError) = await _f.RunAsync(null, _f.Add(_f.SpecBytes(over), "--out", Path.Combine(_f.WorkDirectory, "other.json")));

        Assert.True(okCode == 0, okError);
        Assert.Equal(2, overCode);
        Assert.Contains("size cap", overError, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_f.WorkDirectory, "other.json")));
    }

    [Fact]
    public async Task A_deeply_nested_spec_is_a_clean_error_not_a_crash()
    {
        string nested = string.Concat(Enumerable.Repeat("[", 5000)) + string.Concat(Enumerable.Repeat("]", 5000));

        (int code, _, string error) = await _f.RunAsync(null, _f.Add(_f.Spec($$"""{"id":"deep","title":"T","steps":{{nested}} }""")));

        Assert.True(code is 1 or 2, error);
        Assert.Empty(_f.Written());
    }

    [Fact]
    public async Task A_spec_that_is_a_directory_or_missing_is_a_usage_error()
    {
        string directory = Path.Combine(_f.WorkDirectory, "tourdir");
        Directory.CreateDirectory(directory);

        Assert.Equal(2, (await _f.RunAsync(null, _f.Add(directory))).ExitCode);
        Assert.Equal(2, (await _f.RunAsync(null, _f.Add(Path.Combine(_f.WorkDirectory, "tournone.json")))).ExitCode);
        string link = Path.Combine(_f.WorkDirectory, "tourlinkdir");
        Directory.CreateSymbolicLink(link, directory);
        Assert.Equal(2, (await _f.RunAsync(null, _f.Add(link))).ExitCode);
        Assert.Empty(_f.Written());
    }

    [Fact]
    public async Task A_spec_reached_through_a_symlink_is_read_like_the_file_it_names_and_a_dangling_link_is_a_usage_error()
    {
        string real = _f.Spec(Tour("viaLink", "[]"));
        string link = Path.Combine(_f.WorkDirectory, "tourlink.json");
        File.CreateSymbolicLink(link, real);
        string dangling = Path.Combine(_f.WorkDirectory, "tourdangling.json");
        File.CreateSymbolicLink(dangling, Path.Combine(_f.WorkDirectory, "tournowhere.json"));

        (int viaLink, _, _) = await _f.RunAsync(null, _f.Add(link));
        (int viaDangling, _, _) = await _f.RunAsync(null, _f.Add(dangling));

        Assert.Equal(0, viaLink);
        Assert.Equal(2, viaDangling);
    }

    [Theory]
    [InlineData("bom")]
    [InlineData("invalid-utf8")]
    [InlineData("trailing-garbage")]
    [InlineData("trailing-second-object")]
    [InlineData("empty")]
    [InlineData("lone-surrogate-escape")]
    public async Task Encoding_and_framing_hostility_never_produces_a_story(string kind)
    {
        string good = Tour("enc", "[]");
        byte[] bytes = kind switch
        {
            "bom" => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(good)],
            "invalid-utf8" => [.. Encoding.UTF8.GetBytes("""{"id":"enc","title":"T"""), 0xFF, 0xFE, .. Encoding.UTF8.GetBytes("\"}")],
            "trailing-garbage" => Encoding.UTF8.GetBytes(good + " xyz"),
            "trailing-second-object" => Encoding.UTF8.GetBytes(good + good),
            "empty" => [],
            _ => Encoding.UTF8.GetBytes("{\"id\":\"enc\",\"title\":\"\\ud800\",\"steps\":[{\"anchor\":{\"path\":\"src/Widgets/WidgetOptions.cs\",\"side\":\"head\"}}]}"),
        };

        (int code, string output, string error) = await _f.RunAsync(null, _f.Add(_f.SpecBytes(bytes)));

        Assert.NotEqual(0, code);
        Assert.Empty(_f.Written());
        Assert.DoesNotContain("\u00FF", output + error, StringComparison.Ordinal);
        Assert.DoesNotContain("xyz", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fifo_spec_does_not_hang_the_command()
    {
        string fifo = Path.Combine(_f.WorkDirectory, "tourfifo.json");
        using (var mk = Process.Start(new ProcessStartInfo("mkfifo", fifo) { UseShellExecute = false })!)
        {
            await mk.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        Task<(int ExitCode, string Output, string Error)> run = Task.Run(() => _f.RunAsync(null, _f.Add(fifo)));
        Task finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        if (finished != run)
        {
            // Unblock the reader so the test process does not leak a thread, then report the hang.
            await using (var unblock = new FileStream(fifo, FileMode.Open, FileAccess.Write))
            {
                unblock.Write("{}"u8);
            }

            await run;
        }

        Assert.True(finished == run, "the command blocked reading a FIFO spec");
        Assert.Equal(2, (await run).ExitCode);
    }

    [Fact]
    public async Task Source_owner_and_repo_are_normalised_to_lower_case_and_an_upper_case_or_wrongly_sized_sha_is_refused()
    {
        string Src(string owner, string repo, string sha) =>
            Tour("src", $$"""[{"anchor":{"path":"lib/x.cs","side":"head","startLine":1,"endLine":1,"source":{"owner":"{{owner}}","repo":"{{repo}}","sha":"{{sha}}"} } }]""");
        await _f.Cache("lib/x.cs", "one\ntwo\n", "--repo", "other-org/other-repo", "--ref", AuthoringCliFixture.OtherSha);
        FakeProcessRunner gh = AuthoringCliFixture.Gh(new());

        (int mixed, string written, string error) = await _f.RunAsync(gh, _f.Add(_f.Spec(Src("Other-ORG", "OTHER-repo", AuthoringCliFixture.OtherSha))));
        Assert.True(mixed == 0, error);
        JsonNode source = JsonNode.Parse(File.ReadAllText(written.Trim()))!["tours"]![1]!["steps"]![0]!["anchor"]!["source"]!;
        Assert.Equal(("other-org", "other-repo", AuthoringCliFixture.OtherSha), (source["owner"]!.GetValue<string>(), source["repo"]!.GetValue<string>(), source["sha"]!.GetValue<string>()));

        string upper = AuthoringCliFixture.OtherSha.Replace('5', 'A');
        foreach (string sha in new[] { upper, "555555", AuthoringCliFixture.OtherSha + "5", string.Empty })
        {
            (int code, _, _) = await _f.RunAsync(gh, _f.Add(_f.Spec(Src("other-org", "other-repo", sha)), "--out", Path.Combine(_f.WorkDirectory, "bad.json")));
            Assert.Equal(1, code);
            Assert.False(File.Exists(Path.Combine(_f.WorkDirectory, "bad.json")));
        }

        // An owner or repo that is not a valid name is refused as well.
        (int badOwner, _, _) = await _f.RunAsync(gh, _f.Add(_f.Spec(Src("-bad", "other-repo", AuthoringCliFixture.OtherSha)), "--out", Path.Combine(_f.WorkDirectory, "bad.json")));
        Assert.Equal(1, badOwner);
    }

    [Fact]
    public async Task Normalisation_is_idempotent_a_second_edit_changes_no_source_byte()
    {
        await _f.Cache("lib/x.cs", "one\ntwo\n", "--repo", "other-org/other-repo", "--ref", AuthoringCliFixture.OtherSha);
        string spec = Tour("idem", $$"""[{"anchor":{"path":"lib/x.cs","side":"head","startLine":1,"endLine":2,"source":{"owner":"Other-Org","repo":"Other-Repo","sha":"{{AuthoringCliFixture.OtherSha}}"} } }]""");
        (_, string first, _) = await _f.RunAsync(null, _f.Add(_f.Spec(spec)));

        (int code, string second, _) = await _f.RunAsync(null, "rabbit-hole", "remove", "--story", first.Trim(), "--snapshot", _f.Snapshot, "--id", "nonexistent");
        Assert.Equal(1, code);
        Assert.Equal(string.Empty, second);

        // A no-op edit chain: add a trivial tour, remove it again; the earlier tour's bytes must be identical.
        (_, string withTrivial, _) = await _f.RunAsync(null, "rabbit-hole", "add", "--story", first.Trim(), "--snapshot", _f.Snapshot, "--spec", _f.Spec(Tour("triv", "[]")));
        (_, string back, _) = await _f.RunAsync(null, "rabbit-hole", "remove", "--story", withTrivial.Trim(), "--snapshot", _f.Snapshot, "--id", "triv");
        Assert.Equal(File.ReadAllText(first.Trim()), File.ReadAllText(back.Trim()));
    }

    [Fact]
    public async Task The_schema_version_is_raised_only_when_a_tour_is_added_never_lowered_and_stays_1_2_after_the_last_tour_is_removed()
    {
        (_, string removedOnly, _) = await _f.RunAsync(null, "rabbit-hole", "remove", "--story", _f.Story, "--snapshot", _f.Snapshot, "--id", "t1");
        Assert.Equal("1.1", JsonNode.Parse(File.ReadAllText(removedOnly.Trim()))!["schemaVersion"]!.GetValue<string>());

        (_, string added, _) = await _f.RunAsync(null, _f.Add(_f.Spec(Tour("a1", "[]"))));
        Assert.Equal("1.2", JsonNode.Parse(File.ReadAllText(added.Trim()))!["schemaVersion"]!.GetValue<string>());

        (_, string noTours, _) = await _f.RunAsync(null, "rabbit-hole", "remove", "--story", added.Trim(), "--snapshot", _f.Snapshot, "--id", "a1");
        (_, string none, _) = await _f.RunAsync(null, "rabbit-hole", "remove", "--story", noTours.Trim(), "--snapshot", _f.Snapshot, "--id", "t1");
        JsonNode last = JsonNode.Parse(File.ReadAllText(none.Trim()))!;
        Assert.Equal("1.2", last["schemaVersion"]!.GetValue<string>());
        Assert.Empty(last["tours"]!.AsArray());
        (int valid, _, _) = await _f.RunAsync(null, "validate", "--story", none.Trim(), "--snapshot", _f.Snapshot);
        Assert.Equal(0, valid);
    }

    [Fact]
    public async Task An_edit_never_writes_in_place_never_follows_a_symlinked_out_and_a_refusal_writes_nothing()
    {
        string before = File.ReadAllText(_f.Story);
        string victim = Path.Combine(_f.WorkDirectory, "victim.json");
        File.WriteAllText(victim, "keep");
        string link = Path.Combine(_f.WorkDirectory, "link.json");
        File.CreateSymbolicLink(link, victim);
        string dangling = Path.Combine(_f.WorkDirectory, "dangling.json");
        File.CreateSymbolicLink(dangling, Path.Combine(_f.WorkDirectory, "nowhere.json"));

        string spec = _f.Spec(Tour("w1", "[]"));
        Assert.Equal(2, (await _f.RunAsync(null, _f.Add(spec, "--out", _f.Story))).ExitCode);
        Assert.Equal(2, (await _f.RunAsync(null, _f.Add(spec, "--out", link))).ExitCode);
        Assert.Equal(2, (await _f.RunAsync(null, _f.Add(spec, "--out", dangling))).ExitCode);
        Assert.Equal(2, (await _f.RunAsync(null, _f.Add(spec, "--out", _f.WorkDirectory))).ExitCode);

        Assert.Equal(before, File.ReadAllText(_f.Story));
        Assert.Equal("keep", File.ReadAllText(victim));
        Assert.False(File.Exists(Path.Combine(_f.WorkDirectory, "nowhere.json")));
        Assert.All(_f.Written(), w => Assert.Contains(w, new[] { victim, link, dangling }));
    }

    [Fact]
    public async Task Chained_add_add_remove_stays_valid_keeps_the_other_tours_byte_for_byte_and_the_input_is_untouched()
    {
        string before = File.ReadAllText(_f.Story);
        (int a, string one, string e1) = await _f.RunAsync(null, _f.Add(_f.Spec(Tour("ca", "[" + Step(0) + "]"))));
        (int b, string two, string e2) = await _f.RunAsync(null, "rabbit-hole", "add", "--story", one.Trim(), "--snapshot", _f.Snapshot, "--spec", _f.Spec(Tour("cb", "[" + Step(0) + "," + Step(1) + "]")));
        (int c, string three, string e3) = await _f.RunAsync(null, "rabbit-hole", "remove", "--story", two.Trim(), "--snapshot", _f.Snapshot, "--id", "ca");
        Assert.True((a, b, c) == (0, 0, 0), e1 + e2 + e3);

        JsonNode doc = JsonNode.Parse(File.ReadAllText(three.Trim()))!;
        Assert.Equal(["t1", "cb"], doc["tours"]!.AsArray().Select(t => t!["id"]!.GetValue<string>()));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before)!["tours"]![0], doc["tours"]![0]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before)!["changes"], doc["changes"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before)!["groups"], doc["groups"]));
        Assert.Equal(before, File.ReadAllText(_f.Story));
        Assert.Equal(0, (await _f.RunAsync(null, "validate", "--story", three.Trim(), "--snapshot", _f.Snapshot)).ExitCode);
        Assert.Equal(0, (await _f.RunAsync(null, "coverage", "--story", three.Trim(), "--snapshot", _f.Snapshot)).ExitCode);

        // The same id cannot be added twice, even across the chain.
        Assert.Equal(1, (await _f.RunAsync(null, "rabbit-hole", "add", "--story", three.Trim(), "--snapshot", _f.Snapshot, "--spec", _f.Spec(Tour("cb", "[]")))).ExitCode);
    }

    [Fact]
    public async Task A_tour_with_a_bad_group_origin_or_misplaced_source_is_refused_by_the_validator()
    {
        const string Sha = AuthoringCliFixture.OtherSha;
        (int group, string groupOut, _) = await _f.RunAsync(null, _f.Add(_f.Spec("""{"id":"bg","title":"T","groupId":"nope","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""")));
        (int origin, string originOut, _) = await _f.RunAsync(null, _f.Add(_f.Spec($$"""{"id":"bo","title":"T","origin":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":1,"endLine":9999},"steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"} } ]}""")));
        (int unknownGroupStep, string stepOut, _) = await _f.RunAsync(null, _f.Add(_f.Spec("""{"id":"bs","title":"T","steps":[{"groupId":"nope"},{"commentId":"nope"}]}""")));
        (int notInDiff, string notInDiffOut, _) = await _f.RunAsync(null, _f.Add(_f.Spec($$"""{"id":"bd","title":"T","origin":{"path":"lib/never.cs","side":"head","startLine":1,"endLine":1,"source":{"owner":"o","repo":"r","sha":"{{Sha}}"} },"steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"} } ]}""")));

        Assert.Equal([1, 1, 1, 1], [group, origin, unknownGroupStep, notInDiff]);
        Assert.Contains("INV-TOUR-3 /tours/1/groupId", groupOut, StringComparison.Ordinal);
        Assert.Contains("INV-TOUR-4 /tours/1/origin", originOut, StringComparison.Ordinal);
        Assert.Contains("INV-TOUR-1 /tours/1/steps/0", stepOut, StringComparison.Ordinal);
        Assert.Contains("INV-TOUR-1 /tours/1/steps/1", stepOut, StringComparison.Ordinal);
        Assert.Contains("INV-TOUR-4", notInDiffOut, StringComparison.Ordinal);
        Assert.Empty(_f.Written());
    }

    [Fact]
    public async Task A_source_on_a_change_anchor_is_refused_with_anc_4_through_story_edit_and_nothing_is_written()
    {
        // story edit cannot put a source on a change anchor; prove the validator guards a hand-edited input story instead.
        JsonNode story = JsonNode.Parse(File.ReadAllText(_f.Story))!;
        story["changes"]![0]!["anchor"]!["source"] = new JsonObject { ["owner"] = "o", ["repo"] = "r", ["sha"] = AuthoringCliFixture.OtherSha };
        story["schemaVersion"] = "1.2";
        string tampered = Path.Combine(_f.Root, "tampered.json");
        File.WriteAllText(tampered, story.ToJsonString());

        (int code, string output, string error) = await _f.RunAsync(null, "rabbit-hole", "add", "--story", tampered, "--snapshot", _f.Snapshot, "--spec", _f.Spec(Tour("z", "[]")));

        Assert.Equal(1, code);
        Assert.Contains("INV-ANC-4 /changes/0/anchor/source", output, StringComparison.Ordinal);
        Assert.Contains("the input story is not valid", error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_f.Root, "tampered.edit-*"));
    }

    [Fact]
    public async Task A_trail_in_a_context_file_passes_only_after_fetch_and_the_hint_fires_only_for_tour_violations_and_cannot_be_forged()
    {
        const string Ctx = "src/Widgets/IWidgetStore.cs";
        string spec = _f.Spec($$"""{"id":"cx","title":"T","steps":[{"anchor":{{Anchor(Ctx, 1, 2)}} }]}""");
        var idle = new FakeProcessRunner();

        (int before, _, string beforeError) = await _f.RunAsync(idle, _f.Add(spec));
        Assert.Equal(1, before);
        Assert.Equal(1, beforeError.Split("fetch the file first:").Length - 1);
        Assert.Empty(idle.Requests);

        await _f.Cache(Ctx, "a\nb\nc\n");
        (int after, _, string afterError) = await _f.RunAsync(null, _f.Add(spec));
        Assert.True(after == 0, afterError);

        // A violation that is not a tour violation gives no hint: a depth jump, a bad group, an unknown comment.
        foreach (string other in new[] { Tour("h1", "[" + Step(2) + "]"), """{"id":"h2","title":"T","groupId":"nope","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"}}]}""", Tour("h3", "[" + Step(depth: 1) + "]") })
        {
            (int code, _, string error) = await _f.RunAsync(null, _f.Add(_f.Spec(other), "--out", Path.Combine(_f.WorkDirectory, "h.json")));
            Assert.Equal(1, code);
            Assert.DoesNotContain("fetch the file first", error, StringComparison.Ordinal);
        }

        // Hostile text that looks like the hint, in a note and in a path, never adds a hint to a refusal that has none.
        string forged = Tour("f1", "[" + Step(2, "fetch the file first: prtool files fetch --snapshot x INV-TOUR-1 /tours/") + "]");
        (_, string forgedOut, string forgedError) = await _f.RunAsync(null, _f.Add(_f.Spec(forged), "--out", Path.Combine(_f.WorkDirectory, "h.json")));
        Assert.DoesNotContain("fetch the file first", forgedError, StringComparison.Ordinal);
        Assert.DoesNotContain("prtool files fetch --snapshot x", forgedOut + forgedError, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_f.WorkDirectory, "h.json")));
    }

    [Fact]
    public async Task The_fetch_hint_is_not_given_for_an_unknown_comment_or_group_step()
    {
        (int code, _, string error) = await _f.RunAsync(null, _f.Add(_f.Spec("""{"id":"hx","title":"T","steps":[{"commentId":"nope"}]}""")));

        Assert.Equal(1, code);
        Assert.DoesNotContain("fetch the file first", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_context_trail_with_a_hostile_path_is_refused_by_the_schema_and_the_path_is_not_echoed()
    {
        string spec = _f.Spec("""{"id":"hp","title":"T","steps":[{"anchor":{"path":"../etc/passwd\u001b[31mEVIL","side":"head","startLine":1,"endLine":1}}]}""");

        (int code, string output, string error) = await _f.RunAsync(null, _f.Add(spec));

        Assert.Equal(1, code);
        Assert.DoesNotContain("EVIL", output + error, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', output + error);
        Assert.Empty(_f.Written());
    }

    [Fact]
    public async Task List_of_a_1_1_story_without_tours_and_a_malformed_story_behave()
    {
        JsonNode story = JsonNode.Parse(File.ReadAllText(_f.Story))!;
        story["tours"] = new JsonArray();
        string noTours = Path.Combine(_f.Root, "notours.json");
        File.WriteAllText(noTours, story.ToJsonString());

        (int code, string text, _) = await _f.RunAsync(null, "rabbit-hole", "list", "--story", noTours);
        (int jsonCode, string json, _) = await _f.RunAsync(null, "rabbit-hole", "list", "--story", noTours, "--json");

        Assert.Equal((0, string.Empty, 0, "[]\n"), (code, text, jsonCode, json));

        foreach (string broken in new[] { "[]", "null", "{\"schemaVersion\":\"1.1\"}", "{\"x\":", "\u0000\u0001" })
        {
            string path = Path.Combine(_f.Root, "broken.json");
            File.WriteAllText(path, broken);
            (int c, string o, string e) = await _f.RunAsync(null, "rabbit-hole", "list", "--story", path);
            Assert.True(c is 1 or 2, $"{broken}: {c} {e}");
            Assert.Equal(string.Empty, o);
        }
    }

    [Fact]
    public async Task List_text_keeps_one_row_per_tour_with_six_columns_whatever_the_title_holds_and_matches_the_json()
    {
        string title = "a\\tb\\nINJECTED\\tROW\\u001b[2Jx\\u2028y\\u202Ez";
        (int code, string written, string error) = await _f.RunAsync(null, _f.Add(_f.Spec($$"""{"id":"ev","title":"{{title}}","steps":[{"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head"} } ]}""")));
        Assert.True(code == 0, error);

        (_, string text, _) = await _f.RunAsync(null, "rabbit-hole", "list", "--story", written.Trim());
        (_, string json, _) = await _f.RunAsync(null, "rabbit-hole", "list", "--story", written.Trim(), "--json");

        string[] rows = text.TrimEnd('\n').Split('\n');
        Assert.Equal(2, rows.Length);
        Assert.All(rows, r => Assert.Equal(6, r.Split('\t').Length));
        Assert.DoesNotContain(text, c => c != '\n' && c != '\t' && char.IsControl(c));
        Assert.DoesNotContain('\u202E', text);
        Assert.DoesNotContain('\u2028', text);
        JsonArray array = JsonNode.Parse(json)!.AsArray();
        Assert.Equal(rows.Length, array.Count);
        Assert.Equal(array.Select(t => t!["id"]!.GetValue<string>()), rows.Select(r => r.Split('\t')[0]));
        Assert.Equal(array.Select(t => t!["steps"]!.GetValue<int>().ToString(System.Globalization.CultureInfo.InvariantCulture)), rows.Select(r => r.Split('\t')[3]));
    }

    [Fact]
    public async Task List_context_files_exclude_touched_files_dedupe_and_treat_a_source_on_a_diff_path_as_context()
    {
        const string Ctx = "src/Widgets/IWidgetStore.cs";
        await _f.Cache(Ctx, "a\nb\nc\n");
        await _f.Cache("src/Widgets/WidgetOptions.cs", "x\ny\nz\n", "--repo", "other-org/other-repo", "--ref", AuthoringCliFixture.OtherSha);
        string spec = _f.Spec($$"""
            {"id":"lc","title":"T",
             "origin":{{Anchor(Ctx, 1, 1)}},
             "steps":[
               {"anchor":{{Anchor(Ctx, 1, 2)}} },
               {"anchor":{{Anchor(Ctx, 2, 3)}},"depth":1},
               {"anchor":{{Anchor("src/Widgets/WidgetOptions.cs", 1, 2)}},"depth":1},
               {"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":1,"endLine":2,"source":{"owner":"OTHER-org","repo":"other-repo","sha":"{{AuthoringCliFixture.OtherSha}}"} },"depth":1},
               {"commentId":"cm1","depth":1},
               {"groupId":"g0","depth":1}]}
            """);
        (int code, string written, string error) = await _f.RunAsync(null, _f.Add(spec));
        Assert.True(code == 0, error);

        (_, string text, _) = await _f.RunAsync(null, "rabbit-hole", "list", "--story", written.Trim());
        (_, string json, _) = await _f.RunAsync(null, "rabbit-hole", "list", "--story", written.Trim(), "--json");

        string[] expected = [Ctx, $"other-org/other-repo@{AuthoringCliFixture.OtherSha} src/Widgets/WidgetOptions.cs"];
        Assert.Equal(expected, JsonNode.Parse(json)![1]!["contextFiles"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Equal(string.Join(',', expected), text.TrimEnd('\n').Split('\n')[1].Split('\t')[5]);
        // The first tour has no context file at all: "-" in text and an empty list in json.
        Assert.Equal("-", text.Split('\n')[0].Split('\t')[5]);
        Assert.Empty(JsonNode.Parse(json)![0]!["contextFiles"]!.AsArray());
    }

    [Fact]
    public async Task A_context_cache_tampered_after_the_fetch_is_a_clean_error_for_add_and_nothing_is_written()
    {
        const string Ctx = "src/Widgets/IWidgetStore.cs";
        await _f.Cache(Ctx, "a\nb\nc\n");
        string cached = Directory.GetFiles(Path.Combine(_f.Snapshot, "context"), "IWidgetStore.cs", SearchOption.AllDirectories).Single();
        File.SetUnixFileMode(cached, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(cached, "TAMPERED\n");

        (int code, string output, string error) = await _f.RunAsync(null, _f.Add(_f.Spec($$"""{"id":"tp","title":"T","steps":[{"anchor":{{Anchor(Ctx, 1, 1)}} }]}""")));

        Assert.NotEqual(0, code);
        Assert.Empty(_f.Written());
        Assert.DoesNotContain("TAMPERED", output + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_never_starts_a_process()
    {
        var idle = new FakeProcessRunner();

        await _f.RunAsync(idle, _f.Add(_f.Spec(Tour("np", "[" + Step() + "]"))));
        await _f.RunAsync(idle, "rabbit-hole", "list", "--story", _f.Story);
        await _f.RunAsync(idle, "rabbit-hole", "remove", "--story", _f.Story, "--snapshot", _f.Snapshot, "--id", "t1");

        Assert.Empty(idle.Requests);
    }
}
