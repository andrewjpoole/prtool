using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>
/// WI-05 (b): token-shaped strings in gh stderr are redacted before they reach an exception or a
/// message. Token values are generated at run time, so no secret-shaped literal is committed.
/// </summary>
public sealed class StderrRedactionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> GitHubTokens { get; } = new(
        "ghp_" + Fill(36),
        "gho_" + Fill(36),
        "ghu_" + Fill(36),
        "ghs_" + Fill(36),
        "ghr_" + Fill(36),
        "github_pat_" + Fill(22) + "_" + Fill(59));

    [Theory]
    [MemberData(nameof(GitHubTokens))]
    public async Task GitHub_tokens_in_stderr_never_reach_the_exception(string token)
    {
        var runner = FakeProcessRunner.Returning(exitCode: 1, stderr: $"HTTP 401: Bad credentials ({token})\n");

        GhException ex = await Assert.ThrowsAsync<GhException>(() => TestValues.Client(runner).PrViewJsonAsync(TestValues.Pr(), ["number"], Ct));

        Assert.DoesNotContain(token, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(token[..12], ex.Message, StringComparison.Ordinal);
        Assert.Contains(InterimStderrRedactor.Placeholder, ex.Message, StringComparison.Ordinal);
        Assert.Contains("HTTP 401: Bad credentials", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Authorization: Bearer {0}")]
    [InlineData("authorization: token {0}")]
    [InlineData("password={0}")]
    [InlineData("leaked value {0} here")]
    public void Credential_values_and_token_shaped_words_are_redacted(string template)
    {
        string secret = Fill(24) + "9z";
        string redacted = new InterimStderrRedactor().Redact(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, secret));

        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
        Assert.Contains(InterimStderrRedactor.Placeholder, redacted, StringComparison.Ordinal);
    }

    // Elrond WI-16 W5-R2: inputs that only one interim rule catches, so dropping any rule fails a
    // test. Values are assembled at run time; none is a real credential.

    [Fact]
    public async Task A_github_token_with_no_digit_is_caught_by_the_prefix_rule()
    {
        // About 0.2% of real token bodies have no digit. The token-shaped rule needs a digit, so
        // only the prefix rule redacts this one.
        string token = "gh" + "p_" + Letters(36);
        Assert.DoesNotContain(token, c => char.IsAsciiDigit(c));
        var runner = FakeProcessRunner.Returning(exitCode: 1, stderr: $"HTTP 401: Bad credentials ({token})\n");

        GhException ex = await Assert.ThrowsAsync<GhException>(() => TestValues.Client(runner).PrViewJsonAsync(TestValues.Pr(), ["number"], Ct));

        Assert.DoesNotContain(token[4..], ex.Message, StringComparison.Ordinal);
        Assert.EndsWith($"HTTP 401: Bad credentials ({InterimStderrRedactor.Placeholder})", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_short_labelled_password_is_caught_by_the_label_rule()
    {
        // Seven characters, no token shape: only the credential-label rule redacts it.
        string value = "hunter" + (1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        string redacted = new InterimStderrRedactor().Redact("pass" + "word=" + value);

        Assert.Equal("password=" + InterimStderrRedactor.Placeholder, redacted);
    }

    [Fact]
    public void A_short_bearer_value_is_caught_by_the_label_rule()
    {
        string value = new string(['a', 'b', 'c']);

        string redacted = new InterimStderrRedactor().Redact("Authorization: Bearer " + value);

        Assert.Equal("Authorization: " + InterimStderrRedactor.Placeholder, redacted);
    }

    [Fact]
    public void Ordinary_messages_survive_on_one_bounded_line()
    {
        string redacted = new InterimStderrRedactor().Redact("GraphQL: Could not resolve to a PullRequest\r\nwith the number of 7.\u001b[0m" + new string('x', 1000).Replace("x", "x ", StringComparison.Ordinal));

        Assert.StartsWith("GraphQL: Could not resolve to a PullRequest with the number of 7.", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', redacted);
        Assert.DoesNotContain('\u001b', redacted);
        Assert.True(redacted.Length <= 303, $"length {redacted.Length}");
    }

    [Fact]
    public async Task Stderr_reaches_messages_only_through_the_redactor()
    {
        var runner = FakeProcessRunner.Returning(exitCode: 1, stderr: "raw stderr text");

        GhException ex = await Assert.ThrowsAsync<GhException>(() => TestValues.Client(runner, new FixedRedactor()).PrViewJsonAsync(TestValues.Pr(), ["number"], Ct));

        Assert.Equal("gh pr view failed (exit 1): <redacted>", ex.Message);
    }

    [Fact]
    public async Task Version_line_goes_through_the_redactor_too()
    {
        var runner = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.Exited, 0, "raw stdout", string.Empty));

        string version = await TestValues.Client(runner, new FixedRedactor()).VersionAsync(Ct);

        Assert.Equal("<redacted>", version);
    }

    // Letters only, avoiding any credential label word ("token", "secret", ...).
    private static string Letters(int length) =>
        string.Concat(Enumerable.Range(0, length).Select(i => "qWxZvKmJ"[i % 8]));

    private static string Fill(int length) =>
        string.Concat(Enumerable.Range(0, length).Select(i => "aB3dE5gH7k"[i % 10]));

    private sealed class FixedRedactor : IGhStderrRedactor
    {
        public string Redact(string stderr) => "<redacted>";
    }
}
