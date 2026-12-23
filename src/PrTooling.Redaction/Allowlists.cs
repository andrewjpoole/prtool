using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Redaction;

/// <summary>Value and line allowlists (redaction-spec §3.7).</summary>
internal static class Allowlists
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Regex PlaceholderValue = new(
        @"^(<[^>]*>|\$\{[^}]*\}|\{\{[^}]*\}\}|#\{[^}]*\}#|%[A-Za-z0-9_]+%|__[A-Za-z0-9_]+__|\$\([^)]*\)|" + Placeholder.Pattern + ")$",
        Options);

    private static readonly FrozenSet<string> PlaceholderWords = new[]
    {
        "changeme", "change_me", "replace_me", "your-secret-here", "placeholder", "redacted",
        "dummy", "fake", "example", "todo", "SAS_KEY_VALUE",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> LockfileNames = new[]
    {
        "packages.lock.json", "pnpm-lock.yaml", "package-lock.json", "yarn.lock",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // Faramir WI-R1 A1 (policy 1.1.0): only the structured integrity forms, not the bare word, so a
    // "// integrity" comment no longer switches off AZURE_STORAGE_KEY and HIGH_ENTROPY.
    private static readonly Regex IntegrityLine = new(@"""contentHash""\s*:|""integrity""\s*:|integrity\s*[:=]|sha512-", Options);

    private static readonly Regex PublicKeyLine = new("PublicKey=", Options);

    /// <summary>A placeholder-shaped value, a placeholder word, or one repeated character.</summary>
    public static bool IsPlaceholderValue(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return true;
        }

        if (!value.ContainsAnyExcept(value[0]))
        {
            return true;
        }

        return PlaceholderWords.GetAlternateLookup<ReadOnlySpan<char>>().Contains(value) || PlaceholderValue.IsMatch(value);
    }

    /// <summary>
    /// True when <c>AZURE_STORAGE_KEY</c> and <c>HIGH_ENTROPY</c> must be skipped:
    /// lockfiles, <c>*.nupkg.metadata</c>, and lines carrying integrity hashes.
    /// </summary>
    public static bool IsIntegrityHashContext(string? path, ReadOnlySpan<char> line)
    {
        if (path is not null)
        {
            string name = FileName(path);
            if (LockfileNames.Contains(name) || name.EndsWith(".nupkg.metadata", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return IntegrityLine.IsMatch(line);
    }

    /// <summary>A strong-name public key line (<c>InternalsVisibleTo</c>): <c>HIGH_ENTROPY</c> is skipped.</summary>
    public static bool IsPublicKeyLine(ReadOnlySpan<char> line) => PublicKeyLine.IsMatch(line);

    internal static string FileName(string path)
    {
        int slash = path.LastIndexOfAny(['/', '\\']);
        return slash < 0 ? path : path[(slash + 1)..];
    }
}

/// <summary>
/// Known public emulator values (redaction-spec §3.7), held as lowercase hex SHA-256 of the value,
/// never as literals. Matching values are recorded as INFO <c>KNOWN_PUBLIC</c> and not redacted.
/// </summary>
internal static class KnownPublicValues
{
    /// <summary>The default set: the WI-14 (b) hashes, with their Microsoft documentation sources.</summary>
    public static FrozenSet<string> DefaultSha256 { get; } = KnownPublicValueHashes.Sha256;

    public static bool Contains(IReadOnlySet<string> sha256Hex, ReadOnlySpan<char> value)
    {
        if (sha256Hex.Count == 0)
        {
            return false;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(value.ToArray());
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        CryptographicOperations.ZeroMemory(bytes);
        return sha256Hex.Contains(hash);
    }
}
