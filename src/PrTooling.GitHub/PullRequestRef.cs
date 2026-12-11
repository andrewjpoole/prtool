using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PrTooling.GitHub;

/// <summary>
/// User input of the form <c>owner/repo#n</c> (M0-plan WI-05). Owner and repo use the schema's
/// <c>prRef</c> patterns; n is a positive decimal integer with no sign, leading zero or whitespace.
/// </summary>
public sealed record PullRequestRef(RepositoryName Repository, int Number)
{
    public static bool TryParse(string? value, [NotNullWhen(true)] out PullRequestRef? reference)
    {
        reference = null;
        if (value is null)
        {
            return false;
        }

        int hash = value.LastIndexOf('#');
        if (hash <= 0 || hash == value.Length - 1)
        {
            return false;
        }

        string digits = value[(hash + 1)..];
        if (digits[0] == '0' || !digits.All(char.IsAsciiDigit)
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            || number < 1)
        {
            return false;
        }

        if (!RepositoryName.TryParse(value[..hash], out RepositoryName? repository))
        {
            return false;
        }

        reference = new PullRequestRef(repository, number);
        return true;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Repository}#{Number}");
}
