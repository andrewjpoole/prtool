using System.Text;
using System.Text.Json;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// redaction-spec §8 cases 37 to 39. The pipeline tests are written now and skipped until the
/// components they drive exist (case 37 and 38: WI-09; case 39: WI-08). Each skipped body fails if
/// it is un-skipped before it is wired (it asserts that something was captured), so it can never
/// pass vacuously. The canary fixture and the byte scanner they use are live and self-tested here.
/// </summary>
public sealed class PipelineCanaryTests
{
    private const string Wi09 = "Accepted under WI-09 (c): needs the LLM client, cache, debug capture and egress audit (M0-plan WI-R3).";
    private const string Wi08 = "Accepted under WI-08: needs the LLM provider client, its fake HttpMessageHandler seam and the allowlist (M0-plan WI-R3).";

    // ---- live: the canary fixture is valid ----

    [Fact]
    public void Case38_fixture_plants_one_value_per_category_on_both_sides()
    {
        (_, IReadOnlyList<PlantedValue> plants) = CanaryFixture.Build();

        Assert.Equal(RedactionCategories.All.Order(StringComparer.Ordinal), CanaryFixture.PlantedCategories.Order(StringComparer.Ordinal));
        Assert.Equal(CanaryFixture.PlantedCategories.Order(StringComparer.Ordinal), plants.Select(p => p.Category).Distinct().Order(StringComparer.Ordinal));
        Assert.All(plants, p => Assert.Contains(p.Category, RedactionCategories.All));
        Assert.Contains(plants, p => p.Change == DiffChange.Removed);
        Assert.Contains(plants, p => p.Change == DiffChange.Added);
    }

    [Fact]
    public void Case38_redacted_fixture_holds_no_planted_value_in_any_encoding()
    {
        (string diff, IReadOnlyList<PlantedValue> all) = CanaryFixture.Build();
        PlantedValue[] plants = [.. all.Where(p => p.MustBeRedacted)];
        Assert.Equal(plants.Length, PlantedValueScanner.Find([("raw diff", Encoding.UTF8.GetBytes(diff))], plants).Select(l => l.Split('[')[0]).Distinct().Count());

        string redacted = CanaryFixture.Redactor().Redact(diff, Diff).Text;

        IReadOnlyList<string> leaks = PlantedValueScanner.Find(
            [("redacted diff utf-8", Encoding.UTF8.GetBytes(redacted)), ("redacted diff as json", JsonSerializer.SerializeToUtf8Bytes(redacted))],
            plants);
        Assert.True(leaks.Count == 0, $"seed {CanaryFixture.Seed}: {string.Join("; ", leaks)}");
    }

    [Fact]
    public void Case38_every_planted_critical_value_has_a_finding_with_its_line_and_diff_change()
    {
        // The engine half of test 38's last assertion: the findings writer (WI-06) maps these records
        // to security-findings.json, line-only. Line numbers are file lines on the planted side.
        (string diff, IReadOnlyList<PlantedValue> plants) = CanaryFixture.Build();

        IReadOnlyList<RedactionRecord> records = CanaryFixture.Redactor().Scan(diff, Diff);

        Assert.All(plants.Where(p => p.Severity == Severity.Critical), p =>
            Assert.True(
                records.Any(r => r.Redacted && r.Category == p.Category && r.Severity == Severity.Critical
                    && r.Path == CanaryFixture.Path && r.FileLine == p.FileLine && r.Side == p.Side && r.Change == p.Change),
                $"seed {CanaryFixture.Seed}: no CRITICAL finding for {p.Label} at {p.Side} line {p.FileLine}"));
    }

    [Fact]
    public void Case38_every_planted_category_is_detected()
    {
        // WI-R3b: each plant is caught by its own category, so a canary line cannot pass "no leak"
        // only because some other detector happened to cover it. Redacted categories must appear as
        // placeholders; flag-only categories as records.
        (string diff, IReadOnlyList<PlantedValue> plants) = CanaryFixture.Build();
        RedactedText result = CanaryFixture.Redactor().Redact(diff, Diff);
        HashSet<string> placeholders = [.. Categories(result.Text)];
        HashSet<string> recorded = [.. result.Records.Select(r => r.Category)];

        string[] missing = [.. plants.Where(p => p.MustBeRedacted ? !placeholders.Contains(p.Category) : !recorded.Contains(p.Category)).Select(p => p.Label)];
        Assert.True(missing.Length == 0, $"seed {CanaryFixture.Seed}: not detected as their own category: {string.Join(", ", missing)}");
    }

