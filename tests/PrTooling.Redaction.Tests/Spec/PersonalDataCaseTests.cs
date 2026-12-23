using static PrTooling.Redaction.Tests.Spec.SpecCase;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// WI-R3b: redaction-spec §8 cases 20 to 27 (§3.6). All personal-data-shaped values are synthetic,
/// built at runtime from seeds (no real person, account or card). Every allowlist member, context
/// alternative and boundary gets its own row (RA-2). <c>UK_ACCOUNT_NUMBER</c> has no §8 case of its
/// own; its rows sit with the sort code (case 22). Rows marked "1.1.0" follow the §3.6 wording of
/// Galadriel's 1fe7872 as corrected by Faramir in e90104c, where 1.0.0 was silent or failed open.
/// </summary>
public sealed partial class PersonalDataCaseTests
{
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Digits = "0123456789";

    /// <summary>The §3.6 IBAN pattern, anchored to a whole window (the test's own copy, for preconditions only).</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Z]{2}[0-9]{2}( ?[A-Z0-9]{4}){3,7}( ?[A-Z0-9]{1,4})?\z")]
    private static partial System.Text.RegularExpressions.Regex IbanShape();

    private static RedactionRecord Medium(int seed, string before, string value, string after, string category, string detectorId, Redactor? redactor = null) =>
        AssertOne(seed, before, value, after, category, Severity.Medium, detectorId, redactor);

    // ---- case 20: EMAIL ----

    [Fact]
    public void Case20_company_address_is_redacted()
    {
        const int seed = 20001;
        var f = new FakeSecretFactory(seed);
        string email = f.Chars(Lower, 5) + "." + f.Chars(Lower, 7) + "@" + f.Chars(Lower, 8) + "-corp.co.uk";

        Medium(seed, "// Owner: ", email, " (platform team)", RedactionCategories.Email, RedactionDetectorIds.Email);
    }

    [Fact]
    public void Case20_github_noreply_address_is_redacted()
    {
        const int seed = 20002;
        string email = new FakeSecretFactory(seed).Chars(Digits, 7) + "+canary-user@users.noreply.github.com";

        Medium(seed, "Co-authored-by: Canary <", email, ">", RedactionCategories.Email, RedactionDetectorIds.Email);
    }

    [Theory]
    [InlineData("jane@example.com")]
    [InlineData("jane@example.org")]
    [InlineData("jane@example.net")]
    [InlineData("x@foo.test")]
    [InlineData("x@foo.example")]
    [InlineData("x@foo.invalid")]
    [InlineData("x@foo.localhost")]
    [InlineData("git@github.com")]
    [InlineData("git@ssh.dev.azure.com")]
    public void Case20_negative_each_allowlisted_domain_and_address_is_kept(string email) =>
        AssertKept(20003, "contact = " + email + ";");

    [Fact]
    public void Case20_negative_git_ssh_remote_is_kept() =>
        AssertKept(20004, "url = git@github.com:example-org/example-repo.git");

    [Theory]
    [InlineData("@github.com")] // git@github.com is an allowlisted address, github.com is not a domain allowlist
    [InlineData("@notexample.com")] // a suffix of the domain name, not the domain
    [InlineData("@foo.test.co.uk")] // contains .test but does not end with it
    [InlineData("@ssh.dev.azure.com")] // only git@ is allowlisted there
    public void Case20_near_misses_of_the_allowlist_are_redacted(string domain)
    {
        const int seed = 20005;
        string email = new FakeSecretFactory(seed).Chars(Lower, 6) + domain;

        Medium(seed, "contact = ", email, ";", RedactionCategories.Email, RedactionDetectorIds.Email);
    }

    [Fact]
    public void Case20_subdomain_of_example_com_is_redacted()
    {
        // 1.1.0: "exactly example.com, not its subdomains" (1.0.0 did not say).
        const int seed = 20006;
        string email = new FakeSecretFactory(seed).Chars(Lower, 6) + "@mail.example.com";

        Medium(seed, "contact = ", email, ";", RedactionCategories.Email, RedactionDetectorIds.Email);
    }

    [Fact]
    public void Case20_negative_allowlisted_domain_is_matched_ascii_case_insensitively() =>
        // 1.1.0 "ASCII case-insensitive" (added after reading Faramir's probes; written from the spec text).
        AssertKept(20007, "contact = Jane@EXAMPLE.COM;");

