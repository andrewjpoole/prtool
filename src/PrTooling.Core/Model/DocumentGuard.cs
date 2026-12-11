using System.Text.Json;

namespace PrTooling.Core.Model;

/// <summary>
/// System.Text.Json does not apply nullable annotations to collection elements, so a JSON
/// <c>null</c> inside an array would reach a non-nullable list. The records reject it after reading.
/// </summary>
internal static class DocumentGuard
{
    public static void NoNullElements<T>(IReadOnlyList<T> items, string property)
        where T : class
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is null)
            {
                throw new JsonException($"'{property}' must not contain null (index {i}).");
            }
        }
    }
}
