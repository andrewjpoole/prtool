using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// WI-R2 author tests for the redaction-spec §3.3 to §3.6 detectors, §3.7 A1 and A13 (Galadriel).
/// Table-driven, one row per rule member, each input caught only by the rule under test (RA-2).
/// These do not count towards WI-R2 acceptance (RA-6: the §8 cases are Samwise's WI-R3b).
/// All secret- and PII-shaped values are generated at runtime; prefixes are split.
/// </summary>
public sealed partial class DetectorTests
{
    private const string Cs = "src/App/Settings.cs";

    /// <summary>(name, line, planted value or null when kept, category, severity, detector id).</summary>
    public sealed record Row(string Name, string Line, string? Value, string? Category = null, Severity Severity = Severity.Info, string? DetectorId = null, string Path = Cs)
    {
        public override string ToString() => Name;
    }

    private static Row Hit(string name, string line, string value, string category, Severity severity, string detectorId, string path = Cs) =>
        new(name, line, value, category, severity, detectorId, path);

    private static Row Keep(string name, string line, string path = Cs) => new(name, line, null, Path: path);

    private static void Check(Row row)
    {
        RedactedText result = RedactFile(row.Line, row.Path);
        if (row.Value is null)
        {
            Assert.True(row.Line == result.Text, $"{row.Name}: expected the line to be kept");
            Assert.True(result.Records.Count == 0, $"{row.Name}: expected no record");
            return;
        }

        Assert.False(result.Text.Contains(row.Value, StringComparison.Ordinal), $"{row.Name}: value leaked");

        // Exact span: the value, and nothing else, became one placeholder (a narrowed or widened span fails).
        int at = row.Line.IndexOf(row.Value, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{row.Name}: the value is not in the line");
        string expected = "^" + Regex.Escape(row.Line[..at]) + @"\[\[REDACTED:" + row.Category + @":[0-9a-f]{8}\]\]" + Regex.Escape(row.Line[(at + row.Value.Length)..]) + "$";
        Assert.True(Regex.IsMatch(result.Text, expected), $"{row.Name}: expected exactly the value redacted, got [{result.Text}]");
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((row.Name, row.Category, row.Severity, row.DetectorId, true), (row.Name, record.Category, record.Severity, record.DetectorId, record.Redacted));
    }

    private static TheoryData<Row> Data(IEnumerable<Row> rows)
    {
        var data = new TheoryData<Row>();
        foreach (Row row in rows)
        {
            data.Add(row);
        }

        return data;
    }

    // ---------------- §3.3 connection strings ----------------

    public static TheoryData<Row> ConnectionStringRows()
    {
        var f = new FakeSecretFactory(3300);
        string V() => f.NextAlnum(20);
        var rows = new List<Row>();

        // Line gate: each endpoint key on its own (with ';'), AccountKey (no §3.4 keyword) as the value.
        foreach ((string key, string category, Severity severity) in new[]
        {
            ("Endpoint=https://h.example/", RedactionCategories.ConnectionStringSecret, Severity.High),
            ("AccountName=acct", RedactionCategories.AzureStorageConnectionString, Severity.Critical),
            ("AccountEndpoint=https://h.example/", RedactionCategories.AzureCosmosKey, Severity.Critical),
            ("DefaultEndpointsProtocol=https", RedactionCategories.AzureStorageConnectionString, Severity.Critical),
            ("Server=db.example", RedactionCategories.DbPassword, Severity.Critical),
            ("Data Source=db.example", RedactionCategories.DbPassword, Severity.Critical),
            ("Host=db.example", RedactionCategories.DbPassword, Severity.Critical),
            ("host = db.example", RedactionCategories.DbPassword, Severity.Critical),
        })
        {
            string v = V();
            rows.Add(Hit($"gate {key}", $"{key};AccountKey={v};", v, category, severity, RedactionDetectorIds.ConnectionStringAccountKey));
        }

        string w = V();
        rows.Add(Keep("gate needs ';'", $"AccountName=acct AccountKey={w}"));
        rows.Add(Keep("gate needs an endpoint key", $"Foo=bar;AccountKey={w};"));
        rows.Add(Keep("gate key needs '='", $"Server db.example;AccountKey={w};"));

        // Each sensitive key. Category CONNSTR_SECRET (not GENERIC_SECRET) proves the §3.3 rule fired.
        foreach ((string key, string id) in new[]
        {
            ("AccountKey", RedactionDetectorIds.ConnectionStringAccountKey),
            ("SharedAccessKey", RedactionDetectorIds.ConnectionStringSharedAccessKey),
            ("SharedAccessSignature", RedactionDetectorIds.ConnectionStringSharedAccessSignature),
            ("Secret", RedactionDetectorIds.ConnectionStringSecret),
            ("Password", RedactionDetectorIds.ConnectionStringPassword),
            ("Pwd", RedactionDetectorIds.ConnectionStringPwd),
            ("AccessKey", RedactionDetectorIds.ConnectionStringAccessKey),
            ("ClientSecret", RedactionDetectorIds.ConnectionStringClientSecret),
            ("password", RedactionDetectorIds.ConnectionStringPassword),
        })
        {
            string v = V();
            rows.Add(Hit($"key {key}", $"Endpoint=https://h.example/;{key}={v};", v, RedactionCategories.ConnectionStringSecret, Severity.High, id));
        }

        string id1 = V();
        rows.Add(Hit("key Id on an App Configuration line", $"Endpoint=https://c.azconfig.io;Id={id1};", id1,
            RedactionCategories.AzureAppConfigConnectionString, Severity.Low, RedactionDetectorIds.ConnectionStringId));
        rows.Add(Keep("key Id elsewhere is kept", $"Endpoint=https://h.example/;Id={V()};"));
        string s1 = V();
        rows.Add(Hit("App Configuration Secret is critical", $"Endpoint=https://c.azconfig.io;Secret={s1};", s1,
            RedactionCategories.AzureAppConfigConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringSecret));
        rows.Add(Keep("SharedAccessKeyName is not a sensitive key", "Endpoint=sb://n.example/;SharedAccessKeyName=RootManageSharedAccessKey;"));

        // Category context, each alternative, and first match wins.
        foreach ((string name, string line, string category) in new[]
        {
            ("sb://", "Endpoint=sb://n.example/;AccountKey={0};", RedactionCategories.AzureServiceBusConnectionString),
            ("SharedAccessKeyName", "Endpoint=https://n.example/;SharedAccessKeyName=RootManageSharedAccessKey;AccountKey={0};", RedactionCategories.AzureServiceBusConnectionString),
            ("azconfig before sb", "Endpoint=sb://c.azconfig.io;AccountKey={0};", RedactionCategories.AzureAppConfigConnectionString),
            ("sb before cosmos", "AccountEndpoint=sb://n.example/;AccountKey={0};", RedactionCategories.AzureServiceBusConnectionString),
            ("cosmos before storage", "AccountEndpoint=https://h.example/;AccountName=acct;AccountKey={0};", RedactionCategories.AzureCosmosKey),
            ("storage before database", "Server=db.example;AccountName=acct;AccountKey={0};", RedactionCategories.AzureStorageConnectionString),
        })
        {
            string v = V();
            Severity severity = Severity.Critical;
            rows.Add(Hit($"category {name}", string.Format(System.Globalization.CultureInfo.InvariantCulture, line, v), v, category, severity, RedactionDetectorIds.ConnectionStringAccountKey));
        }

        string q = V();
        rows.Add(Hit("value stops at a quote", $"\"Server=db.example;AccountKey={q}\"", q, RedactionCategories.DbPassword, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey));
        string sq = V();
        rows.Add(Hit("value stops at a single quote", $"'Server=db.example;AccountKey={sq}'", sq, RedactionCategories.DbPassword, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(ConnectionStringRows))]
    public void Connection_strings(Row row)
    {
        Check(row);
        if (row.Name == "value stops at a quote")
        {
            Assert.EndsWith("]]\"", RedactFile(row.Line).Text, StringComparison.Ordinal);
        }

        if (row.Name == "value stops at a single quote")
        {
            Assert.EndsWith("]]'", RedactFile(row.Line).Text, StringComparison.Ordinal);
        }
    }

    // ---------------- §3.4 keyword assignments ----------------

    /// <summary>Eight distinct characters: entropy exactly 3.0 bits per character.</summary>
    private const string Distinct8 = "Kq7Wm2xP";

    public static TheoryData<Row> KeywordRows()
    {
        var f = new FakeSecretFactory(3400);
        string Q() => f.NextAlnum(12);
        var rows = new List<Row>();
        Row Generic(string name, string line, string value) =>
            Hit(name, line, value, RedactionCategories.GenericSecret, Severity.High, RedactionDetectorIds.KeywordAssignment);

        foreach (string key in new[]
        {
            "secret", "password", "passwd", "pwd", "token", "apikey", "api_key", "api-key", "accesskey", "access_key",
            "privatekey", "private-key", "clientsecret", "client_secret", "signingkey", "signing_key", "hmackey", "hmac-key",
            "credential", "connstr", "conn_str", "connectionstring", "connection-string", "connstring", "MY.DB_PASSWORD.value",
        })
        {
            string v = Q();
            rows.Add(Generic($"keyword {key}", $"{key} = \"{v}\";", v));
        }

        rows.Add(Keep("no keyword", $"username = \"{Q()}\";"));

        foreach (string op in new[] { ":", "=>", ":=", "=" })
        {
            string v = Q();
            rows.Add(Generic($"operator {op}", $"token {op} \"{v}\"", v));
        }

        foreach ((string name, string open, string close) in new[] { ("double", "\"", "\""), ("verbatim", "@\"", "\""), ("single", "'", "'"), ("backtick", "`", "`") })
        {
            string v = Q();
            rows.Add(Generic($"quote {name}", $"token = {open}{v}{close}", v));
        }

        string json = Q();
        rows.Add(Generic("json key", $"\"ClientSecret\": \"{json}\"", json));
        string six = f.NextAlnum(6);
        rows.Add(Generic("quoted 6", $"token = \"{six}\"", six));
        rows.Add(Keep("quoted 5", $"token = \"{f.NextAlnum(5)}\""));

        // Unquoted guards.
        rows.Add(Generic("unquoted 8 at entropy 3.0", $"API_KEY=-{Distinct8[1..]}", "-" + Distinct8[1..]));
        rows.Add(Keep("unquoted 7", $"API_KEY={Distinct8[..7]}"));
        rows.Add(Keep("unquoted below entropy 3.0", "API_KEY=Kq7Wm2xK"));

        // Counts 3,3,2,2,2,2,1,1 over 16: entropy 2.906, just under the bar.
        rows.Add(Keep("unquoted just below entropy 3.0", "API_KEY=1112223344556678"));
        rows.Add(Keep("unquoted identifier", "password = configuration;"));
        rows.Add(Generic("unquoted identifier shape with a digit", $"API_KEY={Distinct8}", Distinct8));
        rows.Add(Keep("unquoted member access", "options.ClientSecret = options.ClientSecret;"));
        rows.Add(Keep("unquoted index", "options.ClientSecret = configuration[\"X\"];"));
        rows.Add(Keep("unquoted call", "var token = GetTokenFromVault(\"X\");"));
        string bracket = "[" + Distinct8;
        rows.Add(Generic("unquoted bracket without identifier", $"password={bracket}", bracket));
        string dashed = "abc-" + Distinct8;
        rows.Add(Generic("unquoted identifier then other text", $"password={dashed}", dashed));
        string digitCall = "9Kq7Wm2(xP";
        rows.Add(Generic("unquoted digit first then a call shape", $"password={digitCall}", digitCall));
        string digitFirst = "9" + Distinct8;
        rows.Add(Generic("unquoted starting with a digit", $"password={digitFirst}", digitFirst));
        rows.Add(Keep("declaration without a value", "public string ClientSecret { get; set; }"));
        rows.Add(Keep("placeholder ${...}", "\"ClientSecret\": \"${CLIENT_SECRET}\""));
        rows.Add(Keep("placeholder <...>", "\"ClientSecret\": \"<your-secret>\""));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(KeywordRows))]
    public void Keyword_assignments(Row row) => Check(row);

    [Fact]
    public void Placeholder_text_never_acts_as_a_keyword_key()
    {
        // Without masking, the category name GENERIC_SECRET is a §3.4 key and the text after the
        // placeholder becomes its "value".
        string line = "[[REDACTED:GENERIC_SECRET:0123abcd]]x9Kq2Wm7Zp";

        Check(Keep("placeholder as key", line));
    }

    // ---------------- §3.5 high-entropy literals ----------------

    /// <summary>16 distinct characters, each twice: entropy exactly 4.0 over 32 characters.</summary>
    private static string Base64At4() => "AbCdEfGhIjKlMnOp" + "pOnMlKjIhGfEdCbA";

    public static TheoryData<Row> EntropyRows()
    {
        var f = new FakeSecretFactory(3500);
        var rows = new List<Row>();
        Row Hi(string name, string line, string value, string path = Cs) =>
            Hit(name, line, value, RedactionCategories.HighEntropy, Severity.Low, RedactionDetectorIds.HighEntropyLiteral, path);

        string b = Base64At4();
        rows.Add(Hi("base64 32 at entropy 4.0", $"v = \"{b}\";", b));
        rows.Add(Keep("base64 31 at entropy over 4.0", "v = \"ABCDEFGHIJKLMNOPQRSTUVWXYZabcde\";"));
        rows.Add(Keep("base64 32 below entropy 4.0", "v = \"" + b[..31] + "b\";"));
        string u = "-_" + f.NextAlnum(36);
        rows.Add(Hi("base64url", $"v = \"{u}\";", u));
        string s = f.NextBase64(40);
        rows.Add(Hi("single quotes", $"v = '{s}';", s));
        string at = f.NextAlnum(40);
        rows.Add(Hi("verbatim", $"v = @\"{at}\";", at));
        string raw = f.NextAlnum(40);
        rows.Add(Hi("raw literal", $"v = \"\"\"{raw}\"\"\";", raw));
        rows.Add(Keep("not quoted", $"v = {f.NextAlnum(40)};"));

        // Hex: 8 distinct digits, 5 each = entropy exactly 3.0 over 40 (below the base64 4.0 bar).
        string hex = string.Concat(Enumerable.Repeat("0123abcd", 5));
        rows.Add(Hi("hex 40 at entropy 3.0", $"v = \"{hex}\";", hex));
        rows.Add(Keep("hex 40 below entropy 3.0", "v = \"" + string.Concat(Enumerable.Repeat("0123abc", 5)) + "00000\";"));
        rows.Add(Keep("hex 39 at entropy over 3.0", "v = \"0123456789abcdef0123456789abcdef0123456\";"));

        // Counts 6,6,5,5,5,5,4,4 over 40: entropy 2.985, just under the hex bar.
        rows.Add(Keep("hex 40 just below entropy 3.0", "v = \"0000001111112222233333444445555566667777\";"));
        rows.Add(Keep("non-hex 40 at entropy 3.0", "v = \"" + string.Concat(Enumerable.Repeat("0123abcg", 5)) + "\";"));

        foreach (string word in new[] { "sha", "commit", "hash", "digest", "etag", "checksum", "SHA" })
        {
            rows.Add(Keep($"hex 40 on a {word} line", $"{word} = \"{hex}\";"));
        }

        string hex64 = string.Concat(Enumerable.Repeat("0123abcd", 8));
        rows.Add(Keep("hex 64 on a hash line", $"hash = \"{hex64}\";"));
        string hex48 = string.Concat(Enumerable.Repeat("0123abcd", 6));
        rows.Add(Hi("hex 48 on a hash line", $"hash = \"{hex48}\";", hex48));
        string nonHex = f.NextAlnum(40);
        rows.Add(Hi("non-hex 40 on a commit line", $"commit = \"{nonHex}\";", nonHex));

        rows.Add(Keep("lockfile", $"  \"x\": \"{f.NextBase64(40)}\",", "web/package-lock.json"));
        rows.Add(Keep("integrity line", $"  integrity: \"{f.NextBase64(40)}\""));
        rows.Add(Keep("strong-name PublicKey= line", $"PublicKey=\"{f.NextBase64(40)}\""));
        string notPk = f.NextBase64(40);
        rows.Add(Hi("publickey in other case is scanned", $"publickey=\"{notPk}\"", notPk));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(EntropyRows))]
    public void High_entropy_literals(Row row) => Check(row);