    // ---- case 21: PHONE_UK ----

    private static string Mobile(FakeSecretFactory f) => "079" + f.Chars(Digits, 8); // never 07700

    [Fact]
    public void Case21_uk_mobile_is_redacted_in_each_spacing()
    {
        const int seed = 21001;
        var f = new FakeSecretFactory(seed);
        string m = Mobile(f);
        string[] forms = [m, m[..5] + " " + m[5..], m[..5] + " " + m[5..8] + " " + m[8..], "+44" + m[1..], "+44 " + m[1..5] + " " + m[5..]];

        foreach (string form in forms)
        {
            Medium(seed, "phone: ", form, string.Empty, RedactionCategories.PhoneUk, RedactionDetectorIds.PhoneUkMobile);
        }
    }

    [Theory]
    [InlineData("07700 900123")]
    [InlineData("07700 900000")] // range start
    [InlineData("07700 900999")] // range end
    [InlineData("07700900456")]
    [InlineData("+44 7700 900123")]
    [InlineData("+447700900123")]
    public void Case21_negative_ofcom_drama_numbers_are_kept(string number) =>
        AssertKept(21002, "phone: " + number);

    [Theory]
    [InlineData("07700 899999")] // just below the range
    [InlineData("07700 901000")] // just above the range
    public void Case21_numbers_just_outside_the_drama_range_are_redacted(string number) =>
        Medium(21003, "phone: ", number, string.Empty, RedactionCategories.PhoneUk, RedactionDetectorIds.PhoneUkMobile);

    [Fact]
    public void Case21_uk_geographic_number_is_redacted()
    {
        const int seed = 21004;
        var f = new FakeSecretFactory(seed);
        string number = "+44 1" + f.Chars(Digits, 2) + " " + f.Chars(Digits, 3) + " " + f.Chars(Digits, 4);

        Medium(seed, "tel: ", number, string.Empty, RedactionCategories.PhoneUk, RedactionDetectorIds.PhoneUkGeographic);
    }

    // ---- case 22: UK_SORT_CODE (and UK_ACCOUNT_NUMBER, which has no case of its own) ----

    private static string SortCode(FakeSecretFactory f) => f.Chars(Digits, 2) + "-" + f.Chars(Digits, 2) + "-" + f.Chars(Digits, 2);

    [Theory]
    [InlineData("sortCode: \"")]
    [InlineData("sort code: \"")]
    [InlineData("SORT_CODE=\"")]
    [InlineData("Sortcode \"")]
    public void Case22_sort_code_with_context_is_redacted(string before)
    {
        const int seed = 22001;
        Medium(seed, before, SortCode(new FakeSecretFactory(seed)), "\"", RedactionCategories.UkSortCode, RedactionDetectorIds.UkSortCode);
    }

    [Fact]
    public void Case22_negative_date_without_context_is_kept() =>
        AssertKept(22002, "var released = \"12-05-24\";");

    [Theory]
    [InlineData("accountNo")]
    [InlineData("account_num")]
    [InlineData("account number")]
    [InlineData("AccountNumber")]
    public void Case22_account_number_with_each_context_is_redacted(string context)
    {
        const int seed = 22003;
        Medium(seed, context + ": ", new FakeSecretFactory(seed).Chars(Digits, 8), string.Empty, RedactionCategories.UkAccountNumber, RedactionDetectorIds.UkAccountNumber);
    }

    [Theory]
    [InlineData("count: ", 8)] // no context
    [InlineData("accountNumber: ", 7)]
    [InlineData("accountNumber: ", 9)]
    public void Case22_negative_account_number_needs_context_and_exactly_8_digits(string before, int digits)
    {
        const int seed = 22004;
        AssertKept(seed, before + new FakeSecretFactory(seed).Chars("123456789", digits));
    }

    // ---- case 23: IBAN ----

    [Fact]
    public void Case23_valid_iban_is_redacted_compact_and_grouped()
    {
        const int seed = 23001;
        string iban = new FakeSecretFactory(seed).Iban("GB", 18);
        Assert.True(Mod97(iban));

        Medium(seed, "iban: ", iban, string.Empty, RedactionCategories.Iban, RedactionDetectorIds.Iban);
        Medium(seed, "iban: ", FakeSecretFactory.Grouped(iban), string.Empty, RedactionCategories.Iban, RedactionDetectorIds.Iban);
    }

