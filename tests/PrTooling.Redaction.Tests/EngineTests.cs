using System.Security.Cryptography;
using System.Text;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// WI-R1 engine behaviour beyond the numbered §8 cases: fail closed, limits, merging, diff-aware
/// records, scan-only mode, the key type, value-free records and the known-public allowlist.
/// </summary>
public sealed class EngineTests
{
    [Fact]
    public void Input_over_20_MiB_is_rejected_without_quoting_it()
    {
        string marker = new FakeSecretFactory(1).NextAlnum(24);
        string big = marker + "\n" + new string('x', RedactionPolicy.MaxInputBytes);

        var ex = Assert.Throws<RedactionException>(() => Redactor().Redact(big, File()));
        Assert.DoesNotContain(marker, ex.Message, StringComparison.Ordinal);
        Assert.Null(ex.InnerException);
        Assert.Throws<RedactionException>(() => Redactor().Scan(big, File()));
        Assert.Throws<RedactionException>(() => Redactor().ExcludeFiles(big));
    }

    [Fact]
    public void Multibyte_input_is_capped_by_utf8_bytes()
    {
        // 7 Mi chars of a 3-byte character: under 20 Mi chars, over 20 MiB of UTF-8.
        string big = new('€', 7 * 1024 * 1024);
        Assert.Throws<RedactionException>(() => Redactor().Redact(big, File()));
    }

    [Fact]
    public void Internal_fault_fails_closed_with_a_redaction_exception_that_quotes_nothing()
    {
        string token = new FakeSecretFactory(2).GitHubToken();
        RedactionKey key = KeyA();
        var redactor = new Redactor(key);
        key.Dispose();

        var ex = Assert.Throws<RedactionException>(() => redactor.Redact($"t = {token}", File()));
        Assert.DoesNotContain(token, ex.Message, StringComparison.Ordinal);
        Assert.Null(ex.InnerException);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(64)]
    public void Key_of_the_wrong_length_fails_closed_without_stating_the_length(int length)
    {
        var ex = Assert.Throws<RedactionException>(() => RedactionKey.FromBytes(new byte[length]));
        Assert.DoesNotContain(length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Key_never_shows_its_bytes()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(RedactionKey.KeySizeBytes);
        using RedactionKey key = RedactionKey.FromBytes(bytes);

        Assert.Equal(nameof(RedactionKey), key.ToString());
        Assert.DoesNotContain(key.GetType().GetProperties(), p => p.PropertyType == typeof(byte[]) || p.Name.Contains("Length", StringComparison.Ordinal));
    }

    [Fact]
    public void Ephemeral_keys_differ_from_each_other()
    {
        string token = new FakeSecretFactory(3).GitHubToken();
        using RedactionKey a = RedactionKey.CreateEphemeral();
        using RedactionKey b = RedactionKey.CreateEphemeral();

        Assert.NotEqual(new Redactor(a).Redact(token, File()).Text, new Redactor(b).Redact(token, File()).Text);
    }

    [Fact]
    public void Scan_only_returns_the_records_of_redact_mode()
    {
        var fakes = new FakeSecretFactory(4);
        string diff = AddedFileDiff("src/A.cs", [$"var a = \"{fakes.GitHubToken()}\";", "ok", $"Authorization: Bearer {fakes.NextAlnum(30)}"]);

        Assert.Equal(Redactor().Redact(diff, Diff).Records, Redactor().Scan(diff, Diff));
        Assert.Equal(2, Redactor().Scan(diff, Diff).Count);
    }

    [Fact]
    public void Scan_only_returns_every_record_kind_of_redact_mode()
    {
        // Every detector, block, limit, exclusion and known-public record: scan mode must drop none.
        var fakes = new FakeSecretFactory(27);
        string emulatorLike = fakes.StorageKeyShape();
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(emulatorLike)));
        var redactor = new Redactor(KeyA(), new HashSet<string>(StringComparer.Ordinal) { hash });
        string[] lines =
        [
            $"a = \"{fakes.Jwt()}\";", $"b = \"{fakes.GitHubToken()}\";", $"c = \"{fakes.LlmKey()}\";", $"d = \"{fakes.AwsAccessKey()}\";",
            $"e = \"{fakes.WebhookSecret()}\";", $"f = \"{fakes.EntraSecret()}\";", $"g = \"{fakes.StorageKeyShape()}\";", $"h = \"{emulatorLike}\";",
            $"u?sig={fakes.SasSignature()}", $"u?code={fakes.FunctionKey()}", $"Authorization: Bearer {fakes.NextAlnum(30)}", $"amqp://u:{fakes.NextAlnum(12)}@h",
            $"PfxBase64 = \"{fakes.DerBase64()}\"", .. fakes.PemKey(2), fakes.NextAlnum(RedactionPolicy.MaxLineLength + 1),
        ];
        string diff = AddedFileDiff("src/A.cs", lines) + AddedFileDiff("deploy/tls.key", ["x"]);