    // ---- live: the byte scanner cannot pass vacuously ----

    [Fact]
    public void Scanner_finds_a_planted_value_in_every_encoding_it_claims()
    {
        PlantedValue plant = PlantWith('+', seed: 38_100);
        string value = plant.Secrets[0];

        (string, byte[])[] sinks =
        [
            ("utf-8", Encoding.UTF8.GetBytes("prefix " + value + " suffix")),
            ("utf-16le", Encoding.Unicode.GetBytes("log: " + value)),
            ("json", JsonSerializer.SerializeToUtf8Bytes(new { prompt = "x " + value })),
            ("url", Encoding.UTF8.GetBytes("https://h.example/?q=" + Uri.EscapeDataString(value))),
        ];

        foreach ((string sink, byte[] bytes) in sinks)
        {
            Assert.True(PlantedValueScanner.Find([(sink, bytes)], [plant]).Count > 0, $"scanner missed the plant in the {sink} sink");
        }
    }

    [Fact]
    public void Scanner_finds_a_json_escaped_value_that_a_plain_utf8_search_misses()
    {
        PlantedValue plant = PlantWith('+', seed: 38_101);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { body = plant.Secrets[0] });

        Assert.True(json.AsSpan().IndexOf(Encoding.UTF8.GetBytes(plant.Secrets[0])) < 0, "precondition: the default JSON encoder escapes '+'");
        Assert.Equal(["cache: plant[0] (json-escaped)"], PlantedValueScanner.Find([("cache", json)], [plant]));
    }

    [Fact]
    public void Scanner_reports_nothing_for_clean_bytes_and_never_quotes_the_value()
    {
        PlantedValue plant = PlantWith('/', seed: 38_102);

        Assert.Empty(PlantedValueScanner.Find([("clean", Encoding.UTF8.GetBytes("no secrets here [[REDACTED:AZURE_STORAGE_KEY:0123abcd]]"))], [plant]));
        string report = string.Join(";", PlantedValueScanner.Find([("leaky", Encoding.UTF8.GetBytes(plant.Secrets[0]))], [plant]));
        Assert.Equal("leaky: plant[0] (utf-8)", report);
    }

    /// <summary>A storage-key-shaped plant guaranteed to contain <paramref name="required"/> (searching seeds upwards).</summary>
    private static PlantedValue PlantWith(char required, int seed)
    {
        string value;
        do
        {
            value = new FakeSecretFactory(seed++).StorageKeyShape();
        }
        while (!value.Contains(required, StringComparison.Ordinal));

        return new PlantedValue("plant", RedactionCategories.AzureStorageKey, Severity.Critical, [value], 1, DiffSide.Head, DiffChange.Added);
    }

    // ---- skipped until their components exist ----

    [Fact(Skip = Wi09)]
    public void Case37_a_redactor_that_throws_means_no_request_cache_or_debug_file()
    {
        // Wiring (WI-09): build the prompt pipeline with ThrowingRedactor, a fake HttpMessageHandler
        // that records every request, and temp cache and debug directories. Run one authoring call.
        // Expect: the call fails with RedactionException; zero requests; no file under either directory.
        IRedactor redactor = new ThrowingRedactor();
        var requests = new List<byte[]>();
        var written = new List<string>();
        bool pipelineRan = false;

        Assert.Throws<RedactionException>(() => redactor.Redact("x", Diff));
        Assert.True(pipelineRan, "WI-09 must drive the real pipeline here before un-skipping");
        Assert.Empty(requests);
        Assert.Empty(written);
    }

    [Fact(Skip = Wi09)]
    public void Case38_no_planted_value_reaches_any_sink_end_to_end()
    {
        // Wiring (WI-09): run the fixture through fetch-scan, prompt build, the LLM client (fake handler
        // capturing raw request bytes; the fake response echoes some planted values), response handling,
        // cache write, debug capture and logging (in-memory logger and OTel exporter). Add every sink's
        // bytes to `captured`: requests, cache files, debug captures, log output, spans, the egress
        // audit file and security-findings.json.
        IReadOnlyList<PlantedValue> plants = [.. CanaryFixture.Build().Plants.Where(p => p.MustBeRedacted)];
        var captured = new List<(string Sink, byte[] Bytes)>();

        Assert.True(captured.Count >= 7, "WI-09 must capture every sink before un-skipping");
        IReadOnlyList<string> leaks = PlantedValueScanner.Find(captured, plants);
        Assert.True(leaks.Count == 0, $"seed {CanaryFixture.Seed}: {string.Join("; ", leaks)}");
    }

    [Fact(Skip = Wi08)]
    public void Case39_gh_token_in_the_environment_appears_in_no_output()
    {
        // Wiring (WI-08): set GH_TOKEN to the fake for the process under test (restore it after);
        // capture argv of every gh invocation prtool builds, outbound LLM requests, logs, spans,
        // exception messages, console output, cache and debug files, the egress audit and every file
        // prtool writes. Expect: the fake appears in none of them.
        var token = new PlantedValue("GH_TOKEN", RedactionCategories.GitHubToken, Severity.Critical, [new FakeSecretFactory(39_001).GitHubToken()], 0, DiffSide.Head, DiffChange.Added);
        var captured = new List<(string Sink, byte[] Bytes)>();

        Assert.True(captured.Count > 0, "WI-08 must capture every output before un-skipping");
        Assert.Empty(PlantedValueScanner.Find(captured, [token]));
    }

    [Fact(Skip = Wi08)]
    public void Case39_custom_header_credentials_appear_only_in_the_outbound_request_headers()
    {
        // Wiring (WI-08): set ANTHROPIC_CUSTOM_HEADERS to a fake header; capture as above, plus anything
        // under .squad/. Force a 401, a timeout and a malformed-header parse error. Expect: the fake
        // appears only in the captured request headers, in no other sink and in no exception.
        var header = new PlantedValue("custom header", RedactionCategories.AuthHeader, Severity.High, [new FakeSecretFactory(39_002).NextAlnum(40)], 0, DiffSide.Head, DiffChange.Added);
        var requestHeaders = new List<byte[]>();
        var otherSinks = new List<(string Sink, byte[] Bytes)>();

        Assert.True(requestHeaders.Count > 0, "WI-08 must capture the outbound headers before un-skipping");
        Assert.NotEmpty(PlantedValueScanner.Find(requestHeaders.Select(b => ("headers", b)), [header]));
        Assert.Empty(PlantedValueScanner.Find(otherSinks, [header]));
    }

    [Fact(Skip = Wi08)]
    public void Case39_redirect_to_a_non_allowlisted_host_is_refused_without_sending_headers()
    {
        // Wiring (WI-08): the fake handler answers 302 to a host outside the allowlist. Expect: the
        // client refuses, and the handler sees no request to that host (headers included).
        var redirectedRequests = new List<byte[]>();
        bool clientRan = false;

        Assert.True(clientRan, "WI-08 must drive the client here before un-skipping");
        Assert.Empty(redirectedRequests);
    }

    /// <summary>The injected fault for case 37: every member throws, as a failing redactor does (fail closed).</summary>
    private sealed class ThrowingRedactor : IRedactor
    {
        public RedactedText Redact(string text, RedactionContext context) => throw Fault();

        public IReadOnlyList<RedactionRecord> Scan(string text, RedactionContext context) => throw Fault();

        public ExcludedDiff ExcludeFiles(string diff, IReadOnlySet<string>? excludedPaths = null, IReadOnlySet<string>? clearedPaths = null) => throw Fault();

        private static RedactionException Fault() => new("Injected fault (redaction-spec §8 test 37).");
    }
}