    [Theory]
    [InlineData("DE", 18, true)] // 22 characters
    [InlineData("FR", 23, false)] // 27 characters
    [InlineData("BE", 12, true)] // 16 characters: three full groups, the minimum
    public void Case23_valid_iban_of_other_lengths_is_redacted(string country, int bban, bool digitsOnly)
    {
        const int seed = 23002;
        string iban = new FakeSecretFactory(seed).Iban(country, bban, digitsOnly);
        Assert.True(Mod97(iban));

        Medium(seed, "IBAN ", iban, string.Empty, RedactionCategories.Iban, RedactionDetectorIds.Iban);
    }

    [Fact]
    public void Case23_negative_invalid_checksum_is_kept()
    {
        const int seed = 23003;
        string iban = FakeSecretFactory.BreakIban(new FakeSecretFactory(seed).Iban("GB", 18));
        Assert.False(Mod97(iban));

        AssertNoRecordOf(seed, "iban: " + iban, RedactionCategories.Iban);
    }

    [Fact]
    public void Case23_negative_published_example_is_kept()
    {
        string example = "GB82" + "WEST" + "12345698765432";
        Assert.True(Mod97(example));

        AssertKept(23004, "iban: " + example);
    }

    [Fact]
    public void Case23_grouped_iban_followed_by_a_four_letter_word_is_redacted()
    {
        // 1.1.0: the greedy pattern takes " PAID" as a fifth group and mod-97 then fails; 1.0.0 kept
        // the IBAN (fail open). 1.1.0 redacts the longest space-bounded part that passes.
        const int seed = 23005;
        string iban = FakeSecretFactory.Grouped(new FakeSecretFactory(seed).Iban("BE", 12, digitsOnly: true));
        Assert.False(Mod97(iban + " PAID"));

        Medium(seed, "pay ", iban, " PAID", RedactionCategories.Iban, RedactionDetectorIds.Iban);
    }

    [Fact]
    public void Case23_two_ibans_in_one_match_are_both_redacted()
    {
        // 1.1.0 window coverage: "every disjoint passing part of a match is redacted". Two compact
        // 16-character IBANs separated by a space form one 7-group match that fails mod-97 as a whole.
        // (Added after reading Faramir's probes; written from the spec text.)
        const int seed = 23007;
        var f = new FakeSecretFactory(seed);
        string a = f.Iban("BE", 12, digitsOnly: true);
        string b = f.Iban("BE", 12, digitsOnly: true);
        string line = "refunds " + a + " " + b;
        Assert.Equal([a, b], PassingWindows(line, w => IbanShape().IsMatch(w) && Mod97(w)));

        AssertRedacted(seed, line, "refunds " + Ph(RedactionCategories.Iban, a) + " " + Ph(RedactionCategories.Iban, b),
        [
            new(a, RedactionCategories.Iban, Severity.Medium, RedactionDetectorIds.Iban),
            new(b, RedactionCategories.Iban, Severity.Medium, RedactionDetectorIds.Iban),
        ]);
    }

    [Fact]
    public void Case23_iban_after_four_iban_shaped_groups_is_redacted()
    {
        // Faramir R3 (e90104c window coverage): "AB12 CDEF GHIJ KLMN" starts the first match, which
        // then swallows the real IBAN; windows after the first match start must still be checked.
        const int seed = 23006;
        string iban = FakeSecretFactory.Grouped(new FakeSecretFactory(seed).Iban("GB", 18));
        string line = "AB12 CDEF GHIJ KLMN " + iban;
        Assert.Equal([iban], PassingWindows(line, w => IbanShape().IsMatch(w) && Mod97(w)));

        Medium(seed, "AB12 CDEF GHIJ KLMN ", iban, string.Empty, RedactionCategories.Iban, RedactionDetectorIds.Iban);
    }

    // ---- case 24: CARD_PAN ----

    [Theory]
    [InlineData('2')]
    [InlineData('3')]
    [InlineData('4')]
    [InlineData('5')]
    [InlineData('6')]
    public void Case24_luhn_valid_pan_with_first_digit_2_to_6_is_redacted(char first)
    {
        int seed = 24000 + first;
        string pan = new FakeSecretFactory(seed).LuhnDigits(first, 16);
        Assert.True(Luhn(pan));

        Medium(seed, "card: ", pan, string.Empty, RedactionCategories.CardPan, RedactionDetectorIds.CardPan);
    }

