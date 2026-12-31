using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

// Adversarial cases for POST /api/pr/<o>/<r>/<n>/remove. Same fixture as StoryServerTests (partial class) so the
// server, tree and helpers are shared. Every case checks the filesystem afterwards, not only the status code.
public sealed partial class StoryServerTests
{
    private const string OtherPrUrl = "/api/pr/example-org/example-repo/43/remove";
    private const string Confirm43 = """{"confirm":"example-org/example-repo#43"}""";

    private string SiblingSnapshot => Path.Combine(_raw, "example-org", "example-repo", "43");

    private string SiblingStories => Path.Combine(_stories, "example-org", "example-repo", "43");

    private string SiblingReviews => Path.Combine(_reviews, "example-org", "example-repo", "43");

    private static void Chmod(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }
    }

    private static bool IsRootUser => !OperatingSystem.IsWindows() && Environment.UserName == "root";

    /// <summary>A second PR (43) in the same owner/repo, with files in all three trees, so parents are shared.</summary>
    private void MakeSibling()
    {
        _tree.WriteFile(Path.Combine(SiblingSnapshot, "pull_request.json"), "{}");
        _tree.WriteFile(Path.Combine(SiblingSnapshot, "context", "x.txt"), "x");
        _tree.WriteFile(Path.Combine(_raw, "example-org", "example-repo", ".43.context.lock"), string.Empty);
        _tree.WriteFile(Path.Combine(SiblingStories, "story.json"), "{}");
        _tree.WriteFile(Path.Combine(SiblingReviews, "progress.json"), "{}");
    }

    private void AssertSiblingIntact()
    {
        Assert.True(File.Exists(Path.Combine(SiblingSnapshot, "pull_request.json")));
        Assert.True(File.Exists(Path.Combine(SiblingSnapshot, "context", "x.txt")));
        Assert.True(File.Exists(Path.Combine(_raw, "example-org", "example-repo", ".43.context.lock")));
        Assert.True(File.Exists(Path.Combine(SiblingStories, "story.json")));
        Assert.True(File.Exists(Path.Combine(SiblingReviews, "progress.json")));
    }

    private void AssertPr42Intact()
    {
        Assert.True(Directory.Exists(SnapshotDirectory));
        Assert.True(Directory.Exists(StoriesDirectory));
        Assert.True(File.Exists(ProgressFile));
    }

    private static async Task<string> RawAsync(HttpResponseMessage response) =>
        await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    private static void AssertNoLeak(string raw, params string[] forbidden)
    {
        foreach (string f in forbidden)
        {
            Assert.DoesNotContain(f, raw, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Exception", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("Unauthorized", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("denied", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at ", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removing_one_PR_leaves_a_sibling_PR_and_the_shared_parents_alone_and_prunes_parents_only_when_empty()
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);

        Assert.False(Directory.Exists(SnapshotDirectory));
        Assert.False(Directory.Exists(StoriesDirectory));
        Assert.False(Directory.Exists(ReviewsDirectory));
        Assert.False(File.Exists(ContextLockFile));
        AssertSiblingIntact();

        HttpResponseMessage second = await PostAsync(cookie, Confirm43, OtherPrUrl);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        JsonNode removed = (await JsonAsync(second))["removed"]!;
        Assert.True(removed["snapshot"]!.GetValue<bool>());
        Assert.Equal(1, removed["stories"]!.GetValue<int>());
        Assert.True(removed["reviews"]!.GetValue<bool>());
        // Now the owner/repo parents are empty: pruned, roots kept.
        Assert.False(Directory.Exists(Path.Combine(_raw, "example-org")));
        Assert.False(Directory.Exists(Path.Combine(_stories, "example-org")));
        Assert.False(Directory.Exists(Path.Combine(_reviews, "example-org")));
        Assert.True(Directory.Exists(_raw) && Directory.Exists(_stories) && Directory.Exists(_reviews));
    }

    [Fact]
    public async Task A_stray_hidden_file_in_the_repo_directory_keeps_the_parent_and_is_never_deleted()
    {
        string cookie = await LoginAsync();
        string repoDir = Path.Combine(_raw, "example-org", "example-repo");
        File.WriteAllText(Path.Combine(repoDir, ".DS_Store"), "keep");
        File.WriteAllText(Path.Combine(repoDir, ".4.context.lock"), "not ours (n=4)");
        Directory.CreateDirectory(Path.Combine(repoDir, "420"));
        Directory.CreateDirectory(Path.Combine(repoDir, "4"));
        File.WriteAllText(Path.Combine(_stories, "example-org", "example-repo", "README"), "keep");

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);

        Assert.False(Directory.Exists(SnapshotDirectory));
        Assert.True(File.Exists(Path.Combine(repoDir, ".DS_Store")));
        Assert.True(File.Exists(Path.Combine(repoDir, ".4.context.lock")));
        Assert.True(Directory.Exists(Path.Combine(repoDir, "420")) && Directory.Exists(Path.Combine(repoDir, "4")));
        Assert.True(File.Exists(Path.Combine(_stories, "example-org", "example-repo", "README")));
    }

    [Fact]
    public async Task A_repo_named_like_a_sibling_PR_directory_is_a_different_PR()
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        // owner "example-org", repo "42" with PR 42 would be example-org/42/42: distinct from example-org/example-repo/42.
        _tree.WriteFile(Path.Combine(_raw, "example-org", "42", "42", "pull_request.json"), "{}");
        _tree.WriteFile(Path.Combine(_stories, "42", "example-repo", "42", "story.json"), "{}");

        HttpResponseMessage response = await PostAsync(cookie, """{"confirm":"example-org/42#42"}""", "/api/pr/example-org/42/42/remove");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonNode removed = (await JsonAsync(response))["removed"]!;
        Assert.True(removed["snapshot"]!.GetValue<bool>());
        Assert.Equal(0, removed["stories"]!.GetValue<int>());
        Assert.False(Directory.Exists(Path.Combine(_raw, "example-org", "42")));
        AssertPr42Intact();
        Assert.True(File.Exists(Path.Combine(_stories, "42", "example-repo", "42", "story.json")));
    }

    [Theory]
    [InlineData("/api/pr/example-org/example-repo/7/remove", """{"confirm":"example-org/example-repo#7"}""")]
    [InlineData("/api/pr/example-org/example-repo/042/remove", """{"confirm":"example-org/example-repo#042"}""")]
    [InlineData("/api/pr/example-org/example-repo/0/remove", """{"confirm":"example-org/example-repo#0"}""")]
    [InlineData("/api/pr/example-org/example-repo/000000042/remove", """{"confirm":"example-org/example-repo#000000042"}""")]
    [InlineData("/api/pr/example-org/example-repo/999999999/remove", """{"confirm":"example-org/example-repo#999999999"}""")]
    [InlineData("/api/pr/example-org/example-repo./42/remove", """{"confirm":"example-org/example-repo.#42"}""")]
    [InlineData("/api/pr/example-org/example-repo../42/remove", """{"confirm":"example-org/example-repo..#42"}""")]
    [InlineData("/api/pr/example-org./example-repo/42/remove", """{"confirm":"example-org./example-repo#42"}""")]
    [InlineData("/api/pr/example-org/-example-repo/42/remove", """{"confirm":"example-org/-example-repo#42"}""")]
    public async Task A_different_but_well_formed_PR_id_is_a_404_and_never_removes_PR_42(string path, string body)
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);

        HttpResponseMessage response = await PostAsync(cookie, body, path);

        // 404 (well formed, absent) or 405 (a leading '-' is outside the route grammar, so the POST is not routed): never a 200 or a 500.
        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, response.StatusCode.ToString());
        AssertPr42Intact();
    }

    [Theory]
    [InlineData("/api/pr/example-org/example-repo/1000000000/remove")]
    [InlineData("/api/pr/example-org/example-repo/+42/remove")]
    [InlineData("/api/pr/example-org/example-repo/ 42/remove")]
    [InlineData("/api/pr/example-org/example-repo/%2042/remove")]
    [InlineData("/api/pr/example-org/example-repo/42%20/remove")]
    [InlineData("/api/pr/example-org/example-repo/4%32/remove")]
    [InlineData("/api/pr/example-org/example-repo/42%00/remove")]
    [InlineData("/api/pr/example-org/example-repo%00/42/remove")]
    [InlineData("/api/pr/example-org/example-repo/%EF%BC%94%EF%BC%92/remove")]
    [InlineData("/api/pr/example-org/example-repo/٤٢/remove")]
    [InlineData("/api/pr/example-org/exampl%C3%A9-repo/42/remove")]
    [InlineData("/api/pr/example-org/example-repo%2f..%2f..%2f/42/remove")]
    [InlineData("/api/pr/example-org/example-repo/42/remove%00")]
    [InlineData("/api/pr/example-org/example-repo/42/remove%2f")]
    [InlineData("/api/pr/example-org/example-repo/42/remove;x")]
    [InlineData("/api/pr/example-org/example-repo//42/remove")]
    [InlineData("//api/pr/example-org/example-repo/42/remove")]
    [InlineData("/api/pr/example-org/example-repo/42/remove/..")]
    [InlineData("/api/pr/example-org/example-repo/42/../42/remove")]
    [InlineData("/api/pr/example-org/example-repo\\42/remove")]
    [InlineData("/api/pr/example-org\\example-repo/42/remove")]
    [InlineData("/api/pr/example-org/example-repo/42/remove%0a")]
    public async Task Hostile_spellings_of_the_remove_path_are_never_a_200_that_removes_something_else(string path)
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();
        string[] before = SnapshotTree();

        HttpResponseMessage response;
        try
        {
            response = await PostAsync(cookie, Confirm42, path);
        }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException)
        {
            // The client refused to send it: also fine.
            Assert.Equal(before, SnapshotTree());
            return;
        }

        string raw = await RawAsync(response);
        // A path that normalises to the real remove URL (dot-segments) may legitimately remove PR 42; any other 200 must be a PR-42 removal only.
        if (response.StatusCode == HttpStatusCode.OK)
        {
            Assert.False(Directory.Exists(SnapshotDirectory));
            AssertSiblingIntact();
        }
        else
        {
            Assert.Equal(before, SnapshotTree());
        }

        AssertNoLeak(raw, _tree.Root);
    }

    private string[] SnapshotTree() =>
    [
        .. new[] { _raw, _stories, _reviews }.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFileSystemEntries(r, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })).OrderBy(p => p, StringComparer.Ordinal),
    ];

    [Theory]
    [InlineData("""{"confirm":"example-org/example-repo#42"} trailing""")]
    [InlineData("""{"confirm":"example-org/example-repo#42"}{"confirm":"example-org/example-repo#42"}""")]
    [InlineData("""{"confirm":["example-org/example-repo#42"]}""")]
    [InlineData("""{"confirm":{"v":"example-org/example-repo#42"}}""")]
    [InlineData("""{"confirm":true}""")]
    [InlineData("""{"Confirm":"example-org/example-repo#42"}""")]
    [InlineData("""{"CONFIRM":"example-org/example-repo#42"}""")]
    [InlineData("""{"confirm ":"example-org/example-repo#42"}""")]
    [InlineData("""{"conf\u0069rm":"example-org/example-repo#42","x":1}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42","confirm":null}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42",}""")]
    [InlineData("\"example-org/example-repo#42\"")]
    [InlineData("example-org/example-repo#42")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\uFEFF")]
    [InlineData("{\"confirm\":\"example-org/example-repo#42\"")]
    [InlineData("""{"confirm":"example-org/example-repo#42\u0000"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42\u200b"}""")]
    [InlineData("""{"confirm":"\u00a0example-org/example-repo#42"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42\n"}""")]
    [InlineData("""{"confirm":" example-org/example-repo#42"}""")]
    [InlineData("""{"confirm":"EXAMPLE-ORG/EXAMPLE-REPO#42"}""")]
    [InlineData("""{"confirm":"example-org/example-repo/42"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42#42"}""")]
    [InlineData("""{"confirm":"example\u2010org/example-repo#42"}""")]
    [InlineData("""{"confirm":"\uFF45xample-org/example-repo#42"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#\u0664\u0662"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42","extra":null}""")]
    public async Task Any_confirm_body_that_is_not_exactly_one_confirm_member_equal_to_the_id_deletes_nothing(string body)
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        string[] before = SnapshotTree();

        HttpResponseMessage response = await PostAsync(cookie, body, RemoveUrl);

        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, response.StatusCode.ToString());
        string error = (await JsonAsync(response))["error"]!.GetValue<string>();
        Assert.True(error is "bad-request" or "confirm-mismatch", error);
        Assert.Equal(before, SnapshotTree());
    }

    [Fact]
    public async Task A_confirm_for_a_different_PR_never_removes_the_routed_PR_or_the_confirmed_PR()
    {
        string cookie = await LoginAsync();
        MakeSibling();
        string[] before = SnapshotTree();

        // Route says 42, body confirms 43, and the reverse.
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(cookie, Confirm43, RemoveUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(cookie, Confirm42, OtherPrUrl)).StatusCode);

        Assert.Equal(before, SnapshotTree());
    }

    [Fact]
    public async Task A_confirm_in_NFD_form_is_not_equal_to_the_NFC_id_and_deletes_nothing()
    {
        // The route grammar is ASCII-only, so a normalisation-equivalent confirm can never match.
        string cookie = await LoginAsync();
        string[] before = SnapshotTree();
        string nfd = "example-org/example-repo#42".Normalize(NormalizationForm.FormD) + "\u0301";

        HttpResponseMessage response = await PostAsync(cookie, new JsonObject { ["confirm"] = nfd }.ToJsonString(), RemoveUrl);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, SnapshotTree());
    }

    [Fact]
    public async Task A_oversized_chunked_or_missing_body_is_refused_without_deleting()
    {
        string cookie = await LoginAsync();
        string[] before = SnapshotTree();

        // Oversize: padding after a valid body, and a body that is huge before the member.
        try
        {
            // The server may answer before reading the megabyte and reset the connection: both are a refusal.
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, Confirm42 + new string(' ', 1_000_000), RemoveUrl)).StatusCode);
        }
        catch (HttpRequestException)
        {
            // Connection reset while sending: refused.
        }

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, "{\"pad\":\"" + new string('x', 70_000) + "\",\"confirm\":\"example-org/example-repo#42\"}", RemoveUrl)).StatusCode);
        Assert.Equal(before, SnapshotTree());

        // Chunked (no Content-Length) is refused outright: the size cap needs the length.
        using var chunkedBad = new HttpRequestMessage(HttpMethod.Post, Base + RemoveUrl) { Content = new StringContent(Confirm42, Encoding.UTF8, "application/json") };
        chunkedBad.Headers.TransferEncodingChunked = true;
        chunkedBad.Headers.Add("Cookie", cookie);
        chunkedBad.Headers.Add("Origin", Base);
        chunkedBad.Headers.Add("Sec-Fetch-Site", "same-origin");
        HttpResponseMessage chunkedResponse = await _client.SendAsync(chunkedBad, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, chunkedResponse.StatusCode);

        // Missing body: no content at all.
        using var empty = new HttpRequestMessage(HttpMethod.Post, Base + RemoveUrl);
        empty.Headers.Add("Cookie", cookie);
        empty.Headers.Add("Origin", Base);
        empty.Headers.Add("Sec-Fetch-Site", "same-origin");
        HttpResponseMessage emptyResponse = await _client.SendAsync(empty, TestContext.Current.CancellationToken);
        Assert.True(emptyResponse.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType, emptyResponse.StatusCode.ToString());
        Assert.Equal(before, SnapshotTree());
    }

    private async Task<HttpResponseMessage> PostTypedAsync(string cookie, string body, string contentType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Base + RemoveUrl) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)) };
        request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("Origin", Base);
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("multipart/form-data; boundary=x")]
    [InlineData("text/json")]
    [InlineData("text/plain")]
    [InlineData("")]
    public async Task A_content_type_other_than_json_never_removes(string contentType)
    {
        string cookie = await LoginAsync();
        string[] before = SnapshotTree();

        HttpResponseMessage response = await PostTypedAsync(cookie, Confirm42, contentType);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(before, SnapshotTree());
    }

    [Fact]
    public async Task A_json_content_type_with_a_foreign_charset_is_decoded_as_utf8_and_still_needs_the_exact_confirm()
    {
        string cookie = await LoginAsync();
        string[] before = SnapshotTree();

        HttpResponseMessage response = await PostTypedAsync(cookie, """{"confirm":"nope"}""", "application/json; charset=utf-16");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, SnapshotTree());
    }

    [Fact]
    public async Task A_look_alike_content_type_is_refused()
    {
        string cookie = await LoginAsync();

        HttpResponseMessage response = await PostTypedAsync(cookie, Confirm42, "application/jsonx");

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.True(Directory.Exists(SnapshotDirectory));
    }

    [Fact]
    public async Task Other_verbs_and_query_strings_on_the_remove_route()
    {
        string cookie = await LoginAsync();
        string[] before = SnapshotTree();

        foreach (string verb in new[] { "PATCH", "OPTIONS", "TRACE", "PROPFIND", "DELETE" })
        {
            using var request = new HttpRequestMessage(new HttpMethod(verb), Base + RemoveUrl) { Content = new StringContent(Confirm42, Encoding.UTF8, "application/json") };
            request.Headers.Add("Cookie", cookie);
            HttpResponseMessage response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented or HttpStatusCode.BadRequest, $"{verb} {response.StatusCode}");
        }

        // HEAD on the remove route is a read: a 404 and no deletion.
        HttpResponseMessage head = await GetAsync(RemoveUrl, cookie, method: HttpMethod.Head);
        Assert.NotEqual(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(before, SnapshotTree());

        // Method override headers are not honoured: a GET with X-HTTP-Method-Override: POST does nothing.
        HttpResponseMessage overridden = await GetAsync(RemoveUrl, cookie, r =>
        {
            r.Headers.Add("X-HTTP-Method-Override", "POST");
            r.Headers.Add("X-Method-Override", "POST");
        });
        Assert.NotEqual(HttpStatusCode.OK, overridden.StatusCode);
        Assert.Equal(before, SnapshotTree());

        // A query string is ignored by the route: it removes exactly PR 42 and nothing else, and a query cannot redirect the target.
        MakeSibling();
        HttpResponseMessage queried = await PostAsync(cookie, Confirm42, RemoveUrl + "?owner=x&n=43&confirm=example-org/example-repo%2343");
        Assert.Equal(HttpStatusCode.OK, queried.StatusCode);
        Assert.False(Directory.Exists(SnapshotDirectory));
        AssertSiblingIntact();
    }

    [Fact]
    public async Task A_fragment_like_hash_in_the_path_cannot_retarget_the_removal()
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();

        // %23 is a literal '#': not part of the grammar.
        HttpResponseMessage response = await PostAsync(cookie, Confirm42, "/api/pr/example-org/example-repo%2343/remove");

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        AssertPr42Intact();
        AssertSiblingIntact();
    }

    [Fact]
    public async Task Two_concurrent_removes_of_the_same_PR_give_one_200_and_the_rest_404_and_never_a_500()
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();

        HttpResponseMessage[] results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => PostAsync(cookie, Confirm42, RemoveUrl)));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(results.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        Assert.False(Directory.Exists(SnapshotDirectory) || Directory.Exists(StoriesDirectory) || Directory.Exists(ReviewsDirectory));
        AssertSiblingIntact();
    }

    [Fact]
    public async Task Concurrent_removes_of_two_PRs_in_the_same_repo_each_remove_only_their_own()
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();

        HttpResponseMessage[] results = await Task.WhenAll(
            PostAsync(cookie, Confirm42, RemoveUrl),
            PostAsync(cookie, Confirm43, OtherPrUrl),
            PostAsync(cookie, Confirm42, RemoveUrl),
            PostAsync(cookie, Confirm43, OtherPrUrl));

        Assert.Equal(2, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(2, results.Count(r => r.StatusCode == HttpStatusCode.NotFound));
        Assert.Empty(SnapshotTree());
        Assert.True(Directory.Exists(_raw) && Directory.Exists(_stories) && Directory.Exists(_reviews));
    }

    [Fact]
    public async Task Reads_racing_a_removal_see_either_the_whole_story_or_a_clean_404_never_a_500()
    {
        string cookie = await LoginAsync();
        List<Task<HttpResponseMessage>> reads = [.. Enumerable.Range(0, 30).SelectMany(_ => new[]
        {
            GetAsync(StoryApiUrl, cookie),
            GetAsync($"{FileApi}?path={Touched}", cookie),
            GetAsync("/api/stories", cookie),
        })];
        Task<HttpResponseMessage> remove = PostAsync(cookie, Confirm42, RemoveUrl);

        HttpResponseMessage[] results = await Task.WhenAll(reads);

        Assert.Equal(HttpStatusCode.OK, (await remove).StatusCode);
        foreach (HttpResponseMessage r in results)
        {
            Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound, $"{r.RequestMessage!.RequestUri!.AbsolutePath} {r.StatusCode}");
            string raw = await RawAsync(r);
            Assert.DoesNotContain(_tree.Root, raw, StringComparison.Ordinal);
            _ = JsonNode.Parse(raw);
        }

        Assert.Empty((await JsonAsync(await GetAsync("/api/stories", cookie)))["stories"]!.AsArray());
    }

    [Fact]
    public async Task A_files_fetch_style_context_write_racing_a_removal_leaves_no_snapshot_or_lock_behind()
    {
        string cookie = await LoginAsync();
        var writer = Task.Run(() =>
        {
            int added = 0;
            for (int i = 0; i < 200; i++)
            {
                try
                {
                    ContextFiles.Open(SnapshotDirectory).Add("example-org", "example-repo", ExamplePrRef.HeadSha, $"f{i}.txt", [1, 2, 3], DateTimeOffset.UnixEpoch);
                    added++;
                }
                catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException)
                {
                    break;
                }
            }

            return added;
        }, TestContext.Current.CancellationToken);
        await Task.Delay(5, TestContext.Current.CancellationToken);

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);
        _ = await writer;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The writer must not have resurrected a partial snapshot after the removal.
        Assert.False(Directory.Exists(SnapshotDirectory), "snapshot directory resurrected after removal");
    }

    // ---- links ----

    private static void RequireSymlinks()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symlink creation needs privileges on Windows.");
    }

    [Theory]
    [InlineData("raw-owner")]
    [InlineData("raw-n")]
    [InlineData("stories-owner")]
    [InlineData("stories-repo")]
    [InlineData("reviews-owner")]
    [InlineData("reviews-n")]
    public async Task A_link_at_any_level_of_any_tree_refuses_everything_deletes_nothing_and_leaks_no_path(string where)
    {
        RequireSymlinks();
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        string outside = Path.Combine(_tree.Root, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "example-repo", "42"));
        File.WriteAllText(Path.Combine(outside, "example-repo", "42", "precious.txt"), "keep");
        File.WriteAllText(Path.Combine(outside, "precious-top.txt"), "keep");

        string victim = where switch
        {
            "raw-owner" => Path.Combine(_raw, "example-org"),
            "raw-n" => SnapshotDirectory,
            "stories-owner" => Path.Combine(_stories, "example-org"),
            "stories-repo" => Path.Combine(_stories, "example-org", "example-repo"),
            "reviews-owner" => Path.Combine(_reviews, "example-org"),
            _ => ReviewsDirectory,
        };
        string moved = Path.Combine(_tree.Root, "moved");
        Directory.Move(victim, moved);
        string linkTarget = where.EndsWith("-n", StringComparison.Ordinal) ? Path.Combine(outside, "example-repo", "42")
            : where.EndsWith("-repo", StringComparison.Ordinal) ? Path.Combine(outside, "example-repo") : outside;
        Directory.CreateSymbolicLink(victim, linkTarget);

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);
        string raw = await RawAsync(response);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("refused", JsonNode.Parse(raw)!["error"]!.GetValue<string>());
        AssertNoLeak(raw, _tree.Root, "outside", "moved");
        Assert.True(File.Exists(Path.Combine(outside, "example-repo", "42", "precious.txt")));
        Assert.True(File.Exists(Path.Combine(outside, "precious-top.txt")));
        // All three trees are untouched (atomic refusal): restore and check the other two plus the link itself.
        Assert.NotNull(new FileInfo(victim).LinkTarget);
        File.Delete(victim);
        Directory.Move(moved, victim);
        AssertPr42Intact();
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);
    }

    [Fact]
    public async Task A_link_planted_in_the_snapshot_pointing_at_a_sibling_PR_or_outside_is_unlinked_not_followed()
    {
        RequireSymlinks();
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();
        string outside = Path.Combine(_tree.Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "keep");
        string snapshotInner = Path.Combine(SnapshotDirectory, "context");
        Directory.CreateDirectory(snapshotInner);
        Directory.CreateSymbolicLink(Path.Combine(SnapshotDirectory, "to-sibling"), SiblingSnapshot);
        Directory.CreateSymbolicLink(Path.Combine(SnapshotDirectory, "to-outside"), outside);
        File.CreateSymbolicLink(Path.Combine(SnapshotDirectory, "file-to-outside"), Path.Combine(outside, "precious.txt"));
        Directory.CreateSymbolicLink(Path.Combine(snapshotInner, "deep-to-sibling-stories"), SiblingStories);
        Directory.CreateSymbolicLink(Path.Combine(snapshotInner, "dangling"), Path.Combine(_tree.Root, "nope"));
        Directory.CreateSymbolicLink(Path.Combine(StoriesDirectory, "to-sibling-reviews"), SiblingReviews);
        Directory.CreateSymbolicLink(Path.Combine(ReviewsDirectory, "to-raw-root"), _raw);
        Directory.CreateSymbolicLink(Path.Combine(ReviewsDirectory, "to-parent-repo"), Path.GetDirectoryName(ReviewsDirectory)!);

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(Directory.Exists(SnapshotDirectory) || Directory.Exists(StoriesDirectory) || Directory.Exists(ReviewsDirectory));
        Assert.True(File.Exists(Path.Combine(outside, "precious.txt")));
        AssertSiblingIntact();
    }

    [Fact]
    public async Task A_symlinked_lock_file_is_not_followed_or_deleted_and_removal_fails_closed()
    {
        RequireSymlinks();
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        string outside = Path.Combine(_tree.Root, "lock-target.txt");
        File.WriteAllText(outside, "keep");
        File.CreateSymbolicLink(ContextLockFile, outside);

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);
        string raw = await RawAsync(response);

        Assert.True(response.StatusCode is HttpStatusCode.InternalServerError or HttpStatusCode.OK, response.StatusCode.ToString());
        Assert.Equal("keep", File.ReadAllText(outside));
        AssertNoLeak(raw, _tree.Root, "lock-target", "symbolic");
        if (response.StatusCode == HttpStatusCode.InternalServerError)
        {
            // Failed closed: nothing deleted at all.
            AssertPr42Intact();
        }
    }

    [Fact]
    public async Task A_symlinked_root_is_treated_per_the_design()
    {
        // Design (landing-page.md, PrRemoval summary): "a root that is a link refuses the whole removal". The command hands the server canonical
        // roots, so this only matters if a root is swapped for a link while serving.
        RequireSymlinks();
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        string realReviews = Path.Combine(_tree.Root, "real-reviews");
        Directory.Move(_reviews, realReviews);
        Directory.CreateSymbolicLink(_reviews, realReviews);

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(File.Exists(Path.Combine(realReviews, "example-org", "example-repo", "42", "progress.json")));
        Assert.True(Directory.Exists(SnapshotDirectory));
    }

    [Fact]
    public async Task A_link_swapped_in_at_any_time_is_refused_or_removed_as_a_link_and_never_followed()
    {
        // TOCTOU stress: while remove runs, a thread flips the stories repo directory between a real directory and a link to an
        // outside directory. Removal works by no-follow directory handles, so the outside directory must survive every time.
        RequireSymlinks();
        string cookie = await LoginAsync();
        string outside = Path.Combine(_tree.Root, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "42", "nested"));
        File.WriteAllText(Path.Combine(outside, "42", "precious.txt"), "keep");
        File.WriteAllText(Path.Combine(outside, "42", "nested", "precious2.txt"), "keep");
        string repoDir = Path.Combine(_stories, "example-org", "example-repo");
        string parked = Path.Combine(_tree.Root, "parked-repo");

        for (int round = 0; round < 60; round++)
        {
            // A tree worth deleting: the snapshot, the story, more files, a nested directory and an inner link.
            Directory.CreateDirectory(repoDir);
            if (!Directory.Exists(SnapshotDirectory))
            {
                WriteSnapshot();
            }

            WriteStory("story.json", ExampleStory());
            Directory.CreateDirectory(Path.Combine(StoriesDirectory, "sub", "deeper"));
            for (int f = 0; f < 20; f++)
            {
                File.WriteAllText(Path.Combine(StoriesDirectory, "sub", "deeper", $"f{f}.json"), "{}");
            }

            if (new FileInfo(Path.Combine(StoriesDirectory, "inner-link")).LinkTarget is null)
            {
                Directory.CreateSymbolicLink(Path.Combine(StoriesDirectory, "inner-link"), outside);
            }

            using var stop = new CancellationTokenSource();
            Task flipper = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        Directory.Move(repoDir, parked);
                        Directory.CreateSymbolicLink(repoDir, outside);
                        Thread.Sleep(1);
                        File.Delete(repoDir);
                        Directory.Move(parked, repoDir);
                    }
                    catch (IOException)
                    {
                        // Lost a race with the server: fine.
                    }
                }
            }, TestContext.Current.CancellationToken);

            await PostAsync(cookie, Confirm42, RemoveUrl);
            await stop.CancelAsync();
            await flipper;

            if (new FileInfo(repoDir).LinkTarget is not null)
            {
                File.Delete(repoDir);
            }

            // A completed removal prunes the emptied owner directory; put the parent back.
            Directory.CreateDirectory(Path.GetDirectoryName(repoDir)!);
            if (!Directory.Exists(repoDir) && Directory.Exists(parked))
            {
                Directory.Move(parked, repoDir);
            }

            Assert.True(File.Exists(Path.Combine(outside, "42", "precious.txt")) && File.Exists(Path.Combine(outside, "42", "nested", "precious2.txt")), $"round {round}: a link swapped in mid-removal was followed and the outside directory was deleted");
        }
    }

    // ---- partial failure (permission) ----

    [Fact]
    public async Task A_read_only_subdirectory_in_the_stories_tree_fails_cleanly_with_no_paths_and_a_retry_completes()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || IsRootUser, "Needs POSIX directory permissions and a non-root user (root ignores them).");
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();
        string locked = Path.Combine(StoriesDirectory, "locked");
        Directory.CreateDirectory(locked);
        File.WriteAllText(Path.Combine(locked, "f.json"), "{}");
        Chmod(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);
            string raw = await RawAsync(response);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal("remove-failed", JsonNode.Parse(raw)!["error"]!.GetValue<string>());
            AssertNoLeak(raw, _tree.Root, "locked", "f.json");
            AssertSiblingIntact();
            // Contract: a failed removal must not leave the PR half removed in a way the user cannot finish.
            // Review marks are deleted last, so a failure in stories must leave them intact.
            Assert.True(File.Exists(ProgressFile), "reviews were deleted although the stories deletion failed");
        }
        finally
        {
            Chmod(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        HttpResponseMessage retry = await PostAsync(cookie, Confirm42, RemoveUrl);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.False(Directory.Exists(StoriesDirectory) || Directory.Exists(ReviewsDirectory) || Directory.Exists(SnapshotDirectory));
        AssertSiblingIntact();
    }

    [Fact]
    public async Task A_read_only_subdirectory_in_the_snapshot_fails_before_anything_else_is_deleted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || IsRootUser, "Needs POSIX directory permissions and a non-root user (root ignores them).");
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        string locked = Path.Combine(SnapshotDirectory, "locked");
        Directory.CreateDirectory(locked);
        File.WriteAllText(Path.Combine(locked, "f"), "x");
        Chmod(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);
            string raw = await RawAsync(response);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            AssertNoLeak(raw, _tree.Root, "locked");
            Assert.True(Directory.Exists(StoriesDirectory), "stories deleted though the snapshot failed");
            Assert.True(File.Exists(ProgressFile), "reviews deleted though the snapshot failed");
        }
        finally
        {
            Chmod(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);
        Assert.False(Directory.Exists(SnapshotDirectory));
    }

    [Fact]
    public async Task A_read_only_repo_parent_fails_without_a_path_in_the_response()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || IsRootUser, "Needs POSIX directory permissions and a non-root user (root ignores them).");
        string cookie = await LoginAsync();
        string repoDir = Path.Combine(_stories, "example-org", "example-repo");
        Chmod(repoDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);
            string raw = await RawAsync(response);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            AssertNoLeak(raw, _tree.Root, "example-repo");
        }
        finally
        {
            Chmod(repoDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);
    }

    [Fact]
    public async Task A_FIFO_inside_the_tree_does_not_hang_the_removal()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsLinux(), "mkfifo is POSIX only.");
        string cookie = await LoginAsync();
        string fifo = Path.Combine(StoriesDirectory, "pipe.json");
        var mk = Process.Start(new ProcessStartInfo("mkfifo", fifo) { RedirectStandardError = true })!;
        await mk.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.SkipWhen(mk.ExitCode != 0, "mkfifo is not available.");

        Task<HttpResponseMessage> request = PostAsync(cookie, Confirm42, RemoveUrl);
        Task done = await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));

        Assert.Same(request, done);
        Assert.Equal(HttpStatusCode.OK, (await request).StatusCode);
        Assert.False(Directory.Exists(StoriesDirectory));
    }

    // ---- size, bodies, logs ----

    [Fact]
    public async Task A_large_tree_is_removed_in_bounded_time_and_the_story_count_counts_only_top_level_json_files()
    {
        string cookie = await LoginAsync();
        for (int i = 0; i < 300; i++)
        {
            File.WriteAllText(Path.Combine(StoriesDirectory, $"s{i}.json"), "{}");
        }

        for (int d = 0; d < 20; d++)
        {
            for (int f = 0; f < 50; f++)
            {
                _tree.WriteFile(Path.Combine(SnapshotDirectory, "context", $"d{d}", $"f{f}.txt"), "x");
                _tree.WriteFile(Path.Combine(StoriesDirectory, $"nested{d}", $"f{f}.json"), "{}");
            }
        }

        File.WriteAllText(Path.Combine(StoriesDirectory, "notes.txt"), "not a story");
        var clock = Stopwatch.StartNew();
        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);
        clock.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
        // 300 + the original story.json; nested and .txt files are not counted.
        Assert.Equal(301, (await JsonAsync(response))["removed"]!["stories"]!.GetValue<int>());
        Assert.False(Directory.Exists(StoriesDirectory) || Directory.Exists(SnapshotDirectory));
    }

    [Fact]
    public async Task Every_remove_response_is_small_json_without_the_root_a_path_separator_run_or_exception_text()
    {
        string cookie = await LoginAsync();
        string[] bodies = [Confirm42, Confirm43, "{}", "nope", """{"confirm":"x"}"""];
        foreach (string body in bodies)
        {
            HttpResponseMessage response = await PostAsync(cookie, body, RemoveUrl);
            string raw = await RawAsync(response);
            Assert.StartsWith("application/json", response.Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);
            Assert.True(raw.Length < 200, raw);
            AssertNoLeak(raw, _tree.Root, "/example-org", "fixtures", "stories/", "reviews/", Path.DirectorySeparatorChar.ToString());
            _ = JsonNode.Parse(raw);
        }
    }

    [Fact]
    public async Task Hostile_request_input_never_appears_in_the_response_or_in_stderr_and_stdout()
    {
        string cookie = await LoginAsync();
        TextWriter oldOut = Console.Out;
        TextWriter oldErr = Console.Error;
        using var captureOut = new StringWriter();
        using var captureErr = new StringWriter();
        Console.SetOut(captureOut);
        Console.SetError(captureErr);
        string combined;
        try
        {
            string marker = "ZZ-MARKER-ZZ";
            string[] paths =
            [
                $"/api/pr/{marker}/example-repo/42/remove",
                $"/api/pr/example-org/{marker}/42/remove",
                $"/api/pr/example-org/example-repo/42/remove?q={marker}",
                $"/api/pr/{marker}/example-repo/42/remove/x",
            ];
            var bodies = new List<string>();
            foreach (string p in paths)
            {
                HttpResponseMessage r = await PostAsync(cookie, $$"""{"confirm":"{{marker}}"}""", p);
                bodies.Add(await RawAsync(r));
            }

            HttpResponseMessage nf = await PostAsync(cookie, $$"""{"confirm":"{{marker}}/example-repo#42"}""", $"/api/pr/{marker}/example-repo/42/remove");
            bodies.Add(await RawAsync(nf));
            HttpResponseMessage nothing = await PostAsync(cookie, $$"""{"confirm":"example-org/{{marker}}#42"}""", $"/api/pr/example-org/{marker}/42/remove");
            bodies.Add(await RawAsync(nothing));
            await Task.Delay(100, TestContext.Current.CancellationToken);
            combined = string.Concat(bodies) + captureOut + captureErr;
        }
        finally
        {
            Console.SetOut(oldOut);
            Console.SetError(oldErr);
        }

        Assert.DoesNotContain("ZZ-MARKER-ZZ", combined, StringComparison.Ordinal);
        Assert.DoesNotContain(_tree.Root, combined, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_remove_for_an_unknown_PR_never_touches_a_known_one_whatever_the_confirm()
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        MakeSibling();
        string[] before = SnapshotTree();

        foreach (string n in new[] { "1", "41", "420", "4", "0", "999999999" })
        {
            HttpResponseMessage r = await PostAsync(cookie, $$"""{"confirm":"example-org/example-repo#{{n}}"}""", $"/api/pr/example-org/example-repo/{n}/remove");
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("not-found", (await JsonAsync(r))["status"]!.GetValue<string>());
        }

        foreach (string repo in new[] { "example-repo2", "Example-Repo", "example-rep", "example", "example-repo-" })
        {
            HttpResponseMessage r = await PostAsync(cookie, $$"""{"confirm":"example-org/{{repo}}#42"}""", $"/api/pr/example-org/{repo}/42/remove");
            // Case variants resolve on a case-insensitive file system (macOS default): refused (500) rather than deleting the differently cased PR.
            Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.InternalServerError, $"{repo} {r.StatusCode}");
        }

        Assert.Equal(before, SnapshotTree());
    }

    [Fact]
    public async Task A_name_longer_than_the_grammar_allows_is_not_routed()
    {
        string cookie = await LoginAsync();
        string longName = new('a', 101);
        string[] before = SnapshotTree();

        HttpResponseMessage response = await PostAsync(cookie, $$"""{"confirm":"{{longName}}/example-repo#42"}""", $"/api/pr/{longName}/example-repo/42/remove");

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, SnapshotTree());

        string max = new('a', 100);
        HttpResponseMessage atLimit = await PostAsync(cookie, $$"""{"confirm":"{{max}}/example-repo#42"}""", $"/api/pr/{max}/example-repo/42/remove");
        Assert.Equal(HttpStatusCode.NotFound, atLimit.StatusCode);
        Assert.Equal(before, SnapshotTree());
    }
}
