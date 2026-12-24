using System.Diagnostics;

namespace PrTooling.GitHub.Tests;

/// <summary>WI-05 (c): the gh.invoke span carries the subcommand, exit code and duration, and no content.</summary>
public sealed class GhTelemetryTests
{
    private static readonly string[] AllowedTags =
        [GitHubTelemetry.SubcommandTag, GitHubTelemetry.ExitCodeTag, GitHubTelemetry.DurationTag, GitHubTelemetry.OutcomeTag];

    [Fact]
    public async Task Gh_invoke_span_has_subcommand_exit_code_and_duration_only()
    {
        const string stdoutContent = "diff --git a/secret.txt b/secret.txt";
        const string stderrContent = "warning: something about example-org";
        var runner = FakeProcessRunner.Returning(stdout: stdoutContent, exitCode: 0, stderr: stderrContent);

        List<Activity> spans = await CaptureAsync(() => TestValues.Client(runner).PrViewJsonAsync(TestValues.Pr(), ["number"], TestContext.Current.CancellationToken));

        Activity span = Assert.Single(spans);
        Assert.Equal("gh.invoke", span.OperationName);
        Assert.Equal("pr view", span.GetTagItem(GitHubTelemetry.SubcommandTag));
        Assert.Equal(0, span.GetTagItem(GitHubTelemetry.ExitCodeTag));
        Assert.IsType<double>(span.GetTagItem(GitHubTelemetry.DurationTag));
        Assert.Equal("ok", span.GetTagItem(GitHubTelemetry.OutcomeTag));
        AssertNoContent(span, stdoutContent, stderrContent);
    }

    [Fact]
    public async Task Failed_and_refused_calls_are_recorded_without_content()
    {
        var failing = FakeProcessRunner.Returning(exitCode: 2, stderr: "some stderr text");
        List<Activity> failed = await CaptureAsync(async () =>
        {
            await Assert.ThrowsAsync<GhException>(() => TestValues.Client(failing).PrViewJsonAsync(TestValues.Pr(), ["number"], TestContext.Current.CancellationToken));
        });
        List<Activity> refused = await CaptureAsync(async () =>
        {
            await Assert.ThrowsAsync<GhException>(() => TestValues.Client(FakeProcessRunner.Returning())
                .InvokeAsync(["pr", "merge", "7", "--repo", "example-org/example-repo"], TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
        });

        Activity failedSpan = Assert.Single(failed);
        Assert.Equal(2, failedSpan.GetTagItem(GitHubTelemetry.ExitCodeTag));
        Assert.Equal("failed", failedSpan.GetTagItem(GitHubTelemetry.OutcomeTag));
        Assert.Equal(ActivityStatusCode.Error, failedSpan.Status);
        AssertNoContent(failedSpan, "some stderr text");

        Activity refusedSpan = Assert.Single(refused);
        Assert.Equal("refused", refusedSpan.GetTagItem(GitHubTelemetry.SubcommandTag));
        Assert.Equal("refused", refusedSpan.GetTagItem(GitHubTelemetry.OutcomeTag));
        Assert.Null(refusedSpan.GetTagItem(GitHubTelemetry.ExitCodeTag));
        AssertNoContent(refusedSpan, "merge");
    }

    private static void AssertNoContent(Activity span, params string[] content)
    {
        Assert.All(span.TagObjects, tag => Assert.Contains(tag.Key, AllowedTags));
        string all = string.Join('|', span.TagObjects.Select(t => $"{t.Key}={t.Value}")) + span.DisplayName + span.StatusDescription;
        Assert.DoesNotContain("example-org", all, StringComparison.Ordinal);
        Assert.DoesNotContain("example-repo", all, StringComparison.Ordinal);
        Assert.DoesNotContain("--repo", all, StringComparison.Ordinal);
        foreach (string item in content)
        {
            Assert.DoesNotContain(item, all, StringComparison.Ordinal);
        }
    }

    /// <summary>Collects gh.invoke spans that belong to this test's trace only (tests run in parallel).</summary>
    private static async Task<List<Activity>> CaptureAsync(Func<Task> action)
    {
        var spans = new List<Activity>();
        using var parent = new Activity("test-root");
        parent.SetIdFormat(ActivityIdFormat.W3C);
        parent.Start();
        ActivityTraceId traceId = parent.TraceId;

        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == GitHubTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
                options.Parent.TraceId == traceId ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    lock (spans)
                    {
                        spans.Add(activity);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        await action();
        parent.Stop();
        return spans;
    }
}