    [Theory]
    [InlineData('0')]
    [InlineData('1')]
    [InlineData('7')]
    [InlineData('8')]
    [InlineData('9')]
    public void Case24_negative_luhn_valid_number_with_another_first_digit_is_kept(char first)
    {
        int seed = 24100 + first;
        string digits = new FakeSecretFactory(seed).LuhnDigits(first, 16);

        AssertNoRecordOf(seed, "ref: " + digits, RedactionCategories.CardPan);
    }

    [Theory]
    [InlineData(13)]
    [InlineData(19)]
    public void Case24_luhn_valid_pan_of_13_and_19_digits_is_redacted(int length)
    {
        int seed = 24200 + length;
        string pan = new FakeSecretFactory(seed).LuhnDigits('4', length);

        Medium(seed, "card: ", pan, string.Empty, RedactionCategories.CardPan, RedactionDetectorIds.CardPan);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(20)]
    public void Case24_negative_luhn_valid_number_of_12_or_20_digits_is_kept(int length)
    {
        int seed = 24300 + length;
        AssertNoRecordOf(seed, "ref: " + new FakeSecretFactory(seed).LuhnDigits('4', length), RedactionCategories.CardPan);
    }

    [Theory]
    [InlineData(' ')]
    [InlineData('-')]
    public void Case24_grouped_pan_is_redacted(char separator)
    {
        const int seed = 24400;
        string pan = FakeSecretFactory.Grouped(new FakeSecretFactory(seed).LuhnDigits('5', 16), separator);

        Medium(seed, "card: ", pan, string.Empty, RedactionCategories.CardPan, RedactionDetectorIds.CardPan);
    }

    [Fact]
    public void Case24_negative_failing_luhn_is_kept()
    {
        const int seed = 24500;
        string pan = FakeSecretFactory.BreakLuhn(new FakeSecretFactory(seed).LuhnDigits('4', 16));
        Assert.False(Luhn(pan));

        AssertNoRecordOf(seed, "card: " + pan, RedactionCategories.CardPan);
    }

    [Theory]
    [InlineData("4111", "1111", "1111", "1111")]
    [InlineData("4242", "4242", "4242", "4242")]
    [InlineData("5555", "5555", "5555", "4444")]
    [InlineData("3782", "8224", "6310", "005")]
    public void Case24_negative_published_test_pans_are_kept(string a, string b, string c, string d)
    {
        string pan = a + b + c + d;
        Assert.True(Luhn(pan));

        AssertKept(24600, "card: " + pan);
    }

    [Fact]
    public void Case24_grouped_pan_followed_by_a_short_digit_group_is_redacted()
    {
        // 1.1.0: the greedy pattern takes " 12" too (18 digits, Luhn fails) and 1.0.0 kept the PAN
        // (fail open). 1.1.0 redacts the longest separator-bounded part that passes.
        const int seed = 24700;
        string pan = FakeSecretFactory.Grouped(new FakeSecretFactory(seed).LuhnDigits('4', 16));
        Assert.False(Luhn(pan + " 12"));

        Medium(seed, "card: ", pan, " 12", RedactionCategories.CardPan, RedactionDetectorIds.CardPan);
    }

    [Fact]
    public void Case24_pan_after_a_leading_digit_group_is_redacted()
    {
        // Faramir R3 (e90104c window coverage): the 19-digit cap ends the first match inside the PAN,
        // so only windows checked beyond the first match find it. Precondition: the PAN is the only
        // separator-bounded window that passes (so the expected placeholder is unambiguous).
        const int seed = 24701;
        string pan = FakeSecretFactory.Grouped(new FakeSecretFactory(seed).LuhnDigits('4', 16));
        string line = "0001 " + pan + " 5678";
        Assert.Equal([pan], PassingWindows(line, w => w.Count(char.IsAsciiDigit) is >= 13 and <= 19 && w[0] is >= '2' and <= '6' && Luhn(w)));

        Medium(seed, "0001 ", pan, " 5678", RedactionCategories.CardPan, RedactionDetectorIds.CardPan);
    }