    // ---------------- §3.6 personal, financial and identifier data ----------------

    public static TheoryData<Row> EmailRows()
    {
        var rows = new List<Row>();
        Row Mail(string name, string address) =>
            Hit(name, $"Contact: {address} today", address, RedactionCategories.Email, Severity.Medium, RedactionDetectorIds.Email);

        rows.Add(Mail("company address", "jane.doe" + "@corp-mail.io"));
        rows.Add(Mail("noreply address", "123+user" + "@users.noreply.github.com"));
        rows.Add(Mail("other github user", "jane" + "@github.com"));
        rows.Add(Mail("subdomain of example.com", "jane" + "@mail.example.com"));
        rows.Add(Mail("example.com as a prefix", "jane" + "@example.com.corp-mail.io"));
        rows.Add(Mail("suffix needs its dot", "jane" + "@corp.mytest"));
        foreach (string domain in new[] { "example.com", "example.org", "example.net", "EXAMPLE.COM", "app.example", "x.test", "x.invalid", "x.localhost" })
        {
            rows.Add(Keep($"allowlisted domain {domain}", $"Contact: jane@{domain} today"));
        }

        rows.Add(Keep("git@github.com", "git clone git@github.com:o/r.git"));
        rows.Add(Keep("git@ssh.dev.azure.com", "git clone git@ssh.dev.azure.com:v3/o/p/r"));
        rows.Add(Keep("single-letter tld", "Contact: jane@h.c today"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(EmailRows))]
    public void Email(Row row) => Check(row);

    public static TheoryData<Row> PhoneRows()
    {
        var rows = new List<Row>();
        Row Phone(string name, string number, string id) =>
            Hit(name, $"Call {number} now", number, RedactionCategories.PhoneUk, Severity.Medium, id);

        rows.Add(Phone("mobile spaced", "07123 456 789", RedactionDetectorIds.PhoneUkMobile));
        rows.Add(Phone("mobile compact", "07123456789", RedactionDetectorIds.PhoneUkMobile));
        rows.Add(Phone("mobile +44 spaced", "+44 7123 456789", RedactionDetectorIds.PhoneUkMobile));
        rows.Add(Phone("mobile +44 compact", "+447123456789", RedactionDetectorIds.PhoneUkMobile));
        rows.Add(Phone("mobile just above the drama range", "07700 901000", RedactionDetectorIds.PhoneUkMobile));
        rows.Add(Phone("geographic +44", "+44 20 1234 5678", RedactionDetectorIds.PhoneUkGeographic));
        rows.Add(Keep("drama low", "Call 07700 900000 now"));
        rows.Add(Keep("drama high", "Call 07700 900999 now"));
        rows.Add(Keep("drama +44", "Call +44 7700 900123 now"));
        rows.Add(Keep("not 07", "Call 08123 456789 now"));
        rows.Add(Keep("geographic +44 4", "Call +44 4123 456789 now"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(PhoneRows))]
    public void Phone_uk(Row row) => Check(row);

    public static TheoryData<Row> BankRows()
    {
        var rows = new List<Row>();
        foreach (string context in new[] { "sortCode", "sort_code", "Sort Code", "SORTCODE" })
        {
            rows.Add(Hit($"sort code with {context}", $"{context}: 12-34-56", "12-34-56", RedactionCategories.UkSortCode, Severity.Medium, RedactionDetectorIds.UkSortCode));
        }

        rows.Add(Keep("date without context", "date: 12-05-24"));
        rows.Add(Keep("sort code shape too long", "sortCode: 12-34-567"));

        foreach (string context in new[] { "accountNumber", "account_no", "Account Num", "ACCOUNTNO" })
        {
            rows.Add(Hit($"account number with {context}", $"{context}: 12345678", "12345678", RedactionCategories.UkAccountNumber, Severity.Medium, RedactionDetectorIds.UkAccountNumber));
        }

        rows.Add(Keep("8 digits without context", "id: 12345678"));
        rows.Add(Keep("account 7 digits", "accountNumber: 1234567"));
        rows.Add(Keep("account 9 digits", "accountNumber: 123456789"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(BankRows))]
    public void Sort_code_and_account_number(Row row) => Check(row);

    public static TheoryData<Row> IbanRows()
    {
        var f = new FakeSecretFactory(3600);
        var rows = new List<Row>();
        Row Iban(string name, string line, string value) =>
            Hit(name, line, value, RedactionCategories.Iban, Severity.Medium, RedactionDetectorIds.Iban);

        string gb = f.Iban("GB", 18);
        rows.Add(Iban("compact", $"iban: {gb}", gb));
        string spaced = FakeSecretFactory.Grouped(f.Iban("DE", 18, digitsOnly: true));
        rows.Add(Iban("spaced", $"iban: {spaced}", spaced));
        rows.Add(Keep("bad check digits", $"iban: {FakeSecretFactory.BreakIban(f.Iban("GB", 18))}"));
        rows.Add(Keep("published example", "iban: GB82" + "WEST" + "1234" + "5698" + "7654" + "32"));
        rows.Add(Keep("lower case", $"iban: {f.Iban("GB", 18).ToLowerInvariant()}"));

        // A 16-character IBAN followed by a four-letter word: the greedy match swallows the word.
        string be = FakeSecretFactory.Grouped(f.Iban("BE", 12, digitsOnly: true));
        rows.Add(Iban("trailing word trimmed", $"iban: {be} DATA", be));
        string nl = FakeSecretFactory.Grouped(f.Iban("NL", 14));
        rows.Add(Iban("leading group trimmed", $"ref AB12 {nl}", nl));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(IbanRows))]
    public void Iban(Row row)
    {
        Check(row);
        if (row.Name.EndsWith("trimmed", StringComparison.Ordinal))
        {
            string text = RedactFile(row.Line).Text;
            Assert.True(text.Contains(" DATA", StringComparison.Ordinal) || text.Contains("AB12 ", StringComparison.Ordinal), row.Name);
        }
    }

    public static TheoryData<Row> PanRows()
    {
        var f = new FakeSecretFactory(3700);
        var rows = new List<Row>();
        Row Pan(string name, string value) =>
            Hit(name, $"card: {value}", value, RedactionCategories.CardPan, Severity.Medium, RedactionDetectorIds.CardPan);

        foreach (char first in "23456")
        {
            rows.Add(Pan($"first digit {first}", f.LuhnDigits(first, 16)));
        }

        foreach (char first in "1789")
        {
            rows.Add(Keep($"first digit {first}", $"card: {f.LuhnDigits(first, 16)}"));
        }

        rows.Add(Pan("13 digits", f.LuhnDigits('4', 13)));
        rows.Add(Pan("19 digits", f.LuhnDigits('4', 19)));
        rows.Add(Keep("12 digits", $"card: {f.LuhnDigits('4', 12)}"));
        rows.Add(Keep("20 digits", $"card: {f.LuhnDigits('4', 20)}"));
        rows.Add(Keep("fails Luhn", $"card: {FakeSecretFactory.BreakLuhn(f.LuhnDigits('4', 16))}"));
        rows.Add(Pan("spaced", FakeSecretFactory.Grouped(f.LuhnDigits('5', 16))));
        rows.Add(Pan("dashed", FakeSecretFactory.Grouped(f.LuhnDigits('5', 16), '-')));
        // Listed independently of the implementation, so removing a member is caught (RA-2).
        foreach (string pan in new[] { "4111" + "1111" + "1111" + "1111", "4242" + "4242" + "4242" + "4242", "5555" + "5555" + "5555" + "4444", "3782" + "8224" + "6310" + "005" })
        {
            rows.Add(Keep($"published test PAN {pan[..4]}", $"card: {pan}"));
        }

        string inner = FakeSecretFactory.Grouped(f.LuhnDigits('4', 16));
        rows.Add(Pan("leading digit trimmed", "7 " + inner) with { Line = $"card: 7 {inner}", Value = inner });
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(PanRows))]
    public void Card_pan(Row row)
    {
        Check(row);
        if (row.Name == "leading digit trimmed")
        {
            Assert.StartsWith("card: 7 [[REDACTED:CARD_PAN:", RedactFile(row.Line).Text, StringComparison.Ordinal);
        }
    }

    public static TheoryData<Row> NiRows()
    {
        var rows = new List<Row>();
        Row Ni(string name, string value) =>
            Hit(name, $"ni: {value}", value, RedactionCategories.NiNumber, Severity.Medium, RedactionDetectorIds.NiNumber);

        rows.Add(Ni("compact", "AB" + "123456C"));
        rows.Add(Ni("spaced", "AB" + " 12 34 56 C"));
        rows.Add(Ni("suffix D", "JK" + "123456D"));
        foreach (string prefix in new[] { "BG", "GB", "NK", "KN", "NT", "TN", "ZZ" })
        {
            rows.Add(Keep($"rejected prefix {prefix}", $"ni: {prefix}123456C"));
        }

        rows.Add(Keep("HMRC example QQ", "ni: QQ" + "123456C"));
        rows.Add(Keep("first letter D", "ni: DA" + "123456C"));
        rows.Add(Keep("second letter O", "ni: AO" + "123456C"));
        rows.Add(Keep("suffix E", "ni: AB" + "123456E"));
        rows.Add(Keep("lower case", "ni: ab" + "123456c"));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(NiRows))]
    public void Ni_number(Row row) => Check(row);

