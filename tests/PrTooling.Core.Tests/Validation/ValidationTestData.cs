using System.Text;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;

namespace PrTooling.Core.Tests.Validation;

/// <summary>Which document a validator test runs.</summary>
public enum DocumentKind
{
    Story,
    ReviewState,
}

/// <summary>The schema README examples and helpers to run either validator on bytes.</summary>
internal static class ValidationTestData
{
    public static byte[] ExampleDiff { get; } = TestRepo.ReadSchemaBytes("examples/prstory.example.diff");

    public static byte[] ExampleStory { get; } = TestRepo.ReadSchemaBytes("examples/prstory.example.json");

    public static byte[] ExampleReviewState { get; } = TestRepo.ReadSchemaBytes("examples/reviewstate.example.json");

    public static PrRef ExamplePrRef { get; } = new()
    {
        Owner = "example-org",
        Repo = "example-repo",
        Number = 42,
        BaseSha = "1111111111111111111111111111111111111111",
        HeadSha = "2222222222222222222222222222222222222222",
    };

    public static TheoryData<DocumentKind> Kinds() => [DocumentKind.Story, DocumentKind.ReviewState];

    public static byte[] Example(DocumentKind kind) => kind == DocumentKind.Story ? ExampleStory : ExampleReviewState;

    public static string ExampleText(DocumentKind kind) => Encoding.UTF8.GetString(Example(kind));

    /// <summary>The example with its schemaVersion ("1.1" for a story, "1.0" for a ReviewState) replaced by <paramref name="version"/>.</summary>
    public static string ExampleWithVersion(DocumentKind kind, string version)
    {
        string text = ExampleText(kind);
        string Current = kind == DocumentKind.Story ? "\"schemaVersion\": \"1.1\"" : "\"schemaVersion\": \"1.0\"";
        Assert.Equal(1, Count(text, Current));
        return text.Replace(Current, $"\"schemaVersion\": \"{version}\"", StringComparison.Ordinal);
    }

    public static ValidationResult Validate(DocumentKind kind, byte[] document, FileContentLookup? files = null) =>
        kind == DocumentKind.Story
            ? StoryValidator.Instance.Validate(document, ExampleDiff, null, files)
            : ReviewStateValidator.Instance.Validate(document, ExampleDiff, files);

    public static ValidationResult Validate(DocumentKind kind, string document) => Validate(kind, Encoding.UTF8.GetBytes(document));

    public static byte[] Bytes(params object[] parts)
    {
        var bytes = new List<byte>();
        foreach (object part in parts)
        {
            switch (part)
            {
                case string s:
                    bytes.AddRange(Encoding.UTF8.GetBytes(s));
                    break;
                case byte[] raw:
                    bytes.AddRange(raw);
                    break;
                case byte b:
                    bytes.Add(b);
                    break;
                default:
                    throw new ArgumentException("Unsupported part.", nameof(parts));
            }
        }

        return [.. bytes];
    }

    public static int Count(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>Exactly one INV-SCHEMA at pointer "" and nothing else (README §9.2, malformed input).</summary>
    public static void AssertMalformed(ValidationResult result)
    {
        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Schema, string.Empty), (violation.Code, violation.Pointer));
        Assert.False(result.SnapshotBindingChecked);
    }

    public static void AssertOnly(ValidationResult result, string code, string? pointer = null)
    {
        Assert.NotEmpty(result.Violations);
        Assert.All(result.Violations, v => Assert.Equal(code, v.Code));
        if (pointer is not null)
        {
            Assert.Contains(result.Violations, v => v.Pointer == pointer);
        }
    }
}
