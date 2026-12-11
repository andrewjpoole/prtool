using PrTooling.Redaction;

namespace PrTooling.Cli;

/// <summary>
/// The narrow seam through which <c>llm ping</c> obtains its <see cref="IRedactor"/> (M0-plan WI-08,
/// WI-07s-a). Its only input is the key, the same shape as the WI-07s-a factory, which takes no
/// terms from its caller and loads <c>.prtool/denylist.txt</c> itself. WI-07s-a replaces
/// <see cref="PendingPingRedactorSource"/> with that factory in <see cref="CliHost.Default"/>.
/// </summary>
internal interface IPingRedactorSource
{
    IRedactor Create(RedactionKey key);
}

/// <summary>
/// Production placeholder until WI-07s-a lands. It fails closed: <c>llm ping</c> sends nothing,
/// because a <see cref="Redactor"/> built here without the denylist terms would bypass them, and
/// building one is the factory's job alone. This is deliberately not a working fallback.
/// </summary>
internal sealed class PendingPingRedactorSource : IPingRedactorSource
{
    public static PendingPingRedactorSource Instance { get; } = new();

    public const string Message =
        "error: llm ping is not available yet: it needs the shared Redactor factory (M0-plan WI-07s-a), which loads the .prtool/denylist.txt terms; prtool sends no prompt without it.";

    public IRedactor Create(RedactionKey key) => throw new PingRedactorUnavailableException(Message);
}

/// <summary>The ping redactor cannot be built (WI-07s-a pending, or the factory refused). Nothing is sent.</summary>
internal sealed class PingRedactorUnavailableException : Exception
{
    public PingRedactorUnavailableException()
    {
    }

    public PingRedactorUnavailableException(string message)
        : base(message)
    {
    }

    public PingRedactorUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
