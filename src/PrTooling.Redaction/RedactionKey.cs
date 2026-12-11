using System.Security.Cryptography;
using System.Text;

namespace PrTooling.Redaction;

/// <summary>
/// The 32-byte installation key used for placeholder ids (redaction-spec §2). It never exposes its
/// bytes or length: <see cref="ToString"/> is constant, and errors never describe the input.
/// <see cref="Dispose"/> zeroes the copy it holds.
/// </summary>
public sealed class RedactionKey : IDisposable
{
    /// <summary>Required key size in bytes.</summary>
    public const int KeySizeBytes = 32;

    private readonly byte[] _key;
    private bool _disposed;

    private RedactionKey(byte[] key) => _key = key;

    /// <summary>
    /// Wraps a copy of <paramref name="key"/>. Throws <see cref="RedactionException"/> (fail closed)
    /// unless it is exactly <see cref="KeySizeBytes"/> bytes.
    /// </summary>
    public static RedactionKey FromBytes(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySizeBytes)
        {
            // No length in the message (§2: not even its length).
            throw new RedactionException("The redaction key is invalid: it must be exactly 32 bytes.");
        }

        return new RedactionKey(key.ToArray());
    }

    /// <summary>
    /// A random key held only in memory. Only for <c>prtool llm ping</c> (redaction-spec §1.6): ids
    /// made with it are not stable across runs.
    /// </summary>
    public static RedactionKey CreateEphemeral() => new(RandomNumberGenerator.GetBytes(KeySizeBytes));

    /// <summary>First 8 lowercase hex characters of HMAC-SHA256(key, utf8(value)) (§2).</summary>
    internal string ComputeId(ReadOnlySpan<char> value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Lone surrogates encode as U+FFFD with the default replacement fallback; never throws.
        byte[] bytes = Encoding.UTF8.GetBytes(value.ToArray());
        Span<byte> mac = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(_key, bytes, mac);
        CryptographicOperations.ZeroMemory(bytes);
        return Convert.ToHexStringLower(mac[..4]);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            CryptographicOperations.ZeroMemory(_key);
            _disposed = true;
        }
    }

    public override string ToString() => nameof(RedactionKey);
}