        IReadOnlyList<RedactionRecord> scanned = redactor.Scan(diff, Diff);

        Assert.Equal(redactor.Redact(diff, Diff).Records, scanned);
        string[] expected =
        [
            RedactionCategories.Jwt, RedactionCategories.GitHubToken, RedactionCategories.LlmApiKey, RedactionCategories.AwsAccessKey,
            RedactionCategories.WebhookSecret, RedactionCategories.AzureClientSecret, RedactionCategories.AzureStorageKey, RedactionCategories.KnownPublic,
            RedactionCategories.AzureSas, RedactionCategories.AzureFunctionKey, RedactionCategories.AuthHeader, RedactionCategories.UrlCredentials,
            RedactionCategories.CertificateBlob, RedactionCategories.PrivateKey, RedactionCategories.Unscannable, RedactionCategories.ExcludedFile,
        ];
        Assert.Equal(expected, scanned.Select(r => r.Category).Distinct());
    }

    [Fact]
    public void Records_never_carry_the_value()
    {
        var fakes = new FakeSecretFactory(5);
        string[] secrets = [fakes.GitHubToken(), fakes.LlmKey(), fakes.Jwt(), fakes.StorageKeyShape()];
        string text = string.Join('\n', secrets.Select(s => $"v = \"{s}\""));

        RedactedText result = RedactFile(text);

        Assert.Equal(4, result.Records.Count);
        foreach (RedactionRecord record in result.Records)
        {
            foreach (string secret in secrets)
            {
                Assert.DoesNotContain(secret, record.ToString(), StringComparison.Ordinal);
                Assert.DoesNotContain(secret[..8], record.ToString(), StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData(typeof(RedactionRecord))]
    [InlineData(typeof(SecretFinding))]
    [InlineData(typeof(ExcludedFile))]
    [InlineData(typeof(RedactedText))]
    [InlineData(typeof(RedactionContext))]
    public void No_type_has_a_value_prefix_suffix_length_or_hash_member(Type type)
    {
        string[] forbidden = ["Value", "Prefix", "Suffix", "Length", "Hash", "Secret", "Raw"];
        string[] members = type.GetProperties().Select(p => p.Name).Where(n => n != "Text").ToArray();

        Assert.DoesNotContain(members, n => forbidden.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Overlapping_spans_merge_into_one_placeholder_with_the_higher_severity()
    {
        string token = new FakeSecretFactory(6).GitHubToken();
        RedactedText result = RedactFile($"Authorization: Bearer {token}", "r.http");

        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal(RedactionCategories.GitHubToken, record.Category);
        Assert.Equal(Severity.Critical, record.Severity);
        Assert.Equal($"Authorization: Bearer [[REDACTED:GITHUB_TOKEN:{record.PlaceholderId}]]", result.Text);
    }

    [Fact]
    public void Equal_severity_overlap_is_won_by_the_earlier_detector()
    {
        string jwt = new FakeSecretFactory(7).Jwt();
        RedactionRecord record = Assert.Single(RedactFile($"Authorization: Bearer {jwt}", "r.http").Records);

        Assert.Equal(RedactionCategories.Jwt, record.Category);
        Assert.Equal(Severity.High, record.Severity);
    }

    [Fact]
    public void Separate_secrets_on_one_line_get_separate_placeholders_with_their_own_ids()
    {
        var fakes = new FakeSecretFactory(8);
        string text = $"a={fakes.GitHubToken()} b={fakes.AwsAccessKey()} c={fakes.GitHubToken()}";

        RedactedText result = RedactFile(text);

        Assert.Equal([RedactionCategories.GitHubToken, RedactionCategories.AwsAccessKey, RedactionCategories.GitHubToken], Categories(result.Text));
        Assert.Equal(3, result.Records.Select(r => r.PlaceholderId).Distinct().Count());
        Assert.Matches(@"^a=\[\[[^\]]+\]\] b=\[\[[^\]]+\]\] c=\[\[[^\]]+\]\]$", result.Text);
    }

    [Fact]
    public void A_token_whose_boundary_appears_only_after_a_neighbour_is_redacted_is_still_redacted()
    {
        // Regression (found by the case 31 property): the AWS key's trailing \b fails against the
        // JWT's first letter; once the JWT becomes a placeholder the boundary exists. Detection runs
        // to a fixpoint so both are redacted in one pass and a second pass changes nothing.
        var fakes = new FakeSecretFactory(15);
        string text = "k=" + fakes.AwsAccessKey() + fakes.Jwt();

        RedactedText once = RedactFile(text);

        Assert.Equal([RedactionCategories.AwsAccessKey, RedactionCategories.Jwt], Categories(once.Text));
        Assert.Equal(once.Text, RedactFile(once.Text).Text);
        Assert.Equal(2, once.Records.Count);
        foreach (RedactionRecord r in once.Records)
        {
            Assert.Equal($"[[REDACTED:{r.Category}:{r.PlaceholderId}]]", once.Text[(r.StartCol - 1)..(r.EndCol - 1)]);
        }
    }

    [Fact]
    public void Records_are_diff_aware_and_columns_are_in_redacted_coordinates()
    {
        var fakes = new FakeSecretFactory(9);
        string removed = fakes.GitHubToken();
        string added = fakes.LlmKey();
        string context = fakes.AwsAccessKey();
        string diff = string.Join('\n',
            "diff --git a/src/Old.cs b/src/New.cs",
            "similarity index 90%",
            "rename from src/Old.cs",
            "rename to src/New.cs",
            "index 1111111..2222222 100644",
            "--- a/src/Old.cs",
            "+++ b/src/New.cs",
            $"@@ -20,2 +30,2 @@ const string K = \"{context}\";",
            $"-var a = \"{removed}\";",
            $"+var a = \"{added}\";",
            " }");

        RedactedText result = Redactor().Redact(diff, Diff);
        string[] output = Lines(result.Text);

        Assert.Equal(3, result.Records.Count);
        RedactionRecord header = result.Records[0];
        Assert.Equal((8, "src/New.cs", DiffSide.Head, (int?)null, DiffChange.Context), (header.Line, header.Path, header.Side, header.FileLine, header.Change));
        Assert.StartsWith("@@ -20,2 +30,2 @@ const string K = \"[[REDACTED:AWS_ACCESS_KEY:", output[7], StringComparison.Ordinal);

        RedactionRecord minus = result.Records[1];
        Assert.Equal((9, "src/Old.cs", DiffSide.Base, (int?)20, DiffChange.Removed), (minus.Line, minus.Path, minus.Side, minus.FileLine, minus.Change));
        RedactionRecord plus = result.Records[2];
        Assert.Equal((10, "src/New.cs", DiffSide.Head, (int?)30, DiffChange.Added), (plus.Line, plus.Path, plus.Side, plus.FileLine, plus.Change));

        foreach (RedactionRecord r in result.Records)
        {
            string placeholder = output[r.Line - 1][(r.StartCol - 1)..(r.EndCol - 1)];
            Assert.Equal($"[[REDACTED:{r.Category}:{r.PlaceholderId}]]", placeholder);
        }

        Assert.Equal(output[..7], Lines(diff)[..7]);
    }

    [Fact]
    public void Diff_header_lines_are_not_scanned()
    {
        string token = new FakeSecretFactory(10).GitHubToken();
        string diff = string.Join('\n',
            $"diff --git a/{token}.txt b/{token}.txt",
            "index 1111111..2222222 100644",
            $"--- a/{token}.txt",
            $"+++ b/{token}.txt",
            "@@ -1 +1 @@",
            "-a",
            "+b");

        Assert.Equal(diff, Redactor().Redact(diff, Diff).Text);
    }

    [Fact]
    public void Unrecognised_text_in_diff_input_is_scanned_in_full()
    {
        string token = new FakeSecretFactory(11).GitHubToken();
        string text = $"Some preamble with {token}\n@@ not a header {token}";

        Assert.Equal([RedactionCategories.GitHubToken, RedactionCategories.GitHubToken], Categories(Redactor().Redact(text, Diff).Text));
    }

    [Fact]
    public void Crlf_endings_and_carriage_returns_are_preserved()
    {
        string token = new FakeSecretFactory(12).GitHubToken();
        string text = $"a\r\nt = {token}\r\nb\rc\n";

        string output = RedactFile(text).Text;

        Assert.Matches(@"^a\r\nt = \[\[REDACTED:GITHUB_TOKEN:[0-9a-f]{8}\]\]\r\nb\rc\n$", output);
    }

    [Fact]
    public void Known_public_values_are_recorded_as_info_and_not_redacted()
    {
        // The test supplies its own hash set (WI-14 delivers the real one); the value is a seeded fake.
        string emulatorLike = new FakeSecretFactory(13).StorageKeyShape();
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(emulatorLike)));
        var redactor = new Redactor(KeyA(), new HashSet<string>(StringComparer.Ordinal) { hash });
        string text = $"\"AccountKey\": \"{emulatorLike}\"";

        RedactedText result = redactor.Redact(text, File("appsettings.Development.json"));

        Assert.Equal(text, result.Text);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.KnownPublic, Severity.Info, false), (record.Category, record.Severity, record.Redacted));

        // Without the hash the same value is redacted.
        Assert.NotEqual(text, RedactFile(text, "appsettings.Development.json").Text);
    }

    [Fact]
    public void Built_in_known_public_set_is_exactly_the_wi14_hashes() =>
        Assert.True(KnownPublicValues.DefaultSha256.SetEquals(KnownPublicValueHashes.Sha256));

    [Fact]
    public void The_public_redactor_uses_the_built_in_known_public_set()
    {
        // The two emulator values that are not secret-shaped are built at runtime from split parts.
        string account = "devstore" + "account1";

        RedactedText result = Redactor().Redact($"DefaultEndpointsProtocol=http;AccountName={account};", File("local.settings.json"));

        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.KnownPublic, Severity.Info, false), (record.Category, record.Severity, record.Redacted));
    }

    [Fact]
    public void Redacted_text_carries_text_records_and_policy_version()
    {
        RedactedText result = RedactFile("plain text");

        Assert.Equal("plain text", result.Text);
        Assert.Equal("plain text", result.ToString());
        Assert.Empty(result.Records);
        Assert.Equal("1.1.0", result.PolicyVersion);
        Assert.Equal("1.1.0", RedactionPolicy.RedactionPolicyVersion);
        Assert.Equal("1.1.0", File().PolicyVersion);
    }

    [Fact]
    public void R1_the_line_cap_does_not_count_existing_placeholders()
    {
        // Placeholders lengthen a line, so a redacted line can exceed the cap on the next pass. The
        // cap counts only the text outside placeholders (decision item 4a).
        string token = new FakeSecretFactory(20).GitHubToken();
        string placeholders = string.Concat(Enumerable.Repeat(" [[REDACTED:JWT:0123abcd]]", 20));
        // Outside the placeholders: filler, one space, the token and 20 separating spaces = exactly the cap.
        string filler = new FakeSecretFactory(21).NextAlnum(RedactionPolicy.MaxLineLength - token.Length - 1 - 20);
        string line = filler + " " + token + placeholders;
        Assert.True(line.Length > RedactionPolicy.MaxLineLength);

        RedactedText result = RedactFile(line);

        Assert.Equal([RedactionCategories.GitHubToken, .. Enumerable.Repeat(RedactionCategories.Jwt, 20)], Categories(result.Text));
        Assert.Equal(RedactionCategories.GitHubToken, Assert.Single(result.Records).Category);
    }

    [Fact]
    public void R1_text_outside_placeholders_over_the_cap_is_unscannable()
    {
        string line = new FakeSecretFactory(22).NextAlnum(RedactionPolicy.MaxLineLength + 1) + " [[REDACTED:JWT:0123abcd]]";

        Assert.Equal([RedactionCategories.Unscannable], Categories(RedactFile(line).Text));
    }

    [Fact]
    public void R1_a_placeholder_shape_outside_the_category_set_counts_towards_the_cap()
    {
        string line = new FakeSecretFactory(23).NextAlnum(RedactionPolicy.MaxLineLength - 10) + " [[REDACTED:NOT_A_CATEGORY:0123abcd]]";
        Assert.True(line.Length > RedactionPolicy.MaxLineLength);

        Assert.Equal([RedactionCategories.Unscannable], Categories(RedactFile(line).Text));
    }

    [Fact]
    public void R1_a_line_that_does_not_converge_within_the_round_bound_becomes_unscannable()
    {
        // The AWS key's trailing \b exists only after the JWT is replaced: two rounds are needed.
        var fakes = new FakeSecretFactory(15);
        string text = "k=" + fakes.AwsAccessKey() + fakes.Jwt();

        RedactedText oneRound = new Redactor(KeyA(), KnownPublicValues.DefaultSha256, maxRounds: 1).Redact(text, File());
        RedactedText twoRounds = new Redactor(KeyA(), KnownPublicValues.DefaultSha256, maxRounds: 2).Redact(text, File());

        Assert.Matches(@"^\[\[REDACTED:UNSCANNABLE:[0-9a-f]{8}\]\]$", oneRound.Text);
        RedactionRecord record = Assert.Single(oneRound.Records);
        Assert.Equal((RedactionCategories.Unscannable, Severity.Low, "limit.unscannable"), (record.Category, record.Severity, record.DetectorId));
        Assert.Equal([RedactionCategories.AwsAccessKey, RedactionCategories.Jwt], Categories(twoRounds.Text));
        Assert.Equal(8, Redactor.DefaultMaxRounds);
    }

    [Fact]
    public void R5_over_length_lines_are_low_severity_unscannable_records()
    {
        RedactionRecord record = Assert.Single(RedactFile(new FakeSecretFactory(24).NextAlnum(RedactionPolicy.MaxLineLength + 1)).Records);

        Assert.Equal((RedactionCategories.Unscannable, Severity.Low), (record.Category, record.Severity));
    }

    [Fact]
    public void R5_dispose_zeroes_the_key_bytes()
    {
        RedactionKey key = KeyA();
        var field = typeof(RedactionKey).GetField("_key", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        byte[] bytes = Assert.IsType<byte[]>(field!.GetValue(key));
        Assert.Contains(bytes, b => b != 0);

        key.Dispose();

        Assert.All(bytes, b => Assert.Equal(0, b));
        Assert.Same(bytes, field.GetValue(key));
    }

    [Theory]
    [InlineData(typeof(RedactionContext))]
    [InlineData(typeof(RedactedText))]
    public void R5_policy_version_is_read_only(Type type)
    {
        var property = type.GetProperty("PolicyVersion");

        Assert.NotNull(property);
        Assert.Null(property.SetMethod);
    }

    [Fact]
    public void R5_an_internal_fault_has_the_fixed_message()
    {
        RedactionKey key = KeyA();
        var redactor = new Redactor(key);
        key.Dispose();

        string token = new FakeSecretFactory(26).GitHubToken();

        var ex = Assert.Throws<RedactionException>(() => redactor.Redact("t = " + token, File()));

        Assert.Equal("Redaction failed (ObjectDisposedException); nothing was produced.", ex.Message);
    }

    [Fact]
    public void R5_an_oversized_input_has_the_fixed_message()
    {
        var ex = Assert.Throws<RedactionException>(() => Redactor().Redact(new string('x', RedactionPolicy.MaxInputBytes + 1), File()));

        Assert.Equal("The input is larger than the 20 MiB redaction limit; split it and redact each part.", ex.Message);
    }

    [Fact]
    public void R6_adjacent_spans_merge_into_one_placeholder()
    {
        // A storage-key shape ends exactly where a JWT starts: the spans touch, so they merge (§4 step 4).
        var fakes = new FakeSecretFactory(25);
        string text = "k = \"" + fakes.StorageKeyShape() + fakes.Jwt() + "\";";

        RedactedText result = RedactFile(text);

        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.AzureStorageKey, Severity.Critical), (record.Category, record.Severity));
        Assert.Matches(@"^k = ""\[\[REDACTED:AZURE_STORAGE_KEY:[0-9a-f]{8}\]\]"";$", result.Text);
    }

    [Fact]
    public void Redacted_text_records_cannot_be_mutated_through_a_cast()
    {
        RedactedText result = RedactFile("t = " + new FakeSecretFactory(14).GitHubToken());
        var list = Assert.IsAssignableFrom<IList<RedactionRecord>>(result.Records);

        Assert.True(list.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => list.Clear());
    }
}
