using CsCheck;
using PrTooling.Core.Validation;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// README §9.2: the validator never throws for any document or diff input (fail closed). Mutated
/// copies of the examples and arbitrary bytes are run through both validators; every result must be
/// a violation list, and a document that is not byte-identical to a valid example and reports
/// nothing must still be readable by the strict reader.
/// </summary>
public sealed class ValidatorNeverThrowsTests
{
    private static readonly Gen<byte[]> Mutated =
        Gen.OneOf(Gen.Const(ExampleStory), Gen.Const(ExampleReviewState))
            .SelectMany(doc => Gen.Int[0, doc.Length - 1].Array[1, 4].SelectMany(positions =>
                Gen.Byte.Array[positions.Length].Select(values =>
                {
                    byte[] copy = (byte[])doc.Clone();
                    for (int i = 0; i < positions.Length; i++)
                    {
                        copy[positions[i]] = values[i];
                    }

                    return copy;
                })));

    private static readonly Gen<byte[]> Truncated =
        Gen.OneOf(Gen.Const(ExampleStory), Gen.Const(ExampleReviewState))
            .SelectMany(doc => Gen.Int[0, doc.Length].Select(n => doc[..n]));

    [Fact]
    public void Mutated_documents_never_throw()
    {
        Gen.OneOf(Mutated, Truncated, Gen.Byte.Array[0, 64]).Sample(
            doc =>
            {
                ValidationResult story = StoryValidator.Instance.Validate(doc, ExampleDiff, ExamplePrRef, (_, _) => null);
                ValidationResult state = ReviewStateValidator.Instance.Validate(doc, ExampleDiff, (_, _) => null);
                Assert.All(story.Violations.Concat(state.Violations), v => Assert.StartsWith("INV-", v.Code, StringComparison.Ordinal));

                // A document the validator passes is one the strict reader can read.
                if (story.IsValid)
                {
                    _ = PrTooling.Core.Json.PrToolJson.ReadPrStory(doc);
                }

                if (state.IsValid)
                {
                    _ = PrTooling.Core.Json.PrToolJson.ReadReviewState(doc);
                }
            },
            iter: 3000);
    }

    [Fact]
    public void Mutated_diffs_never_throw()
    {
        Gen.Int[0, ExampleDiff.Length - 1].Array[1, 4].SelectMany(positions => Gen.Byte.Array[positions.Length].Select(values =>
        {
            byte[] copy = (byte[])ExampleDiff.Clone();
            for (int i = 0; i < positions.Length; i++)
            {
                copy[positions[i]] = values[i];
            }

            return copy;
        })).Sample(
            diff =>
            {
                _ = StoryValidator.Instance.Validate(ExampleStory, diff);
                _ = ReviewStateValidator.Instance.Validate(ExampleReviewState, diff);
            },
            iter: 2000);
    }
}
