using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>
/// The fake gh process boundary: records every request and answers from a handler.
/// No test in this project starts a real gh process or talks to GitHub.
/// </summary>
internal sealed class FakeProcessRunner(Func<ProcessRequest, ProcessResult> handler) : IProcessRunner
{
    public List<ProcessRequest> Requests { get; } = [];

    public static FakeProcessRunner Returning(string stdout = "", int exitCode = 0, string stderr = "") =>
        new(_ => new ProcessResult(ProcessOutcome.Exited, exitCode, stdout, stderr));

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(handler(request));
    }
}

internal static class TestValues
{
    /// <summary>Synthetic values only (M0-plan WI-05 (e)); never the template placeholders.</summary>
    public static RepositoryName Allowed { get; } = Parse("example-org/example-repo");

    public static RepositoryName NotAllowed { get; } = Parse("example-org/other-repo");

    public static string GhPath { get; } = OperatingSystem.IsWindows() ? @"C:\tools\gh.exe" : "/opt/fake/bin/gh";

    public static HashSet<RepositoryName> AllowedSet => [Allowed];

    public static GhClient Client(FakeProcessRunner runner, IGhStderrRedactor? redactor = null, string? ghPath = null) =>
        new(runner, new GhOptions(ghPath ?? GhPath, [Allowed]), redactor ?? new InterimStderrRedactor());

    public static PullRequestRef Pr(int number = 7) => new(Allowed, number);

    private static RepositoryName Parse(string value) =>
        RepositoryName.TryParse(value, out RepositoryName? name) ? name : throw new InvalidOperationException(value);
}
