namespace PrTooling.Core.Validation.Schema;

/// <summary>
/// A schema uses a keyword, a <c>$ref</c> form or a pattern feature that the closed-keyword
/// evaluator does not implement, or is not valid JSON Schema. Loading fails rather than ignoring
/// what it does not understand (RA-3, fail closed).
/// </summary>
public sealed class SchemaLoadException : Exception
{
    public SchemaLoadException()
    {
    }

    public SchemaLoadException(string message)
        : base(message)
    {
    }

    public SchemaLoadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
