using System.Diagnostics.CodeAnalysis;

namespace PrTooling.Llm;

/// <summary>
/// An LLM call or the LLM startup check failed. <see cref="Exception.Message"/> is one actionable line
/// that never quotes a header value, a request or response body, or an environment variable's value,
/// and the exception never carries an inner exception (its message could hold request details).
/// </summary>
[SuppressMessage(
    "Design",
    "CA1032:Implement standard exception constructors",
    Justification = "A public (string) constructor would be a raw-text entry point into PrTooling.Llm (LlmPublicSurfaceTests); messages are fixed lines built inside this assembly.")]
public sealed class LlmException : Exception
{
    public LlmException()
        : base("The LLM call failed.")
    {
    }

    internal LlmException(LlmFailureKind kind, string message)
        : base(message)
    {
        Kind = kind;
    }

    public LlmFailureKind Kind { get; } = LlmFailureKind.Rejected;

    /// <summary>True for a policy refusal (exit code 2); everything else is a runtime prerequisite (exit code 3).</summary>
    public bool IsPolicyRefusal => Kind == LlmFailureKind.Refused;
}
