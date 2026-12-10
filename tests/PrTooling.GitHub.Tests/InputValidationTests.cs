using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>WI-05: owner/repo#n input validation (schema prRef patterns) and PATH-only gh resolution.</summary>
public sealed class InputValidationTests
{
    [Theory]
    [InlineData("example-org/example-repo#1", "example-org/example-repo", 1)]
    [InlineData("a/b.c_d-e#2147483647", "a/b.c_d-e", 2147483647)]
    [InlineData("Example-Org/Example.Repo#42", "Example-Org/Example.Repo", 42)]
    public void Valid_pull_request_references_parse(string value, string repository, int number)
    {
        Assert.True(PullRequestRef.TryParse(value, out PullRequestRef? reference));
        Assert.Equal(repository, reference.Repository.ToString());
        Assert.Equal(number, reference.Number);
        Assert.Equal(value, reference.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("example-org/example-repo")]
    [InlineData("example-org/example-repo#")]
    [InlineData("example-org/example-repo#0")]
    [InlineData("example-org/example-repo#01")]
    [InlineData("example-org/example-repo#-1")]
    [InlineData("example-org/example-repo#+1")]
    [InlineData("example-org/example-repo#1 ")]
    [InlineData("example-org/example-repo#2147483648")]
    [InlineData("example-org/example-repo#1#2")]
    [InlineData("example-org#1")]
    [InlineData("#1")]
    [InlineData("example-org/example-repo/extra#1")]
    [InlineData("https://github.com/example-org/example-repo/pull/1")]
    [InlineData("-org/example-repo#1")]
    [InlineData("example_org/example-repo#1")]
    [InlineData("example-org/exa mple#1")]
    [InlineData("example-org/..#1")]
    [InlineData("example-org/.#1")]
    [InlineData("example-org/example-repo\n#1")]
    [InlineData("an-owner-name-that-is-forty-one-chars-xyz/r#1")]
    public void Invalid_pull_request_references_are_rejected(string value)
    {
        Assert.False(PullRequestRef.TryParse(value, out _));
    }

    [Fact]
    public void Repository_names_compare_case_insensitively()
    {
        Assert.True(RepositoryName.TryParse("Example-Org/Example-Repo", out RepositoryName? upper));
        Assert.True(RepositoryName.TryParse("example-org/example-repo", out RepositoryName? lower));
        Assert.Equal(lower, upper);
        Assert.Contains(upper, new HashSet<RepositoryName> { lower });
    }

    [Fact]
    public void Gh_is_found_only_in_absolute_path_entries()
    {
        string sep = Path.PathSeparator.ToString();
        string absolute = OperatingSystem.IsWindows() ? @"C:\bin" : "/opt/fake/bin";
        string gh = Path.Combine(absolute, OperatingSystem.IsWindows() ? "gh.exe" : "gh");
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            gh,
            Path.Combine(".", "gh"),
            Path.Combine("relative", "gh"),
            OperatingSystem.IsWindows() ? "gh.exe" : "gh",
        };

        // Empty, "." and relative entries mean the current directory: they are skipped.
        string? resolved = ExecutableResolver.Resolve("gh", string.Join(sep, string.Empty, ".", "relative", absolute), existing.Contains);

        Assert.Equal(gh, resolved);
    }

    [Fact]
    public void Gh_missing_from_path_resolves_to_null()
    {
        Assert.Null(ExecutableResolver.Resolve("gh", null, _ => true));
        Assert.Null(ExecutableResolver.Resolve("gh", string.Join(Path.PathSeparator, ".", "bin"), _ => true));
        Assert.Null(ExecutableResolver.Resolve("gh", OperatingSystem.IsWindows() ? @"C:\bin" : "/opt/fake/bin", _ => false));
    }

    [Theory]
    [InlineData("./gh")]
    [InlineData("bin/gh")]
    [InlineData("..")]
    public void Resolver_accepts_only_a_bare_name(string name)
    {
        Assert.Throws<ArgumentException>(() => ExecutableResolver.Resolve(name, "/usr/bin", _ => true));
    }
}
