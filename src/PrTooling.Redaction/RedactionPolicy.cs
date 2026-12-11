namespace PrTooling.Redaction;

/// <summary>Redaction policy constants (redaction-spec §4 "Policy version", §3.9 limits).</summary>
public static class RedactionPolicy
{
    /// <summary>
    /// The redaction policy version. Bump the minor version for any detector, allowlist or limit
    /// change, and the major version for a placeholder-format change.
    /// </summary>
    public const string RedactionPolicyVersion = "1.0.0";

    /// <summary>
    /// Line length cap in UTF-16 code units (§3.9). Longer lines are UNSCANNABLE. Placeholders
    /// already in the line do not count, so that redaction stays idempotent (§8 test 31).
    /// </summary>
    public const int MaxLineLength = 8_192;

    /// <summary>Per-input cap in UTF-8 bytes (§3.9). Larger inputs are rejected; the caller must chunk.</summary>
    public const int MaxInputBytes = 20 * 1024 * 1024;

    /// <summary>A private-key block with no END marker within this many lines is redacted to here (§3.1).</summary>
    public const int MaxPrivateKeyBlockLines = 200;

    /// <summary>Regex match timeout (§3.9). A timeout makes the line UNSCANNABLE.</summary>
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);
}
