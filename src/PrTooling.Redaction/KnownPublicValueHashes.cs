using System.Collections.Frozen;
using System.Collections.Immutable;

namespace PrTooling.Redaction;

/// <summary>
/// One known public emulator value (redaction-spec §3.7): the lowercase hex SHA-256 of the value's
/// UTF-8 bytes, a label, and the Microsoft documentation page the value was taken from.
/// </summary>
/// <param name="Label">What the value is. Never the value itself.</param>
/// <param name="Sha256">Lowercase 64-character hex SHA-256 of the exact value (UTF-8, no trimming, no newline).</param>
/// <param name="Source">The public Microsoft documentation page that publishes the value.</param>
internal sealed record KnownPublicValueHash(string Label, string Sha256, Uri Source);

/// <summary>
/// The known public emulator values of redaction-spec §3.7, delivered by M0-plan WI-14 (b).
/// Stored only as SHA-256 hashes so this repository never holds the literals (gitleaks, GitHub
/// secret scanning and Aikido stay quiet, and nobody copies a key-shaped string from our source).
/// </summary>
/// <remarks>
/// <para>
/// Consumed by the redaction engine: <c>KnownPublicValues.DefaultSha256</c> (WI-R1) is
/// <see cref="Sha256"/>. The engine hashes the exact detector span it is about to redact and
/// compares it with this set, so a hash only matches when the span is exactly the documented value.
/// </para>
/// <para>
/// To verify an entry, download the cited page, extract the value, and run
/// <c>printf %s "$value" | shasum -a 256</c>. Adding, removing or changing an entry needs
/// Faramir's sign-off recorded in <c>.squad/decisions</c>: an entry here suppresses redaction.
/// Only values that the vendor publishes as fixed, well-known development credentials qualify.
/// </para>
/// </remarks>
internal static class KnownPublicValueHashes
{
    private static readonly Uri StorageConnectionStrings =
        new("https://learn.microsoft.com/en-us/azure/storage/common/storage-configure-connection-string");

    private static readonly Uri CosmosEmulator =
        new("https://learn.microsoft.com/en-us/azure/cosmos-db/emulator");

    /// <summary>The entries, in redaction-spec §3.7 order. Values verified 2026-12-10.</summary>
    public static ImmutableArray<KnownPublicValueHash> Entries { get; } =
    [
        // Azurite / Storage Emulator well-known account key: the 88-character base64 value published
        // under "Configure a connection string for Azurite" (also shared by the legacy Storage Emulator).
        new("Azurite / Storage Emulator account key",
            "0011cc25eb4320717494d2703e8cba85743e71b500283c21c8b88147992f9059",
            StorageConnectionStrings),

        // Azure Cosmos DB emulator well-known key: the 88-character base64 value published under
        // "Authentication" / connection details for the emulator.
        new("Cosmos DB emulator key",
            "aa6547439583c3a275d4542a0df6c1ad6a863971be9f2a2220f027cc02aef615",
            CosmosEmulator),

        // The Azurite / Storage Emulator shortcut connection string, exactly as published.
        new("Azurite / Storage Emulator shortcut connection string",
            "4089d3e98b622ba3860e809797018558961423fa55824a6e1f181eca1a242fe1",
            StorageConnectionStrings),

        // The Azurite / Storage Emulator well-known account name.
        new("Azurite / Storage Emulator account name",
            "4b2dd836d664f91a377630253bf8017041701dab7e2f468522dcc96d015e9e2e",
            StorageConnectionStrings),
    ];

    /// <summary>The hash set the engine consumes (ordinal, lowercase hex).</summary>
    public static FrozenSet<string> Sha256 { get; } =
        Entries.Select(e => e.Sha256).ToFrozenSet(StringComparer.Ordinal);
}
