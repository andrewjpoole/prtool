using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// WI-R2 revision (Gimli, successor after Faramir BLOCK 5f6d08b4 and Elrond REJECT): rows for Faramir
/// R1 to R5 (spec e90104c) and Elrond R2-3 to R2-7. One row per rule member or bound, each caught only
/// by the rule under test (RA-2). Values are generated at runtime; token prefixes are split.
/// </summary>
public sealed partial class DetectorTests
{
    // ---------------- Faramir R1: §3.2 token bounds ----------------

    public static TheoryData<Row> TokenBoundRows()
    {
        var f = new FakeSecretFactory(5100);
        var rows = new List<Row>();
        Row Entra(string name, string line, string value) =>
            Hit(name, line, value, RedactionCategories.AzureClientSecret, Severity.Critical, "tok.azure-client-secret");
        Row GitHub(string name, string line, string value) =>
            Hit(name, line, value, RedactionCategories.GitHubToken, Severity.Critical, "tok.github");
        Row Aws(string name, string line, string value) =>
            Hit(name, line, value, RedactionCategories.AwsAccessKey, Severity.Critical, "tok.aws");

        // Entra: a trailing '.', '-' or '~' is redacted with the secret (fail closed).
        string full = f.EntraSecret();
        rows.Add(Entra("entra followed by '.' at the end of a sentence", $"The client value is {full}.", full + "."));
        foreach (char c in "-~")
        {
            string s = f.EntraSecret();
            rows.Add(Entra($"entra followed by '{c}'", $"value {s}{c} end", s + c));
        }

        foreach (char c in "_-.")
        {
            string s = f.EntraSecret();
            rows.Add(Entra($"entra preceded by '{c}'", $"value X{c}{s} end", s));
        }

        string longEntra = f.NextAlnum(3) + "7Q" + "~" + f.NextAlnum(60);
        rows.Add(Entra("entra over-length (60 after Q~)", $"value {longEntra} end", longEntra));
        string entra35 = f.NextAlnum(3) + "7Q" + "~" + f.NextAlnum(35);
        rows.Add(Entra("entra 35 after Q~", $"value {entra35} end", entra35));

        // GitHub: no upper bound, no right \b.
        foreach (int n in new[] { 255, 256, 300 })
        {
            string t = "gh" + "p_" + f.NextAlnum(n);
            rows.Add(GitHub($"ghp_ with {n} characters", $"tok {t} end", t));
        }

        string pat = "github" + "_pat_" + f.NextAlnum(300);
        rows.Add(GitHub("github_pat_ with 300 characters", $"tok {pat} end", pat));
        string ghAccent = f.GitHubToken();
        rows.Add(GitHub("ghp_ followed by a non-ASCII letter", $"tok {ghAccent}é end", ghAccent));
        string patAccent = f.GitHubFineGrainedToken();
        rows.Add(GitHub("github_pat_ followed by a non-ASCII letter", $"tok {patAccent}é end", patAccent));

        // AWS: ASCII right boundary.
        string awsAccent = f.AwsAccessKey();
        rows.Add(Aws("AKIA followed by a non-ASCII letter", $"key {awsAccent}é end", awsAccent));
        string awsEnd = f.AwsAccessKey();
        rows.Add(Aws("AKIA at the end of the line", $"key {awsEnd}", awsEnd));
        string awsUnderscore = f.AwsAccessKey();
        rows.Add(Aws("AKIA followed by '_'", $"key {awsUnderscore}_x", awsUnderscore));
        rows.Add(Keep("AKIA followed by an ASCII letter is kept", $"key {f.AwsAccessKey()}x end"));
        rows.Add(Keep("AKIA followed by a digit is kept", $"key {f.AwsAccessKey()}7 end"));
        string awsStart = f.AwsAccessKey();
        rows.Add(Aws("AKIA at the start of the line", $"{awsStart} end", awsStart));

        // Entra: each non-alphanumeric member of the head class and of the body class, inside the secret.
        foreach (char c in "_~.")
        {
            string s = f.NextAlnum(1) + c + f.NextAlnum(1) + "7Q" + "~" + f.NextAlnum(34);
            rows.Add(Entra($"entra with '{c}' in the first three characters", $"value {s} end", s));
        }

        foreach (char c in "_~.-")
        {
            string s = f.NextAlnum(3) + "7Q" + "~" + f.NextAlnum(15) + c + f.NextAlnum(18);
            rows.Add(Entra($"entra with '{c}' in the body", $"value {s} end", s));
        }

        // GitHub: each classic token kind.
        foreach (char kind in "pousr")
        {
            string t = f.GitHubToken(kind);
            rows.Add(GitHub($"gh{kind}_ token", $"tok {t} end", t));
        }

        // LLM key at the start of the line (the '^' alternative of the left boundary).
        string sk = f.LlmKey();
        rows.Add(Hit("sk- at the start of the line", $"{sk} end", sk, RedactionCategories.LlmApiKey, Severity.Critical, "tok.llm"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(TokenBoundRows))]
    public void R1_token_bounds(Row row) => Check(row);

    // ---------------- Faramir tie-break ruling (§3.3, §4 step 4) ----------------

    public static TheoryData<Row> TieBreakRows()
    {
        var f = new FakeSecretFactory(5200);
        var rows = new List<Row>();
        string storage88 = f.StorageKeyShape();
        rows.Add(Hit("88-character AccountKey in a Storage string is AZURE_STORAGE_KEY", $"DefaultEndpointsProtocol=https;AccountName=acct;AccountKey={storage88};",
            storage88, RedactionCategories.AzureStorageKey, Severity.Critical, "tok.azure-storage-key"));
        string cosmos88 = f.StorageKeyShape();
        rows.Add(Hit("88-character AccountKey in a Cosmos string is AZURE_STORAGE_KEY", $"AccountEndpoint=https://h.example/;AccountKey={cosmos88};",
            cosmos88, RedactionCategories.AzureStorageKey, Severity.Critical, "tok.azure-storage-key"));
        string storageShort = f.NextAlnum(40);
        rows.Add(Hit("shorter AccountKey in a Storage string is AZURE_STORAGE_CONNSTR", $"DefaultEndpointsProtocol=https;AccountName=acct;AccountKey={storageShort};",
            storageShort, RedactionCategories.AzureStorageConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey));
        string cosmosShort = f.NextAlnum(40);
        rows.Add(Hit("shorter AccountKey in a Cosmos string is AZURE_COSMOS_KEY", $"AccountEndpoint=https://h.example/;AccountKey={cosmosShort};",
            cosmosShort, RedactionCategories.AzureCosmosKey, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(TieBreakRows))]
    public void Tie_break_section_3_2_wins_at_equal_severity(Row row) => Check(row);

    // ---------------- Faramir R2 / Elrond R2-1: §3.4 call and index skip ----------------

    public static TheoryData<Row> CodeShapeRows()
    {
        var rows = new List<Row>();
        Row Generic(string name, string line, string value) =>
            Hit(name, line, value, RedactionCategories.GenericSecret, Severity.High, RedactionDetectorIds.KeywordAssignment);

        // Real values that contain '(' or '[': the digit rule covers the call/index form.
        rows.Add(Generic("bracket with digits", "DB_PASSWORD=Summer[2024]!", "Summer[2024]!"));
        rows.Add(Generic("paren after identifier", "password=abc(Xy7kQ9zP", "abc(Xy7kQ9zP"));
        rows.Add(Generic("paren, digit in the identifier part", "DB_PASSWORD=Pa(ssw0rd9Xq7", "Pa(ssw0rd9Xq7"));
        rows.Add(Generic("bracket, digit in the identifier part", "API_KEY=Kq7W[m2xPz9Lr", "Kq7W[m2xPz9Lr"));
        rows.Add(Generic("code shape with a digit in the argument", "password = config[key2]", "config[key2]"));

        // No digit, but not wholly code-shaped: each part of the shape rule.
        rows.Add(Generic("text after the closing bracket", "password=Summer[Autumn]Winter", "Summer[Autumn]Winter"));
        rows.Add(Generic("text after the call argument", "password=abc(XyzkQwzP!", "abc(XyzkQwzP!"));
        rows.Add(Generic("two closing brackets", "password=config[secret]]", "config[secret]]"));
        rows.Add(Generic("two openers", "password=config[[secretName", "config[[secretName"));
        rows.Add(Generic("starts with '#'", "password=#AbcDefGhij", "#AbcDefGhij"));
        rows.Add(Generic("starts with '['", "password=[AbcDefGhij", "[AbcDefGhij"));
        rows.Add(Generic("'-' in the identifier", "password=Abc-DefGhij", "Abc-DefGhij"));
        rows.Add(Generic("'-' in the argument", "password=config[Abc-Def]", "config[Abc-Def]"));
        rows.Add(Generic("brace opener is not a call", "password=config{secretName", "config{secretName"));

        // Kept: code shapes, each member of the start class, the identifier and argument classes, both openers.
        rows.Add(Keep("index with a quoted key", "options.ClientSecret = configuration[\"X\"];"));
        rows.Add(Keep("call with a quoted argument", "var token = GetSecret(\"X\");"));
        rows.Add(Keep("call with an identifier argument", "password = GetSecret(nameOfKey);"));
        rows.Add(Keep("index with an identifier and the closing bracket", "password = config[secretName];"));
        rows.Add(Keep("argument with '.' and '_'", "password = config[some.key_name];"));
        rows.Add(Keep("start '@'", "password = @SecretValue;"));
        rows.Add(Keep("start '$'", "password = $SecretValue;"));
        rows.Add(Keep("start '_'", "password = _secretValue;"));
        rows.Add(Keep("start lower case", "password = secretValue;"));
        rows.Add(Keep("identifier with '_'", "password = MY_SECRET_NAME;"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(CodeShapeRows))]
    public void R2_call_and_index_skip_needs_no_digit_and_a_whole_code_shape(Row row) => Check(row);

    // ---------------- Faramir R3: IBAN and PAN window coverage ----------------

    private static Row IbanHit(string name, string line, string value) =>
        Hit(name, line, value, RedactionCategories.Iban, Severity.Medium, RedactionDetectorIds.Iban);

    private static Row PanHit(string name, string line, string value) =>
        Hit(name, line, value, RedactionCategories.CardPan, Severity.Medium, RedactionDetectorIds.CardPan);

    public static TheoryData<Row> WindowRows()
    {
        var f = new FakeSecretFactory(5300);
        var rows = new List<Row>();

        string Pan(char first = '4', int length = 16) => FakeSecretFactory.Grouped(f.LuhnDigits(first, length));

        string p1 = Pan();
        rows.Add(PanHit("PAN after one digit group", $"ref 0001 {p1} end", p1));
        string p2 = Pan();
        rows.Add(PanHit("PAN after two digit groups", $"ref 0001 0002 {p2} end", p2));
        string p3 = Pan();
        rows.Add(PanHit("PAN before one digit group", $"ref {p3} 0005 end", p3));
        string p4 = Pan();
        rows.Add(PanHit("PAN between digit groups", $"ref 0001 {p4} 0005 end", p4));
        string p5 = Pan(length: 19);
        rows.Add(PanHit("19-digit PAN after a digit group", $"ref 0001 {p5} end", p5));
        string p6 = FakeSecretFactory.Grouped(f.LuhnDigits('5', 16), '-');
        rows.Add(PanHit("dashed PAN after a dashed group", $"ref 0001-{p6} end", p6));

        string[] caps = ["AB12", "CDEF", "GHIJ", "KLMN"];
        for (int n = 1; n <= caps.Length; n++)
        {
            string iban = FakeSecretFactory.Grouped(f.Iban("GB", 18));
            rows.Add(IbanHit($"IBAN after {n} caps group(s)", $"REF {string.Join(' ', caps[..n])} {iban} end", iban));
        }

        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(WindowRows))]
    public void R3_iban_and_pan_window_coverage(Row row) => Check(row);

    [Fact]
    public void R3_two_ibans_in_one_match_are_both_redacted()
    {
        var f = new FakeSecretFactory(5310);
        string a = FakeSecretFactory.Grouped(f.Iban("BE", 12, digitsOnly: true));
        string b = FakeSecretFactory.Grouped(f.Iban("BE", 12, digitsOnly: true));
        Assert.False(FakeSecretFactory.IsMod97Valid((a + b).Replace(" ", string.Empty, StringComparison.Ordinal)), "seed: the joined value must not pass");
        string line = $"pay {a} {b}";

        RedactedText result = RedactFile(line);

        Assert.Matches(@"^pay \[\[REDACTED:IBAN:[0-9a-f]{8}\]\] \[\[REDACTED:IBAN:[0-9a-f]{8}\]\]$", result.Text);
        Assert.Equal(2, result.Records.Count);
        Assert.All(result.Records, r => Assert.Equal(RedactionCategories.Iban, r.Category));
    }

    [Fact]
    public void R3_two_pans_on_one_line_are_both_redacted()
    {
        var f = new FakeSecretFactory(5320);
        string a = FakeSecretFactory.Grouped(f.LuhnDigits('4', 16));
        string b = FakeSecretFactory.Grouped(f.LuhnDigits('5', 16));

        string text = RedactFile($"cards {a} and {b}").Text;

        Assert.Matches(@"^cards \[\[REDACTED:CARD_PAN:[0-9a-f]{8}\]\] and \[\[REDACTED:CARD_PAN:[0-9a-f]{8}\]\]$", text);
    }

    // ---------------- Elrond R2-5: IBAN bounds, longest first, shape check ----------------

    public static TheoryData<Row> IbanBoundRows()
    {
        var f = new FakeSecretFactory(5500);
        var rows = new List<Row>();

        // Lengths: 16 (the pattern minimum), 30 to 34 (34 is the ISO 13616 maximum), compact and grouped.
        foreach (int length in new[] { 16, 30, 31, 32, 33, 34 })
        {
            string compact = f.Iban("XK", length - 4);
            rows.Add(IbanHit($"IBAN {length} compact", $"iban: {compact} end", compact));
            string grouped = FakeSecretFactory.Grouped(f.Iban("XK", length - 4));
            rows.Add(IbanHit($"IBAN {length} grouped", $"iban: {grouped} end", grouped));
        }

        // 35 compact: matched by the pattern, longer than ISO 13616 allows, no separator to trim at.
        rows.Add(Keep("IBAN 35 compact is kept", $"iban: {f.Iban("XK", 31)} end"));

        // Longest first: a valid IBAN whose first 16 characters are also a valid IBAN.
        string nested = NestedIban(f);
        rows.Add(IbanHit("valid IBAN with a valid prefix is redacted whole", $"iban: {nested} end", nested));

        // Each position of the ISO 13616 shape check: a part that passes mod-97 and breaks exactly one
        // position of the shape (so removing that one check, and only that one, redacts it).
        // The match starts at a valid-looking "XX12"; the part starts at the second group.
        foreach ((string name, string head) in new[]
        {
            ("digit in position 1", "1B23"),
            ("digit in position 2", "A123"),
            ("letter in position 3", "ABC3"),
            ("letter in position 4", "AB1D"),
        })
        {
            string part = FakeSecretFactory.WithMod97Tail(head + f.Chars("0123456789", 10));
            string groupedPart = FakeSecretFactory.Grouped(part);
            string prefix = "XX12";
            Assert.False(FakeSecretFactory.IsMod97Valid(prefix + part), "seed: the whole match must fail mod-97");
            rows.Add(Keep($"IBAN shape: {name}", $"ref {prefix} {groupedPart} end"));
        }

        return Data(rows);
    }

    /// <summary>A grouped 22-character IBAN whose first 16 characters (four groups) also pass mod-97.</summary>
    private static string NestedIban(FakeSecretFactory f)
    {
        for (int attempt = 0; attempt < 10_000; attempt++)
        {
            string outer = f.Iban("GB", 18, digitsOnly: true);
            if (FakeSecretFactory.IsMod97Valid(outer[..16]))
            {
                return FakeSecretFactory.Grouped(outer);
            }
        }

        throw new InvalidOperationException("no nested IBAN found");
    }

    [Theory]
    [MemberData(nameof(IbanBoundRows))]
    public void R2_5_iban_bounds_longest_first_and_shape(Row row) => Check(row);

    [Fact]
    public void R2_5_pan_with_a_valid_16_digit_prefix_is_redacted_whole()
    {
        var f = new FakeSecretFactory(5510);
        string prefix = f.LuhnDigits('4', 16);
        string body = prefix + f.Chars("0123456789", 2);
        string pan = Enumerable.Range(0, 10).Select(d => body + d).First(FakeSecretFactory.IsLuhnValid);
        string grouped = FakeSecretFactory.Grouped(pan);

        Check(PanHit("PAN 19 with a valid 16-digit prefix", $"card: {grouped} end", grouped));
    }

    // ---------------- Faramir R4 / Elrond R2-2: CUSTOM_TERM wins over the value allowlists ----------------

    public static TheoryData<string> AllowlistedTerms() =>
    [
        // Every §3.7 placeholder word, in the case written in the spec and in another case.
        "changeme", "change_me", "replace_me", "your-secret-here", "placeholder", "redacted", "dummy", "fake",
        "example", "todo", "SAS_KEY_VALUE", "Example", "Fake", "TODO",

        // One repeated character, placeholder shapes, and a known-public value.
        "zz", "xxxxxxxx", "<acme>", "%ACME%", "${ACME}", "__ACME__", "devstore" + "account1",
    ];

    [Theory]
    [MemberData(nameof(AllowlistedTerms))]
    public void R4_custom_terms_bypass_the_value_allowlists(string term)
    {
        string line = $"customer {term} Ltd";

        RedactedText result = new Redactor(KeyA(), [term]).Redact(line, File());

        Assert.Matches(@"^customer \[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\] Ltd$", result.Text);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.CustomTerm, Severity.Medium, true), (record.Category, record.Severity, record.Redacted));
    }

