namespace PrTooling.Redaction;

/// <summary>What the input text is (redaction-spec §4). Only <see cref="DiffText"/> changes line handling.</summary>
public enum RedactionInputKind
{
    /// <summary>A unified git diff: prefixes, headers and hunk headers are handled per §2 "Diff handling".</summary>
    DiffText,

    /// <summary>The content of one file.</summary>
    FileContent,

    /// <summary>A prompt part bound for an LLM (E2).</summary>
    PromptText,

    /// <summary>An LLM response (E3).</summary>
    LlmResponse,

    /// <summary>A captured debugger value (E6, forward).</summary>
    TraceValue,

    /// <summary>Text bound for a log, console, span or exception message (E5).</summary>
    LogText,
}
