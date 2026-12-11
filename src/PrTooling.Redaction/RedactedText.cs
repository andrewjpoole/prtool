using System.Collections.ObjectModel;

namespace PrTooling.Redaction;

/// <summary>
/// Text that has been through the redactor (redaction-spec §1.5, §4). Only this assembly can
/// construct one. Sealed class, not a record (a <c>with</c> expression would copy it with raw
/// text) and not a struct (<c>default</c> would bypass the constructor). No setters, no conversion
/// from <see cref="string"/>, no deserialisation: text read back from a cache or debug file is
/// passed through the redactor again (idempotent) to obtain a new one.
/// </summary>
public sealed class RedactedText
{
    internal RedactedText(string text, IList<RedactionRecord> records)
    {
        Text = text;
        Records = new ReadOnlyCollection<RedactionRecord>(records);
    }

    /// <summary>The redacted text. Same line count and line endings as the input.</summary>
    public string Text { get; }

    public IReadOnlyList<RedactionRecord> Records { get; }

    public string PolicyVersion { get; } = RedactionPolicy.RedactionPolicyVersion;

    public override string ToString() => Text;
}
