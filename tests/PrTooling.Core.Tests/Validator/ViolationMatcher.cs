namespace PrTooling.Core.Tests.Validator;

/// <summary>One violation: a code and an RFC 6901 pointer (README §9). Pointer is null when the expectation does not pin it.</summary>
internal sealed record ExpectedViolation(string Code, string? Pointer);

/// <summary>A violation the validator reported.</summary>
internal sealed record ActualViolation(string Code, string Pointer);

/// <summary>
/// The WI-10 matching rule (fixtures/synthetic/validator/README.md): the distinct reported codes equal the
/// expected codes, and every expected pointer is matched by a reported violation with the same code.
/// Counts per code are not compared.
/// </summary>
internal static class ViolationMatcher
{
    /// <summary>Returns an empty list when the actual violations satisfy the expectation, otherwise one line per problem.</summary>
    public static IReadOnlyList<string> Mismatches(IReadOnlyCollection<ExpectedViolation> expected, IReadOnlyCollection<ActualViolation> actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        var problems = new List<string>();
        var expectedCodes = expected.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
        var actualCodes = actual.Select(a => a.Code).ToHashSet(StringComparer.Ordinal);

        foreach (string code in expectedCodes.Except(actualCodes).Order(StringComparer.Ordinal))
        {
            problems.Add($"missing: {code}");
        }

        foreach (string code in actualCodes.Except(expectedCodes).Order(StringComparer.Ordinal))
        {
            problems.Add($"unexpected: {code} at {string.Join(", ", actual.Where(a => a.Code == code).Select(a => $"'{a.Pointer}'"))}");
        }

        foreach (ExpectedViolation e in expected.Where(e => e.Pointer is not null))
        {
            if (actualCodes.Contains(e.Code) && !actual.Any(a => a.Code == e.Code && a.Pointer == e.Pointer))
            {
                problems.Add($"pointer: {e.Code} expected at '{e.Pointer}', reported at {string.Join(", ", actual.Where(a => a.Code == e.Code).Select(a => $"'{a.Pointer}'"))}");
            }
        }

        return problems;
    }
}
