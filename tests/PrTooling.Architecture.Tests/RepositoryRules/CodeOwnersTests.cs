using System.Text.RegularExpressions;

namespace PrTooling.Architecture.Tests.RepositoryRules;

/// <summary>M0-plan WI-01 (g): every listed dependency and repository-safety file has a code owner.</summary>
public sealed class CodeOwnersTests
{
    private const string Placeholder = "@OWNER-PENDING-USER-TO-NAME";

    private static readonly string[] RequiredFiles =
    [
        "global.json",
        "Directory.Build.props",
        "Directory.Packages.props",
        "nuget.config",
        ".github/workflows/ci.yml",
        ".gitleaks.toml",
        ".gitignore",
        ".gitattributes",
        ".github/CODEOWNERS",
    ];

    [Fact]
    public void Every_required_file_exists_and_matches_a_codeowners_pattern()
    {
        IReadOnlyList<(Regex Pattern, string Raw)> patterns = ReadPatterns();
        IEnumerable<string> lockFiles = Directory
            .EnumerateFiles(RepoLayout.Root, "packages.lock.json", SearchOption.AllDirectories)
            .Where(p => !RepoLayout.IsBuildOutput(p))
            .Select(p => Path.GetRelativePath(RepoLayout.Root, p).Replace('\\', '/'));

        string[] required = RequiredFiles.Concat(lockFiles).ToArray();
        Assert.Contains(required, f => f.EndsWith("packages.lock.json", StringComparison.Ordinal));

        foreach (string file in required)
        {
            Assert.True(File.Exists(Path.Combine(RepoLayout.Root, file)), $"{file} is missing.");
            Assert.True(patterns.Any(p => p.Pattern.IsMatch(file)), $"{file} matches no .github/CODEOWNERS pattern.");
        }
    }

    [Fact]
    public void Every_pattern_has_an_owner()
    {
        string[] lines = ContentLines();

        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.True(
            line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Any(o => o.StartsWith('@')),
            $"CODEOWNERS line has no owner: {line}"));
    }

    [Fact]
    public void Owner_is_still_the_user_approved_placeholder_until_named()
    {
        // Remove this test when the user names the owner (M0-plan §8).
        Assert.All(ContentLines(), line => Assert.Contains(Placeholder, line, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/global.json", "global.json", true)]
    [InlineData("/global.json", "src/global.json", false)]
    [InlineData("**/packages.lock.json", "src/PrTooling.Core/packages.lock.json", true)]
    [InlineData("**/packages.lock.json", "packages.lock.json", true)]
    [InlineData("/.github/workflows/", ".github/workflows/ci.yml", true)]
    [InlineData("/.github/workflows/", ".github/CODEOWNERS", false)]
    [InlineData("/eng/", "eng/gitleaks.sh", true)]
    public void Pattern_matcher_follows_codeowners_semantics(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, ToRegex(pattern).IsMatch(path));
    }

    private static string[] ContentLines() =>
        File.ReadAllLines(Path.Combine(RepoLayout.Root, ".github", "CODEOWNERS"))
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToArray();

    private static List<(Regex, string)> ReadPatterns() =>
        ContentLines().Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]).Select(p => (ToRegex(p), p)).ToList();

    /// <summary>The subset of gitignore-style CODEOWNERS syntax this repository uses.</summary>
    internal static Regex ToRegex(string pattern)
    {
        bool anchored = pattern.StartsWith('/') || pattern.TrimEnd('/').Contains('/', StringComparison.Ordinal);
        bool directory = pattern.EndsWith('/');
        string body = pattern.Trim('/');

        string regex = Regex.Escape(body)
            .Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal);

        string prefix = anchored ? "^" : "^(?:.*/)?";
        string suffix = directory ? "/.*$" : "(?:/.*)?$";
        return new Regex(prefix + regex + suffix, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
