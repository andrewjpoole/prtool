using static PrTooling.Redaction.Tests.Spec.SpecCase;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// WI-R3b: the §3.2 boundary changes of policy 1.1.0 (Faramir's ruling R1, e90104c), extending §8
/// cases 5 and 14. GitHub and Entra tokens have no upper bound and no right boundary; the AWS right
/// boundary is an ASCII class, so a following non-ASCII letter does not hide a key. The WI-R3a
/// residual (over-long tokens left unredacted by <c>{36,255}</c> and <c>{31,34}</c>) is closed here.
/// </summary>
public sealed class ProviderTokenBoundaryTests
{
    [Fact]
    public void Case05_github_token_longer_than_255_characters_is_redacted_whole()
    {
        const int seed = 5101;
        string token = "gh" + "p_" + new FakeSecretFactory(seed).NextAlnum(296);

        AssertOne(seed, "found ", token, string.Empty, RedactionCategories.GitHubToken, Severity.Critical);
    }

    [Fact]
    public void Case05_fine_grained_github_token_longer_than_255_characters_is_redacted_whole()
    {
        const int seed = 5102;
        var f = new FakeSecretFactory(seed);
        string token = "github" + "_pat_" + f.NextAlnum(22) + "_" + f.NextAlnum(260);

        AssertOne(seed, "found ", token, string.Empty, RedactionCategories.GitHubToken, Severity.Critical);
    }

    [Fact]
    public void Case05_github_token_followed_by_a_non_ascii_letter_is_redacted()
    {
        const int seed = 5103;
        string token = new FakeSecretFactory(seed).GitHubToken();

        AssertOne(seed, "found ", token, "é", RedactionCategories.GitHubToken, Severity.Critical);
    }

    [Fact]
    public void Case05_aws_access_key_followed_by_a_non_ascii_letter_is_redacted()
    {
        // AWS has no §8 case of its own; the row sits with the other provider-token boundary rows.
        const int seed = 5104;
        string key = new FakeSecretFactory(seed).AwsAccessKey();

        AssertOne(seed, "aws: ", key, "é", RedactionCategories.AwsAccessKey, Severity.Critical);
    }

    [Theory]
    [InlineData('.')] // a sentence-ending full stop in a PR body
    [InlineData('-')]
    [InlineData('~')]
    public void Case14_entra_secret_followed_by_a_token_character_is_redacted_with_it(char next)
    {
        // "A trailing ./-/~ is redacted with the secret (fail closed)."
        const int seed = 14101;
        string secret = new FakeSecretFactory(seed).EntraSecret();

        AssertOne(seed, "Rotated the secret ", secret + next, " today", RedactionCategories.AzureClientSecret, Severity.Critical);
    }

    [Theory]
    [InlineData('_')]
    [InlineData('-')]
    [InlineData('.')]
    public void Case14_entra_secret_preceded_by_a_token_character_is_redacted(char previous)
    {
        const int seed = 14102;
        string secret = new FakeSecretFactory(seed).EntraSecret();

        AssertOne(seed, "app" + previous, secret, " today", RedactionCategories.AzureClientSecret, Severity.Critical);
    }
}