    public static TheoryData<Row> AzureIdRows()
    {
        var f = new FakeSecretFactory(3800);
        string Guid() => f.Chars("0123456789abcdef", 8) + "-" + f.Chars("0123456789abcdef", 4) + "-4" + f.Chars("0123456789abcdef", 3) + "-a" + f.Chars("0123456789abcdef", 3) + "-" + f.Chars("0123456789abcdef", 12);
        var rows = new List<Row>();
        foreach (string context in new[]
        {
            "TenantId", "tenant_id", "client-id", "ClientId", "AppId", "ApplicationId", "SubscriptionId", "ObjectId",
            "PrincipalId", "DirectoryId", "InstrumentationKey", "AZURE_TENANT_ID", "AZURE_CLIENT_ID", "application id",
        })
        {
            string g = Guid();
            rows.Add(Hit($"context {context}", $"\"{context}\": \"{g}\"", g, RedactionCategories.AzureId, Severity.Low, RedactionDetectorIds.AzureId));
        }

        rows.Add(Keep("no context", $"\"Id\": \"{Guid()}\""));
        rows.Add(Keep("ProjectGuid in a csproj", $"<ProjectGuid>{{{Guid().ToUpperInvariant()}}}</ProjectGuid>", "src/A/A.csproj"));
        rows.Add(Keep("all-zero GUID", "\"TenantId\": \"00000000-0000-0000-0000-000000000000\""));
        rows.Add(Keep("one repeated digit", "\"TenantId\": \"ffffffff-ffff-ffff-ffff-ffffffffffff\""));
        rows.Add(Keep("one repeated digit, mixed case", "\"TenantId\": \"AAAAaaaa-aaaa-AAAA-aaaa-aaaaaaaaaaaa\""));
        string almost = "00000000-0000-0000-0000-000000000001";
        rows.Add(Hit("one digit differs", $"\"TenantId\": \"{almost}\"", almost, RedactionCategories.AzureId, Severity.Low, RedactionDetectorIds.AzureId));
        return Data(rows);
    }

