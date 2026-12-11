using System.Collections.Frozen;

namespace PrTooling.Redaction;

/// <summary>
/// The fetch-time file-exclusion classifier (redaction-spec §3.8): key-material extensions,
/// <c>.pem</c>/<c>.crt</c> files holding a private-key BEGIN marker, and binary files.
/// </summary>
public static class FileExclusion
{
    /// <summary>Reason: the extension is a key-material format.</summary>
    public const string KeyMaterialExtension = "key-material-extension";

    /// <summary>Reason: a <c>.pem</c> or <c>.crt</c> file that holds a private-key BEGIN marker.</summary>
    public const string PrivateKeyPem = "private-key-pem";

    /// <summary>Reason: GitHub (or the diff) reports the file as binary.</summary>
    public const string Binary = "binary";

    private static readonly FrozenSet<string> KeyMaterialExtensions = new[]
    {
        ".pfx", ".p12", ".snk", ".jks", ".keystore", ".key", ".der", ".kdbx", ".ppk",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> PemExtensions = new[] { ".pem", ".crt" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The exclusion reason for a touched file, or null when it may be stored. Pass the file's text
    /// <paramref name="content"/> when available: without it a <c>.pem</c>/<c>.crt</c> cannot be
    /// cleared and is treated as holding a private key (fail closed).
    /// </summary>
    public static string? Classify(string path, bool isBinary, string? content)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (HasKeyMaterialExtension(path))
        {
            return KeyMaterialExtension;
        }

        if (isBinary)
        {
            return Binary;
        }

        if (IsPemLike(path) && (content is null || PrivateKeyMarkers.ContainsBegin(content)))
        {
            return PrivateKeyPem;
        }

        return null;
    }

    internal static bool HasKeyMaterialExtension(string path) => KeyMaterialExtensions.Contains(Extension(path));

    internal static bool IsPemLike(string path) => PemExtensions.Contains(Extension(path));

    private static string Extension(string path)
    {
        string name = Allowlists.FileName(path);
        int dot = name.LastIndexOf('.');
        return dot < 0 ? string.Empty : name[dot..];
    }
}
