namespace PrTooling.Redaction;

/// <summary>Finding severity (redaction-spec §3). Ordered, so a higher value is more severe.</summary>
public enum Severity
{
    /// <summary>Record only.</summary>
    Info = 0,

    /// <summary>Identifier.</summary>
    Low = 1,

    /// <summary>Personal or financial data.</summary>
    Medium = 2,

    /// <summary>Likely credential.</summary>
    High = 3,

    /// <summary>Live-looking credential.</summary>
    Critical = 4,
}