    [Theory]
    [MemberData(nameof(AzureIdRows))]
    public void Azure_id(Row row) => Check(row);

    public static TheoryData<string, string, bool> PublicIpRows() => new()
    {
        { "public", "host 8.8.4.4 here", true },
        { "10/8", "host 10.1.2.3 here", false },
        { "172.16/12 low", "host 172.16.0.1 here", false },
        { "172.16/12 high", "host 172.31.255.1 here", false },
        { "below 172.16", "host 172.15.0.1 here", true },
        { "above 172.31", "host 172.32.0.1 here", true },
        { "192.168/16", "host 192.168.1.1 here", false },
        { "192.169", "host 192.169.1.1 here", true },
        { "loopback", "host 127.0.0.1 here", false },
        { "link-local", "host 169.254.1.1 here", false },
        { "169.253", "host 169.253.1.1 here", true },
        { "doc 192.0.2", "host 192.0.2.10 here", false },
        { "192.0.3", "host 192.0.3.10 here", true },
        { "doc 198.51.100", "host 198.51.100.10 here", false },
        { "198.51.101", "host 198.51.101.10 here", true },
        { "doc 203.0.113", "host 203.0.113.10 here", false },
        { "203.0.114", "host 203.0.114.10 here", true },
        { "octet over 255", "host 256.1.1.1 here", false },
        { "version line", "Version 8.8.4.4", false },
    };

