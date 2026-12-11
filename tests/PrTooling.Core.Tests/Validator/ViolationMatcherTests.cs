namespace PrTooling.Core.Tests.Validator;

/// <summary>The WI-10 matching rule, so the WI-04 run of the corpus asserts what the corpus README says.</summary>
public sealed class ViolationMatcherTests
{
    [Fact]
    public void Empty_expectation_matches_only_no_violations()
    {
        Assert.Empty(ViolationMatcher.Mismatches([], []));
        Assert.Equal(["unexpected: INV-COV-1 at ''"], ViolationMatcher.Mismatches([], [new ActualViolation("INV-COV-1", "")]));
    }

    [Fact]
    public void Missing_code_is_reported()
    {
        Assert.Equal(["missing: INV-COV-2"], ViolationMatcher.Mismatches([new ExpectedViolation("INV-COV-2", null)], []));
    }

    [Fact]
    public void Extra_code_is_reported_even_when_expected_codes_are_present()
    {
        IReadOnlyList<string> problems = ViolationMatcher.Mismatches(
            [new ExpectedViolation("INV-LNK-1", null)],
            [new ActualViolation("INV-LNK-1", "/comments/0/links/0"), new ActualViolation("INV-LNK-2", "/comments/0/bodyMarkdown")]);

        Assert.Equal(["unexpected: INV-LNK-2 at '/comments/0/bodyMarkdown'"], problems);
    }

    [Fact]
    public void Code_without_pointer_matches_any_pointer_and_any_count()
    {
        Assert.Empty(ViolationMatcher.Mismatches(
            [new ExpectedViolation("INV-GRP-3", null)],
            [new ActualViolation("INV-GRP-3", "/groups/3/parentId"), new ActualViolation("INV-GRP-3", "/groups/4/parentId")]));
    }

    [Fact]
    public void Pointer_must_match_when_given()
    {
        Assert.Empty(ViolationMatcher.Mismatches(
            [new ExpectedViolation("INV-COV-5", "/changes/3/selection/1")],
            [new ActualViolation("INV-COV-5", "/changes/3/selection/1")]));

        Assert.Equal(
            ["pointer: INV-COV-5 expected at '/changes/3/selection/1', reported at '/changes/3/selection/0'"],
            ViolationMatcher.Mismatches(
                [new ExpectedViolation("INV-COV-5", "/changes/3/selection/1")],
                [new ActualViolation("INV-COV-5", "/changes/3/selection/0")]));
    }

    [Fact]
    public void Empty_pointer_is_a_pointer_not_a_wildcard()
    {
        // INV-COV-1 uses pointer "" (README §9); "" must not match "/changes/0".
        Assert.NotEmpty(ViolationMatcher.Mismatches(
            [new ExpectedViolation("INV-COV-1", "")],
            [new ActualViolation("INV-COV-1", "/changes/0")]));
    }
}
