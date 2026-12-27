using System.Text.Json;
using PrTooling.Store;

namespace PrTooling.Cli.Files;

/// <summary>
/// Reads GitHub's contents response (<c>application/vnd.github.object+json</c>) for one path. Only a regular file
/// of at most <see cref="ContextFiles.MaxFileBytes"/> bytes comes out; a directory, symlink, submodule, a file
/// the API did not inline (over 1 MB) or anything unexpected is a refusal with a reason that never echoes the response.
/// The decoded bytes are not changed in any way.
/// </summary>
internal static class ContextFileResponse
{
    private static readonly JsonDocumentOptions Strict = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 16,
    };

    /// <summary>True with the file bytes, or false with a refusal reason.</summary>
    public static bool TryDecode(string json, out byte[] bytes, out string reason)
    {
        bytes = [];
        reason = string.Empty;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, Strict);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                reason = "the path is a directory, not a regular file";
                return false;
            }

            string? type = Text(root, "type");
            if (type != "file")
            {
                reason = type is not null && type.Length <= 20 && type.All(char.IsAsciiLetterLower)
                    ? $"the path is a {type}, not a regular file"
                    : "the path is not a regular file";
                return false;
            }

            if (!root.TryGetProperty("size", out JsonElement sizeElement) || !sizeElement.TryGetInt64(out long size) || size < 0)
            {
                reason = "the response has no usable size";
                return false;
            }

            if (size > ContextFiles.MaxFileBytes)
            {
                reason = $"the file is larger than {ContextFiles.MaxFileBytes} bytes";
                return false;
            }

            string? content = Text(root, "content");
            if (Text(root, "encoding") != "base64" || content is null)
            {
                reason = "the response has no base64 content";
                return false;
            }

            string compact = content.Replace("\n", string.Empty, StringComparison.Ordinal);
            if (compact.Length > ((ContextFiles.MaxFileBytes / 3) + 2) * 4)
            {
                reason = "the response content is larger than the file size cap";
                return false;
            }

            byte[] buffer = new byte[(compact.Length / 4 * 3) + 3];
            if (!Convert.TryFromBase64String(compact, buffer, out int written))
            {
                reason = "the response content is not valid base64";
                return false;
            }

            if (written != size)
            {
                reason = "the decoded content does not have the size the API reported";
                return false;
            }

            bytes = buffer[..written];
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            reason = "the response is not the expected JSON";
            return false;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
