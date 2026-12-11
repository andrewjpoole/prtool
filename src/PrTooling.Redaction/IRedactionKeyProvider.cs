namespace PrTooling.Redaction;

/// <summary>
/// Supplies the installation redaction key (redaction-spec §1.6, §2). The file-backed implementation
/// (<c>.prtool/redaction.key</c>, 32 bytes, mode 0600) lives in PrTooling.Cli (M0-plan WI-07s). An
/// implementation that cannot read a valid key throws; it never generates a new key silently.
/// </summary>
public interface IRedactionKeyProvider
{
    RedactionKey GetKey();
}