    [Fact]
    public void R4_a_known_public_custom_term_is_redacted_not_recorded_as_known_public()
    {
        string account = "devstore" + "account1";
        string line = $"DefaultEndpointsProtocol=http;AccountName={account};";

        RedactedText result = new Redactor(KeyA(), [account]).Redact(line, File());

        Assert.DoesNotContain(account, result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Records, r => r.Category == RedactionCategories.KnownPublic);
    }

    // ---------------- Faramir R5: CUSTOM_TERM capacity and construction failure ----------------

    [Fact]
    public void R5_ten_thousand_terms_of_up_to_100_characters_construct_and_match()
    {
        var f = new FakeSecretFactory(5700);
        List<string> terms = Enumerable.Range(0, 10_000).Select(i => "T" + f.NextAlnum(11 + (i % 89))).ToList();
        terms[9_999] = "T" + f.NextAlnum(99);
        Assert.Equal(100, terms.Max(t => t.Length));

        var redactor = new Redactor(KeyA(), terms);

        foreach (int i in new[] { 0, 4_321, 9_999 })
        {
            string line = $"hello {terms[i].ToLowerInvariant()} bye";
            Assert.Matches(@"^hello \[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\] bye$", redactor.Redact(line, File()).Text);
        }

        Assert.Equal("nothing here", redactor.Redact("nothing here", File()).Text);
    }

