using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// M0-plan WI-14 (b): the known public emulator value hashes of redaction-spec §3.7.
/// The type is internal and read by reflection so this test needs no InternalsVisibleTo change
/// (WI-R1 owns that csproj edit); once WI-R1 is merged it may use the type directly.
/// Test values are built at runtime so no key-shaped literal is committed.
/// </summary>
public sealed partial class KnownPublicValueHashesTests
{
    private const string TypeName = "PrTooling.Redaction.KnownPublicValueHashes";

    private sealed record Entry(string Label, string Sha256, Uri Source);

    private static Type HashesType() =>
        typeof(RedactionTelemetry).Assembly.GetType(TypeName, throwOnError: true)!;

    private static List<Entry> Entries()
    {
        object entries = HashesType().GetProperty("Entries", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var result = new List<Entry>();
        foreach (object e in (IEnumerable)entries)
        {
            Type t = e.GetType();
            result.Add(new Entry(
                (string)t.GetProperty("Label")!.GetValue(e)!,
                (string)t.GetProperty("Sha256")!.GetValue(e)!,
                (Uri)t.GetProperty("Source")!.GetValue(e)!));
        }

        return result;
    }

    private static IReadOnlySet<string> HashSet() =>
        (IReadOnlySet<string>)HashesType().GetProperty("Sha256", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    // Same computation as the engine's KnownPublicValues.Contains (WI-R1): SHA-256 of the UTF-8 bytes, lowercase hex.
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex LowerHex64();

    [Fact]
    public void Type_is_internal_so_the_set_is_not_public_surface()
    {
        Assert.False(HashesType().IsPublic);
    }

    [Fact]
    public void There_is_one_entry_per_value_named_in_spec_3_7()
    {
        List<Entry> entries = Entries();

        Assert.Equal(4, entries.Count);
        Assert.Equal(entries.Count, entries.Select(e => e.Label).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_hash_is_lowercase_64_hex_and_unique()
    {
        List<Entry> entries = Entries();

        Assert.All(entries, e => Assert.Matches(LowerHex64(), e.Sha256));
        Assert.Equal(entries.Count, entries.Select(e => e.Sha256).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_entry_cites_a_microsoft_learn_page_over_https()
    {
        Assert.All(Entries(), e =>
        {
            Assert.Equal(Uri.UriSchemeHttps, e.Source.Scheme);
            Assert.Equal("learn.microsoft.com", e.Source.Host);
            Assert.True(e.Source.AbsolutePath.Length > 1, $"{e.Label}: cite the page, not the site root");
        });
    }

    [Fact]
    public void Hash_set_is_exactly_the_entry_hashes()
    {
        IReadOnlySet<string> set = HashSet();

        Assert.True(set.SetEquals(Entries().Select(e => e.Sha256)));
    }

    [Fact]
    public void Runtime_built_documented_values_are_in_the_set()
    {
        // Built from fragments so neither string is a committed literal. The two 88-character keys
        // are deliberately not rebuilt here: any reconstructible form would put the key in the repo.
        // Verify those by recomputing from the cited pages (see KnownPublicValueHashes remarks).
        string accountName = string.Concat("devstore", "account", 1.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string shortcut = string.Concat("UseDevelopment", "Storage", "=", bool.TrueString.ToLowerInvariant());

        IReadOnlySet<string> set = HashSet();
        Assert.Contains(Hash(accountName), set);
        Assert.Contains(Hash(shortcut), set);
    }

    [Fact]
    public void Near_misses_are_not_in_the_set()
    {
        string accountName = string.Concat("devstore", "account", "1");
        string[] nearMisses =
        [
            accountName.ToUpperInvariant(),
            accountName + "\n",
            " " + accountName,
            string.Concat("devstore", "account", "2"),
            string.Concat("UseDevelopment", "Storage", "=", "True"),
            string.Concat("UseDevelopment", "Storage", "=", "true;"),
        ];

        IReadOnlySet<string> set = HashSet();
        Assert.All(nearMisses, v => Assert.DoesNotContain(Hash(v), set));
    }

    [Fact]
    public void Random_storage_key_shaped_values_are_not_in_the_set()
    {
        IReadOnlySet<string> set = HashSet();
        for (int i = 0; i < 64; i++)
        {
            string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
            Assert.Equal(88, key.Length);
            Assert.DoesNotContain(Hash(key), set);
        }
    }

    [Fact]
    public void Source_file_holds_no_key_shaped_literal()
    {
        string path = Path.Combine(SolutionRoot(), "src", "PrTooling.Redaction", "KnownPublicValueHashes.cs");
        string text = File.ReadAllText(path);

        Assert.DoesNotMatch(StorageKeyShape(), text);
        Assert.DoesNotContain(string.Concat("devstore", "account"), text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(string.Concat("UseDevelopment", "Storage="), text, StringComparison.OrdinalIgnoreCase);
    }

    // Redaction-spec §3.2 AZURE_STORAGE_KEY shape.
    [GeneratedRegex("[A-Za-z0-9+/]{86}==")]
    private static partial Regex StorageKeyShape();

    private static string SolutionRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found above the test output directory.");
    }
}