    [Theory]
    [MemberData(nameof(PublicIpRows))]
    public void Public_ip_is_flagged_and_never_redacted(string name, string line, bool flagged)
    {
        RedactedText result = RedactFile(line);

        Assert.True(line == result.Text, name);
        if (flagged)
        {
            RedactionRecord record = Assert.Single(result.Records);
            Assert.Equal((RedactionCategories.PublicIp, Severity.Info, RedactionDetectorIds.PublicIp, false),
                (record.Category, record.Severity, record.DetectorId, record.Redacted));
        }
        else
        {
            Assert.True(result.Records.Count == 0, name);
        }
    }

    // ---------------- CUSTOM_TERM ----------------

    private static RedactedText RedactWithTerms(string text, params string[] terms) =>
        new Redactor(KeyA(), terms).Redact(text, File());

    [Theory]
    [InlineData("Zebrafin", "We bank with Zebrafin.", "Zebrafin")]
    [InlineData("Zebrafin", "We bank with ZEBRAFIN.", "ZEBRAFIN")]
    [InlineData("zebrafin", "host zebrafinprod.corp", "zebrafin")]
    [InlineData("  Zebrafin\r", "We bank with Zebrafin.", "Zebrafin")]
    [InlineData("a.b", "see a.b here", "a.b")]
    public void Custom_terms_are_redacted_case_insensitively_as_literals(string term, string line, string value)
    {
        RedactedText result = RedactWithTerms(line, term);

        Assert.DoesNotContain(value, result.Text, StringComparison.Ordinal);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.CustomTerm, Severity.Medium, RedactionDetectorIds.CustomTerm), (record.Category, record.Severity, record.DetectorId));
    }

    [Theory]
    [InlineData("a.b", "see axb here")]
    [InlineData("Zebrafin", "nothing to see")]
    [InlineData("", "We bank with Zebrafin.")]
    [InlineData("   ", "We bank with Zebrafin.")]
    public void Custom_terms_match_nothing_else(string term, string line)
    {
        RedactedText result = RedactWithTerms(line, term);

        Assert.Equal(line, result.Text);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void Without_custom_terms_nothing_is_a_custom_term() =>
        Assert.Equal("We bank with Zebrafin.", RedactFile("We bank with Zebrafin.").Text);

    [Fact]
    public void Custom_terms_refuse_null_and_line_breaks_without_quoting_the_term()
    {
        Assert.Throws<ArgumentNullException>(() => new Redactor(KeyA(), (IEnumerable<string>)null!));
        Assert.Throws<ArgumentException>(() => new Redactor(KeyA(), [null!]));
        ArgumentException ex = Assert.Throws<ArgumentException>(() => new Redactor(KeyA(), ["Zebra\nfin"]));
        Assert.DoesNotContain("Zebra", ex.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new Redactor(KeyA(), ["Zebra\rfin"]));
    }

    [Fact]
    public void Custom_term_sits_before_public_ip_in_the_run_order()
    {
        IReadOnlyList<LineDetector> detectors = Detectors.WithCustomTerms(["x"]);

        Assert.Equal(RedactionDetectorIds.CustomTerm, detectors[^2].Id);
        Assert.Equal(RedactionDetectorIds.PublicIp, detectors[^1].Id);
        Assert.DoesNotContain(Detectors.WithCustomTerms([]), d => d.Id == RedactionDetectorIds.CustomTerm);
    }

    [Fact]
    public void The_only_public_constructors_take_a_key_and_optionally_custom_terms()
    {
        // Elrond WI-R1 A8: a public known-public or round-bound seam would be a fail-open lever.
        string[] constructors = typeof(Redactor).GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Select(c => string.Join(",", c.GetParameters().Select(p => p.ParameterType.Name)))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["RedactionKey", "RedactionKey,IEnumerable`1"], constructors);
    }

    // ---------------- §3.7 known-public reachability (case 28) ----------------

    private static string Sha256(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    [Theory]
    [InlineData("\"AzureWebJobsStorage\": \"{0}\"")]
    [InlineData("\"ConnectionStrings\": {{ \"Storage\": \"{0}\" }}")]
    [InlineData("StorageConnectionString={0}")]
    [InlineData("{0};DevelopmentStorageProxyUri=http://127.0.0.1")]
    public void The_storage_emulator_shortcut_is_reachable_and_recorded_as_known_public(string template)
    {
        string shortcut = "UseDevelopment" + "Storage=true";
        Assert.Contains(Sha256(shortcut), (IReadOnlySet<string>)KnownPublicValueHashes.Sha256);
        string line = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, shortcut);

        RedactedText result = RedactFile(line, "local.settings.json");

        Assert.Equal(line, result.Text);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.KnownPublic, Severity.Info, false), (record.Category, record.Severity, record.Redacted));
        Assert.Equal(line.IndexOf(shortcut, StringComparison.Ordinal) + 1, record.StartCol);
    }

    [Theory]
    [InlineData("DefaultEndpointsProtocol=http;AccountName={0};BlobEndpoint=http://127.0.0.1:10000/{0};")]
    [InlineData("AccountName={0}")]
    [InlineData("\"accountname = {0}\"")]
    public void The_storage_emulator_account_name_is_reachable_and_recorded_as_known_public(string template)
    {
        string account = "devstore" + "account1";
        Assert.Contains(Sha256(account), (IReadOnlySet<string>)KnownPublicValueHashes.Sha256);
        string line = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, account);

        RedactedText result = RedactFile(line, "local.settings.json");

        Assert.Equal(line, result.Text);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.KnownPublic, Severity.Info, false), (record.Category, record.Severity, record.Redacted));
    }

    [Theory]
    [InlineData("UseDevelopmentStorage=false")]
    [InlineData("UseDevelopmentStorage=True")]
    [InlineData("DefaultEndpointsProtocol=https;AccountName=prodacct01;")]
    public void A_probe_value_that_is_not_known_public_is_neither_redacted_nor_recorded(string line)
    {
        RedactedText result = RedactFile(line, "local.settings.json");

        Assert.Equal(line, result.Text);
        Assert.Empty(result.Records);
    }

    [Theory]
    [InlineData("DefaultEndpointsProtocol=http;AccountName=acct;AccountKey={0};")]
    [InlineData("AccountEndpoint=https://localhost:8081/;AccountKey={0};")]
    [InlineData("\"AccountKey\": \"{0}\"")]
    public void An_emulator_key_span_is_exact_and_recorded_once(string template)
    {
        // The two emulator keys are key-shaped, so the test hashes its own fake (redaction-spec §8 case 28).
        string fake = new FakeSecretFactory(3900).StorageKeyShape();
        var redactor = new Redactor(KeyA(), new HashSet<string>(StringComparer.Ordinal) { Sha256(fake) });
        string line = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, fake);

        RedactedText result = redactor.Redact(line, File("local.settings.json"));

        Assert.Equal(line, result.Text);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.KnownPublic, Severity.Info, false), (record.Category, record.Severity, record.Redacted));
    }

    // ---------------- Faramir WI-R1 A1 and A13 ----------------

    public static TheoryData<string, string, bool> IntegrityRows()
    {
        var f = new FakeSecretFactory(4000);
        string K() => f.StorageKeyShape();
        return new TheoryData<string, string, bool>
        {
            { "comment with the bare word", $"// integrity {K()}", true },
            { "bare word in prose", $"check integrity of {K()}", true },
            { "yaml integrity:", $"integrity: {K()}", false },
            { "attribute integrity=", $"integrity={K()}", false },
            { "spaced integrity =", $"integrity = {K()}", false },
            { "json \"integrity\":", $"\"integrity\": {K()}", false },
            { "json \"contentHash\":", $"\"contentHash\": {K()}", false },
            { "sha512-", $"resolved: sha512-{K()}", false },
        };
    }

    [Theory]
    [MemberData(nameof(IntegrityRows))]
    public void A1_only_structured_integrity_forms_skip_the_storage_key_detector(string name, string line, bool redacted)
    {
        RedactedText result = RedactFile(line, "docs/notes.txt");

        Assert.True(redacted == (result.Text != line), name);
        Assert.Equal(redacted ? 1 : 0, result.Records.Count);
    }

    public static TheoryData<string, string, string?> TokenBoundaryRows()
    {
        var f = new FakeSecretFactory(4100);
        string gh = f.GitHubToken();
        string pat = f.GitHubFineGrainedToken();
        string sk = f.LlmKey();
        string aws = f.AwsAccessKey();
        string wh = f.WebhookSecret();
        string sk2 = f.LlmKey();
        return new TheoryData<string, string, string?>
        {
            { "digits before ghp_", "old mode 100644" + gh, gh },
            { "letter before ghp_", "x" + gh, gh },
            { "digits before github_pat_", "1" + pat, pat },
            { "digit before sk-", "1" + sk, sk },
            { "underscore before sk-", "_" + sk, sk },
            { "letter before sk- is kept", "a" + sk2, null },
            { "digit before AKIA", "1" + aws, aws },
            { "letter before AKIA is kept", "x" + f.AwsAccessKey(), null },
            { "digit before whsec_", "9" + wh, wh },
        };
    }

    [Theory]
    [MemberData(nameof(TokenBoundaryRows))]
    public void A13_token_left_boundaries(string name, string line, string? token)
    {
        RedactedText result = RedactFile(line);

        if (token is null)
        {
            Assert.True(line == result.Text, name);
        }
        else
        {
            Assert.False(result.Text.Contains(token, StringComparison.Ordinal), name);
        }
    }
}