    /// <summary>Every window of space-separated groups of <paramref name="line"/> that <paramref name="passes"/>.</summary>
    private static string[] PassingWindows(string line, Func<string, bool> passes)
    {
        string[] groups = line.Split(' ');
        var found = new List<string>();
        for (int i = 0; i < groups.Length; i++)
        {
            for (int j = i; j < groups.Length; j++)
            {
                string window = string.Join(' ', groups[i..(j + 1)]);
                if (passes(window))
                {
                    found.Add(window);
                }
            }
        }

        return [.. found];
    }

    // ---- case 25: NI_NUMBER ----

    [Fact]
    public void Case25_ni_number_is_redacted_compact_and_spaced()
    {
        const int seed = 25001;
        string d = new FakeSecretFactory(seed).Chars(Digits, 6);

        Medium(seed, "ni: ", "AB" + d + "C", string.Empty, RedactionCategories.NiNumber, RedactionDetectorIds.NiNumber);
        Medium(seed, "ni: ", "AB " + d[..2] + " " + d[2..4] + " " + d[4..] + " C", string.Empty, RedactionCategories.NiNumber, RedactionDetectorIds.NiNumber);
    }

    [Theory]
    [InlineData("QQ")] // HMRC example prefix, allowlisted
    [InlineData("GB")] // rejected prefixes
    [InlineData("BG")]
    [InlineData("NK")]
    [InlineData("KN")]
    [InlineData("NT")]
    [InlineData("TN")]
    [InlineData("ZZ")]
    [InlineData("DA")] // D is not a valid first letter
    [InlineData("AD")] // D is not a valid second letter
    [InlineData("AO")] // O is not a valid second letter
    public void Case25_negative_invalid_or_allowlisted_prefixes_are_kept(string prefix)
    {
        AssertKept(25002, "ni: " + prefix + "123456A");
    }

    [Theory]
    [InlineData("AB123456E")] // suffix outside A-D
    [InlineData("ab123456c")] // case-sensitive
    [InlineData("AB12345C")] // five digits
    public void Case25_negative_malformed_numbers_are_kept(string value) =>
        AssertKept(25003, "ni: " + value);

    [Theory]
    [InlineData('A')]
    [InlineData('D')]
    public void Case25_each_end_of_the_suffix_range_is_redacted(char suffix)
    {
        const int seed = 25004;
        string value = "CE" + new FakeSecretFactory(seed).Chars(Digits, 6) + suffix;

        Medium(seed, "ni: ", value, string.Empty, RedactionCategories.NiNumber, RedactionDetectorIds.NiNumber);
    }

    // ---- case 26: AZURE_ID ----

    /// <summary>A GUID over a small hex alphabet, so §3.5 (entropy >= 4.0) cannot fire on it when quoted.</summary>
    private static string Guid(FakeSecretFactory f, string alphabet = "0123456789ab") =>
        f.Chars(alphabet, 8) + "-" + f.Chars(alphabet, 4) + "-" + f.Chars(alphabet, 4) + "-" + f.Chars(alphabet, 4) + "-" + f.Chars(alphabet, 12);

    [Fact]
    public void Case26_tenant_id_guid_with_tenant_id_context_is_redacted()
    {
        const int seed = 26001;
        string guid = Guid(new FakeSecretFactory(seed));
        Assert.True(Entropy(guid) < 4.0);

        AssertOne(seed, "  \"TenantId\": \"", guid, "\",", RedactionCategories.AzureId, Severity.Low, RedactionDetectorIds.AzureId);
    }

    [Theory]
    [InlineData("tenant_id")]
    [InlineData("tenant id")]
    [InlineData("tenant-id")]
    [InlineData("clientId")]
    [InlineData("appId")]
    [InlineData("ApplicationId")]
    [InlineData("subscriptionId")]
    [InlineData("objectId")]
    [InlineData("principalId")]
    [InlineData("directoryId")]
    [InlineData("InstrumentationKey")]
    [InlineData("AZURE_CLIENT_ID")]
    public void Case26_each_context_alternative_enables_the_guid(string context)
    {
        const int seed = 26002;
        string guid = Guid(new FakeSecretFactory(seed));

        AssertOne(seed, context + "=", guid, string.Empty, RedactionCategories.AzureId, Severity.Low, RedactionDetectorIds.AzureId);
    }

    [Fact]
    public void Case26_negative_project_guid_in_a_csproj_is_kept()
    {
        const int seed = 26003;
        string guid = Guid(new FakeSecretFactory(seed), "0123456789ABCDEF");

        AssertKept(seed, "    <ProjectGuid>{" + guid + "}</ProjectGuid>", path: "src/App/App.csproj");
    }

