using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PrTooling.GitHub;

/// <summary>
/// A GitHub <c>owner/repo</c>, validated with the <c>prRef</c> owner and repo patterns of
/// docs/schema/prstory.v1.schema.json. Comparison is case-insensitive, as on GitHub.
/// </summary>
public sealed partial record RepositoryName
{
    private RepositoryName(string owner, string repo)
    {
        Owner = owner;
        Repo = repo;
    }

    public string Owner { get; }

    public string Repo { get; }

    /// <summary>
    /// Parses exactly <c>owner/repo</c>: one slash, no scheme, host, whitespace or other characters.
    /// <c>.</c> and <c>..</c> are refused as repository names because they are path segments.
    /// </summary>
    public static bool TryParse(string? value, [NotNullWhen(true)] out RepositoryName? name)
    {
        name = null;
        if (value is null)
        {
            return false;
        }

        int slash = value.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0 || value.IndexOf('/', slash + 1) >= 0)
        {
            return false;
        }

        string owner = value[..slash];
        string repo = value[(slash + 1)..];
        if (!OwnerPattern().IsMatch(owner) || !RepoPattern().IsMatch(repo) || repo is "." or "..")
        {
            return false;
        }

        name = new RepositoryName(owner, repo);
        return true;
    }

    public bool Equals(RepositoryName? other) =>
        other is not null
        && string.Equals(Owner, other.Owner, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Repo, other.Repo, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.OrdinalIgnoreCase.GetHashCode(Owner),
        StringComparer.OrdinalIgnoreCase.GetHashCode(Repo));

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Owner}/{Repo}");

    // prstory.v1.schema.json $defs.prRef.properties.owner / .repo. \z, not $, so a trailing newline fails.
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\z", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerPattern();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RepoPattern();
}