    [Theory]
    [InlineData("Zebrafin plc", "Zebra", "Zebrafin")]
    [InlineData("Zebrafin plc", "Zebrafin", "fin")]
    [InlineData("Zebrafin plc", "fin", "Zebrafin")]
    public void R5_the_longest_term_at_the_leftmost_position_wins(string line, string first, string second)
    {
        RedactedText result = new Redactor(KeyA(), [first, second]).Redact(line, File());

        Assert.Matches(@"^\[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\] plc$", result.Text);
        Assert.Single(result.Records);
    }

    [Fact]
    public void R5_repeated_and_adjacent_terms_are_each_found()
    {
        RedactedText result = new Redactor(KeyA(), ["acme"]).Redact("acme, ACME and Acme", File());

        Assert.Matches(@"^\[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\], \[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\] and \[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\]$", result.Text);
        Assert.Equal(3, result.Records.Count);
    }

    [Fact]
    public void R5_construction_failure_is_a_redaction_exception_that_quotes_no_term()
    {
        string term = "Zebrafin" + "Holdings";

        RedactionException ex = Assert.Throws<RedactionException>(() =>
            CustomTermMatcher.Create([term], _ => throw new NotSupportedException("automaton too large for " + term)));

        Assert.DoesNotContain("Zebrafin", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Null(ex.InnerException);
    }

    [Fact]
    public void R5_a_search_that_disagrees_with_the_term_set_fails_closed()
    {
        CustomTermMatcher matcher = CustomTermMatcher.Create(["alpha"], _ => SearchValues.Create(["beta"], StringComparison.OrdinalIgnoreCase));

        Assert.Throws<InvalidOperationException>(() => matcher.Matches("x beta y"));
    }

    // ---------------- Elrond R2-3: NI_NUMBER prefix table ----------------

    public static TheoryData<Row> NiPrefixRows()
    {
        var rows = new List<Row>();
        Row Ni(string name, string value) =>
            Hit(name, $"ni: {value}", value, RedactionCategories.NiNumber, Severity.Medium, RedactionDetectorIds.NiNumber);

        // First letter: every accepted letter (with second letter A), and every excluded letter.
        foreach (char c in "ABCEGHJKLMNOPRSTWXYZ")
        {
            rows.Add(Ni($"first letter {c}", $"{c}A123456C"));
        }

        foreach (char c in "DFIQUV")
        {
            rows.Add(Keep($"first letter {c} is not issued", $"ni: {c}A123456C"));
        }

        // Second letter: every accepted letter (with first letter A), and every excluded letter.
        foreach (char c in "ABCEGHJKLMNPRSTWXYZ")
        {
            rows.Add(Ni($"second letter {c}", $"A{c}123456C"));
        }

        foreach (char c in "DFIOQUV")
        {
            rows.Add(Keep($"second letter {c} is not issued", $"ni: A{c}123456C"));
        }

        foreach (char c in "ABCD")
        {
            rows.Add(Ni($"suffix {c}", $"JK123456{c}"));
        }

        rows.Add(Keep("suffix E", "ni: JK123456E"));
        rows.Add(Keep("no suffix", "ni: JK123456 x"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(NiPrefixRows))]
    public void R2_3_ni_prefix_and_suffix_table(Row row) => Check(row);

    // ---------------- Elrond R2-4: §3.5 quote forms crossed with charset members ----------------

    public static TheoryData<Row> EntropyCharsetRows()
    {
        var f = new FakeSecretFactory(5800);
        var rows = new List<Row>();
        foreach ((string form, string open, string close) in new[] { ("double", "\"", "\""), ("single", "'", "'"), ("verbatim", "@\"", "\""), ("raw", "\"\"\"", "\"\"\"") })
        {
            // Each special character joins two 20-character runs: without it in the class, neither half reaches 32.
            foreach (char c in "+/=_-")
            {
                string value = f.NextAlnum(20) + c + f.NextAlnum(20);
                rows.Add(Hit($"{form} quotes with '{c}'", $"v = {open}{value}{close};", value, RedactionCategories.HighEntropy, Severity.Low, RedactionDetectorIds.HighEntropyLiteral));
            }
        }

        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(EntropyCharsetRows))]
    public void R2_4_high_entropy_quote_forms_and_charset(Row row) => Check(row);

    // ---------------- Elrond R2-6: PHONE_UK geographic bounds ----------------

    public static TheoryData<Row> GeographicPhoneRows()
    {
        var rows = new List<Row>();
        Row Geo(string name, string line, string value) =>
            Hit(name, line, value, RedactionCategories.PhoneUk, Severity.Medium, RedactionDetectorIds.PhoneUkGeographic);

        rows.Add(Geo("8 middle characters", "Call +44 2071234568 now", "+44 2071234568"));
        rows.Add(Keep("7 middle characters", "Call +44 207123456 now"));
        rows.Add(Geo("12 middle characters", "Call +44 20712345678109 now", "+44 20712345678109"));

        // 13 middle characters: the match stops after 12 middle characters and one final digit.
        rows.Add(Geo("13 middle characters stop at 12", "Call +44 207123456781093 now", "+44 20712345678109"));
        rows.Add(Geo("space in the middle", "Call +44 20 7123 4568 now", "+44 20 7123 4568"));
        rows.Add(Geo("first digit 1", "Call +44 1171234568 now", "+44 1171234568"));
        rows.Add(Geo("first digit 3", "Call +44 3071234568 now", "+44 3071234568"));
        rows.Add(Keep("first digit 4", "Call +44 4071234568 now"));
        rows.Add(Keep("first digit 0", "Call +44 0071234568 now"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(GeographicPhoneRows))]
    public void R2_6_phone_uk_geographic_bounds(Row row) => Check(row);

    // ---------------- Elrond R2-7: EMAIL bounds and local-part members ----------------

    public static TheoryData<Row> EmailBoundRows()
    {
        var f = new FakeSecretFactory(5900);
        var rows = new List<Row>();
        Row Mail(string name, string address) =>
            Hit(name, $"Contact: {address} today", address, RedactionCategories.Email, Severity.Medium, RedactionDetectorIds.Email);
        string Lower(int n) => f.Chars("abcdefghijklmnopqrstuvwxyz0123456789", n);
        string Letters(int n) => f.Chars("abcdefghijklmnopqrstuvwxyz", n);

        rows.Add(Mail("local part 64", Lower(64) + "@corp-mail.io"));
        rows.Add(Keep("local part 65", $"Contact: {Lower(65)}@corp-mail.io today"));
        rows.Add(Mail("tld 24", "jane@corp-mail." + Letters(24)));
        rows.Add(Keep("tld 25", $"Contact: jane@corp-mail.{Letters(25)} today"));
        rows.Add(Mail("domain 253", "jane@" + Lower(253) + ".io"));
        rows.Add(Keep("domain 254", $"Contact: jane@{Lower(254)}.io today"));
        foreach (char c in "._%+-")
        {
            rows.Add(Mail($"local part with '{c}'", $"jane{c}doe@corp-mail.io"));
        }

        rows.Add(Mail("domain with '-' and '.'", "jane@mail.corp-x.io"));
        rows.Add(Mail("upper-case tld", "jane@corp-mail.IO"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(EmailBoundRows))]
    public void R2_7_email_bounds_and_members(Row row) => Check(row);

    // ---------------- Rows added from the mutation run (RA-1: each kills one surviving mutant) ----------------

    public static TheoryData<Row> MutationGapRows()
    {
        var f = new FakeSecretFactory(6000);
        var rows = new List<Row>();

        rows.Add(Keep("AKIA after an upper-case letter is kept", $"key X{f.AwsAccessKey()} end"));
        string cs = f.NextAlnum(20);
        rows.Add(Hit("§3.3 value stops at whitespace", $"Server=db.example;AccountKey={cs} ;", cs, RedactionCategories.DbPassword, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey));
        rows.Add(Hit("§3.4 value stops at ','", "token = Kq7Wm2xPz9,next", "Kq7Wm2xPz9", RedactionCategories.GenericSecret, Severity.High, RedactionDetectorIds.KeywordAssignment));
        string b32 = "AbCdEfGhIjKlMnOp" + "pOnMlKjIhGfEdCbA";
        rows.Add(Hit("single quotes, 32 characters", $"v = '{b32}';", b32, RedactionCategories.HighEntropy, Severity.Low, RedactionDetectorIds.HighEntropyLiteral));
        rows.Add(Keep("single quotes on an integrity line", $"  integrity: '{f.NextBase64(40)}'"));
        rows.Add(Keep("single quotes on a PublicKey= line", $"PublicKey='{f.NextBase64(40)}'"));
        rows.Add(Keep("allowlisted suffix in upper case", "Contact: jane@x.TEST today"));
        rows.Add(Keep("mobile followed by another digit", "Call 071234567890 now"));
        rows.Add(Keep("mobile after a letter", "Call x07123456789 now"));
        rows.Add(Keep("sort code after a letter", "sortCode: x12-34-56"));
        rows.Add(Keep("IBAN glued to lower-case letters", $"iban: {f.Iban("GB", 18)}xyz end"));
        rows.Add(Keep("PAN glued to a letter", $"card: {f.LuhnDigits('4', 16)}x end"));
        rows.Add(Keep("NI number glued to a letter", "ni: AB123456Cx"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(MutationGapRows))]
    public void Mutation_gap_rows(Row row) => Check(row);

    [Fact]
    public void A_flag_adjacent_to_a_redacted_span_is_recorded_separately_and_not_redacted()
    {
        // A custom term ending at '-' is adjacent to the IP: the §4 merge joins adjacent redacting spans, but a
        // flag-only span never joins a merge, so the IP stays visible with its own INFO record.
        RedactedText result = new Redactor(KeyA(), ["acme-"]).Redact("host acme-8.8.4.4 up", File());

        Assert.Matches(@"^host \[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\]8\.8\.4\.4 up$", result.Text);
        Assert.Equal(2, result.Records.Count);
        Assert.Contains(result.Records, r => r.Category == RedactionCategories.PublicIp && !r.Redacted);
    }

    [Fact]
    public void Custom_term_matches_do_not_overlap()
    {
        // Leftmost, then resume after the match (as a regex alternation would): "abab" in "ababab" is one match.
        RedactedText result = new Redactor(KeyA(), ["abab"]).Redact("x ababab y", File());

        Assert.Matches(@"^x \[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\]ab y$", result.Text);
    }

    // ---------------- Elrond RR-1: parts shorter than the match that start inside it ----------------
    // Since R3 a passing part can be shorter than the pattern minimum and start after the first group, so the
    // part-length bounds (MinIbanLength 15, MinPanDigits 13) and the inner starts are load-bearing on their own.
    // Values are built here and checked with local oracles (BigInteger ISO 7064 and table Luhn), which share
    // no code with DetectorChecks or FakeSecretFactory.

    public static TheoryData<Row> InnerPartRows()
    {
        var rows = new List<Row>();

        // IBAN: "AB12" + a 15-character part (4-4-4-3). The 19-character match and its 16-character prefix fail
        // mod-97, and no other part reaches 15 characters, so only the inner part can be redacted. A later match
        // cannot reach the part on its own: the pattern needs 16 characters.
        (string prefix, string part) = InnerIban();
        string groupedPart = FakeSecretFactory.Grouped(part);
        rows.Add(IbanHit("15-character IBAN part inside a longer match", $"ref {prefix} {groupedPart} end", groupedPart));

        // PAN: "9" + a 12-digit Luhn-valid part starting with 4. The 13-digit match fails the first-digit
        // check, and 12 digits is below the spec's 13-digit minimum, so the line is kept.
        string pan12 = InnerPan12();
        rows.Add(Keep("12-digit Luhn-valid part inside a 13-digit match is kept", $"card 9 {FakeSecretFactory.Grouped(pan12)} end"));

        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(InnerPartRows))]
    public void RR1_part_length_bounds_apply_to_parts_inside_a_longer_match(Row row) => Check(row);

    /// <summary>A prefix "AB" + two digits and a 15-character IBAN part; the whole and the first 16 characters fail.</summary>
    private static (string Prefix, string Part) InnerIban()
    {
        const string body = "R7K2M4P9T3X";
        string part = Enumerable.Range(10, 89).Select(k => "NO" + k.ToString("D2", CultureInfo.InvariantCulture) + body)
            .First(p => IndependentMod97(p) == 1);
        string prefix = Enumerable.Range(10, 90).Select(k => "AB" + k.ToString("D2", CultureInfo.InvariantCulture))
            .First(p => IndependentMod97(p + part) != 1 && IndependentMod97(p + part[..12]) != 1);

        Assert.Equal(1, IndependentMod97("GB82" + "WEST" + "12345698765432"));
        Assert.Equal(15, part.Length);
        Assert.Equal(1, IndependentMod97(part));
        return (prefix, part);
    }

    /// <summary>12 digits starting with 4 whose Luhn sum is valid.</summary>
    private static string InnerPan12()
    {
        const string body = "48203175396";
        string pan = Enumerable.Range(0, 10).Select(d => body + d.ToString(CultureInfo.InvariantCulture)).Single(IndependentLuhn);
        Assert.Equal(12, pan.Length);
        Assert.True(IndependentLuhn("79927398713") && !IndependentLuhn("79927398710"), "Luhn oracle self-check");
        return pan;
    }

    /// <summary>ISO 7064 MOD 97-10 remainder: first four characters moved to the end, letters as 10..35.</summary>
    private static int IndependentMod97(string compact)
    {
        string rearranged = compact[4..] + compact[..4];
        var number = new StringBuilder();
        foreach (char c in rearranged)
        {
            number.Append(char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10);
        }

        return (int)(BigInteger.Parse(number.ToString(), CultureInfo.InvariantCulture) % 97);
    }

    private static readonly int[] DoubledDigit = [0, 2, 4, 6, 8, 1, 3, 5, 7, 9];

    /// <summary>Luhn by lookup table, rightmost digit first.</summary>
    private static bool IndependentLuhn(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[digits.Length - 1 - i] - '0';
            sum += i % 2 == 1 ? DoubledDigit[d] : d;
        }

        return sum % 10 == 0;
    }

    // ---------------- Elrond A2: more CUSTOM_TERM matches on one line than detection rounds ----------------

    [Fact]
    public void A2_more_custom_term_matches_than_rounds_on_one_line_are_each_redacted()
    {
        // Every occurrence is a match (§3.6); UNSCANNABLE is only for the §3.9 limits. More occurrences than the
        // round bound catches a redactor that takes one term match per round and then gives up on the line.
        string[] terms = ["acme", "zebrafin", "contoso"];
        int count = PrTooling.Redaction.Redactor.DefaultMaxRounds + 4;
        string line = string.Join(", ", Enumerable.Range(0, count).Select(i => terms[i % terms.Length]));

        RedactedText result = new Redactor(KeyA(), terms).Redact(line, File());

        string one = @"\[\[REDACTED:CUSTOM_TERM:[0-9a-f]{8}\]\]";
        Assert.Matches("^" + string.Join(", ", Enumerable.Repeat(one, count)) + "$", result.Text);
        Assert.Equal(count, result.Records.Count);
        Assert.All(result.Records, r => Assert.Equal((RedactionCategories.CustomTerm, RedactionDetectorIds.CustomTerm, true), (r.Category, r.DetectorId, r.Redacted)));
    }
}