    [Theory]
    [InlineData('0')] // the all-zero GUID
    [InlineData('1')]
    [InlineData('a')]
    [InlineData('F')]
    public void Case26_negative_guid_of_one_repeated_hex_digit_is_kept(char digit)
    {
        string guid = new string(digit, 8) + "-" + new string(digit, 4) + "-" + new string(digit, 4) + "-" + new string(digit, 4) + "-" + new string(digit, 12);

        AssertKept(26004, "TenantId=" + guid);
    }

    // ---- case 27: CUSTOM_TERM ----

    private static Redactor WithTerms(params string[] terms) => new(TestRedaction.KeyA(), terms);

    [Theory]
    [InlineData("Northwind Canary")]
    [InlineData("NORTHWIND CANARY")]
    [InlineData("northwind canary")]
    public void Case27_custom_term_is_redacted_case_insensitively(string occurrence) =>
        Medium(27001, "// migrated for ", occurrence, " last year", RedactionCategories.CustomTerm, RedactionDetectorIds.CustomTerm, WithTerms("Northwind Canary", "tailspin-canary.example"));

    [Fact]
    public void Case27_each_term_of_the_list_is_redacted() =>
        Medium(27002, "var host = \"https://", "tailspin-canary.example", "/api\";", RedactionCategories.CustomTerm, RedactionDetectorIds.CustomTerm, WithTerms("Northwind Canary", "tailspin-canary.example"));

    [Fact]
    public void Case27_negative_without_a_denylist_nothing_is_a_custom_term() =>
        AssertKept(27003, "// migrated for Northwind Canary last year");

    [Fact]
    public void Case27_negative_term_is_a_literal_not_a_pattern() =>
        // The '.' in the term must not match any character.
        AssertKept(27004, "var host = \"https://tailspin-canaryXexample/api\";", WithTerms("tailspin-canary.example"));

    [Fact]
    public void Case27_negative_blank_terms_match_nothing() =>
        // 1.1.0: blank terms are ignored (an empty literal would match everywhere).
        AssertKept(27005, "// migrated for Northwind Canary last year", WithTerms(string.Empty, "   "));

    [Theory]
    [InlineData("Example")]
    [InlineData("Fake")]
    [InlineData("todo")]
    [InlineData("zz")]
    public void Case27_custom_terms_are_exempt_from_the_value_allowlists(string term) =>
        // Faramir R4 (e90104c): the user's denylist wins over the §3.7 placeholder words and the
        // one-repeated-character shape, so a customer called "Example" or "Todo" is redacted.
        Medium(27006, "// customer: ", term, " (migrated)", RedactionCategories.CustomTerm, RedactionDetectorIds.CustomTerm, WithTerms(term));

    [Fact]
    public void Case27_ten_thousand_terms_of_up_to_100_characters_construct_and_match()
    {
        // Faramir R5 (e90104c): capacity of at least 10,000 terms of up to 100 characters.
        const int seed = 27007;
        var f = new FakeSecretFactory(seed);
        string[] terms = [.. Enumerable.Range(0, 10_000).Select(i => "canary-" + i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + "-" + f.Chars(Lower, 87))];
        Assert.All(terms, t => Assert.Equal(100, t.Length));
        Redactor redactor = WithTerms(terms);

        Medium(seed, "host = ", terms[0], ";", RedactionCategories.CustomTerm, RedactionDetectorIds.CustomTerm, redactor);
        Medium(seed, "host = ", terms[^1], ";", RedactionCategories.CustomTerm, RedactionDetectorIds.CustomTerm, redactor);
        Medium(seed, "host = ", terms[5_000].ToUpperInvariant(), ";", RedactionCategories.CustomTerm, RedactionDetectorIds.CustomTerm, redactor);
    }

    [Fact]
    public void Case27_negative_a_term_with_a_line_break_is_refused_without_quoting_it()
    {
        // 1.1.0: "a term containing a line break is refused, and no exception quotes a term".
        string term = "Northwind" + "\n" + "Canary";

        Exception error = Assert.ThrowsAny<Exception>(() => WithTerms("Tailspin Canary", term));
        Assert.DoesNotContain("Northwind", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Tailspin", error.ToString(), StringComparison.Ordinal);
    }
}
