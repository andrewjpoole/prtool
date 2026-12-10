namespace PrTooling.GitHub;

/// <summary>Why a gh call did not produce data.</summary>
public enum GhFailureKind
{
    /// <summary>The argument list is not on the read-only allowlist, or the repository is not allowlisted. No process was started.</summary>
    Refused,

    /// <summary>gh is not on PATH or could not be started.</summary>
    NotInstalled,

    /// <summary>gh did not finish within the timeout; the process tree was killed.</summary>
    TimedOut,

    /// <summary>gh wrote more than the output bound; the process tree was killed.</summary>
    OutputTooLarge,

    /// <summary>gh exited with a non-zero code.</summary>
    Failed,

    /// <summary>gh exited with code zero but its output could not be read as expected.</summary>
    InvalidOutput,
}

/// <summary>
/// A gh call failed. The message is one line, and any gh stderr in it has been through the
/// stderr redactor (M0-plan WI-05 (b)). It never holds stdout, arguments beyond the subcommand, or the environment.
/// </summary>
public sealed class GhException : Exception
{
    public GhException()
    {
    }

    public GhException(string message)
        : base(message)
    {
    }

    public GhException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public GhException(GhFailureKind kind, string message, int? exitCode = null)
        : base(message)
    {
        Kind = kind;
        ExitCode = exitCode;
    }

    public GhFailureKind Kind { get; } = GhFailureKind.Failed;

    public int? ExitCode { get; }
}
