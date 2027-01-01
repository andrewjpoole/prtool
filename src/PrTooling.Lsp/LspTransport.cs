using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PrTooling.Lsp;

/// <summary>
/// LSP base-protocol framing: <c>Content-Length: n\r\n\r\n</c> then n bytes of UTF-8 JSON. Strict and bounded: a header block over 4 KB, a missing, repeated,
/// non-numeric or oversized Content-Length, a truncated body, duplicate JSON member names or a body that is not a JSON object are protocol errors.
/// Writes are serialised. Reads may arrive split at any byte.
/// </summary>
public sealed class LspTransport : IDisposable
{
    public const int DefaultMaxMessageBytes = 16 * 1024 * 1024;

    private const int MaxHeaderBytes = 4096;

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly int _maxMessageBytes;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public LspTransport(Stream input, Stream output, int maxMessageBytes = DefaultMaxMessageBytes)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMessageBytes, 16);
        _input = new BufferedStream(input, 65536);
        _output = output;
        _maxMessageBytes = maxMessageBytes;
    }

    /// <summary>The next message, or null when the stream ended cleanly between messages.</summary>
    public async Task<JsonObject?> ReadAsync(CancellationToken cancellationToken)
    {
        int? length = await ReadHeadersAsync(cancellationToken).ConfigureAwait(false);
        if (length is null)
        {
            return null;
        }

        byte[] body = new byte[length.Value];
        int read = 0;
        while (read < body.Length)
        {
            int n = await _input.ReadAsync(body.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                throw new LspProtocolException("The server closed the stream in the middle of a message.");
            }

            read += n;
        }

        try
        {
            return JsonNode.Parse(body, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject
                ?? throw new LspProtocolException("A message is not a JSON object.");
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new LspProtocolException("A message is not valid JSON.", ex);
        }
    }

    public async Task WriteAsync(JsonObject message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
        if (body.Length > _maxMessageBytes)
        {
            throw new ArgumentException("The message is over the size bound.", nameof(message));
        }

        byte[] header = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n\r\n"));
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await _output.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _writeGate.Release();
        }
    }

    public void Dispose() => _writeGate.Dispose();

    private async Task<int?> ReadHeadersAsync(CancellationToken cancellationToken)
    {
        var header = new List<byte>(64);
        byte[] one = new byte[1];
        while (true)
        {
            int n = await _input.ReadAsync(one.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                return header.Count == 0 ? null : throw new LspProtocolException("The server closed the stream in the middle of a header.");
            }

            header.Add(one[0]);
            if (header.Count > MaxHeaderBytes)
            {
                throw new LspProtocolException("A header block is over the size bound.");
            }

            int c = header.Count;
            if (c >= 4 && header[c - 4] == '\r' && header[c - 3] == '\n' && header[c - 2] == '\r' && header[c - 1] == '\n')
            {
                break;
            }
        }

        int? length = null;
        foreach (string line in Encoding.ASCII.GetString([.. header]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                throw new LspProtocolException("A header line has no name.");
            }

            if (!line[..colon].Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string value = line[(colon + 1)..].Trim();
            if (length is not null || value.Length is 0 or > 9 || !value.All(char.IsAsciiDigit))
            {
                throw new LspProtocolException("Content-Length is repeated or not a number.");
            }

            length = int.Parse(value, CultureInfo.InvariantCulture);
            if (length > _maxMessageBytes)
            {
                throw new LspProtocolException("A message is over the size bound.");
            }
        }

        return length ?? throw new LspProtocolException("A message has no Content-Length.");
    }
}
