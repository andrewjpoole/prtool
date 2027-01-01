namespace PrTooling.Lsp;

/// <summary>The server sent something that is not valid LSP framing or JSON-RPC, or a message over the size bound. The connection is no longer trusted.</summary>
public sealed class LspProtocolException : Exception
{
    public LspProtocolException()
    {
    }

    public LspProtocolException(string message)
        : base(message)
    {
    }

    public LspProtocolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The server process ended (or its output closed) while requests were pending or before one was made.</summary>
public sealed class LspServerExitedException : Exception
{
    public LspServerExitedException()
    {
    }

    public LspServerExitedException(string message)
        : base(message)
    {
    }

    public LspServerExitedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>A request did not get an answer in time (it was cancelled with <c>$/cancelRequest</c>), or a readiness probe ran out of time.</summary>
public sealed class LspTimeoutException : Exception
{
    public LspTimeoutException()
    {
    }

    public LspTimeoutException(string message)
        : base(message)
    {
    }

    public LspTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The server answered with a JSON-RPC error (its message is server text: untrusted).</summary>
public sealed class LspRequestException : Exception
{
    public LspRequestException()
    {
    }

    public LspRequestException(string message)
        : base(message)
    {
    }

    public LspRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public LspRequestException(int code, string message)
        : base(message)
    {
        Code = code;
    }

    public int Code { get; }
}

/// <summary>The server did not advertise the capability for this request.</summary>
public sealed class LspUnsupportedException : Exception
{
    public LspUnsupportedException()
    {
    }

    public LspUnsupportedException(string message)
        : base(message)
    {
    }

    public LspUnsupportedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
