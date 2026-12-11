namespace PrTooling.Redaction;

/// <summary>
/// The redactor could not produce a result. Callers fail closed: nothing is sent and nothing is
/// persisted to a sink that requires redaction (redaction-spec §1.1). The message never quotes
/// input, and the engine never attaches an inner exception (its message could quote input).
/// </summary>
public sealed class RedactionException : Exception
{
    public RedactionException()
        : base("Redaction failed.")
    {
    }

    public RedactionException(string message)
        : base(message)
    {
    }

    public RedactionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
