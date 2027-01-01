namespace PrTooling.GitHub.Processes;

/// <summary>
/// Starts one child process from an argument list. There is never a shell: the executable is
/// started directly, so no argument is interpreted (M0-plan WI-05). The gh wrapper and, later,
/// the WI-07 git wrapper are the only callers.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Runs the process to completion, a timeout or the output bound. Throws
    /// <see cref="OperationCanceledException"/> (after killing the process) only when
    /// <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken);
}

/// <summary>One process invocation.</summary>
/// <param name="FileName">An absolute path to the executable (see <see cref="ExecutableResolver"/>).</param>
/// <param name="Arguments">Passed as an argument list, never joined into a command line.</param>
/// <param name="Environment">
/// Changes to the inherited environment: a non-null value sets the variable, a null value removes it.
/// Applied after <paramref name="InheritedAllowlist"/>.
/// </param>
/// <param name="Timeout">Wall-clock limit; the process tree is killed when it is reached.</param>
/// <param name="MaxOutputBytes">Limit for stdout and for stderr, each; the process tree is killed when either is exceeded.</param>
/// <param name="InheritedAllowlist">
/// Null: the child inherits the whole environment (then <paramref name="Environment"/> is applied).
/// Otherwise an allowlist: only inherited variables whose name equals an entry (case-insensitive) or
/// starts with an entry that ends in <c>*</c> are kept, every other inherited variable is dropped,
/// then <paramref name="Environment"/> is applied.
/// </param>
/// <param name="StandardInput">
/// Text written to the child's stdin as UTF-8 (then stdin is closed); null sends nothing. Used for gh write calls
/// (<c>--input -</c>), so user text never appears on a command line. Never logged.
/// </param>
/// <param name="WorkingDirectory">The child's working directory (absolute), or null for the parent's. Used for restore inside a worktree.</param>
public sealed record ProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string?> Environment,
    TimeSpan Timeout,
    int MaxOutputBytes,
    IReadOnlyCollection<string>? InheritedAllowlist = null,
    string? StandardInput = null,
    string? WorkingDirectory = null);

/// <summary>How a process run ended.</summary>
public enum ProcessOutcome
{
    /// <summary>The process exited on its own; <see cref="ProcessResult.ExitCode"/> is valid.</summary>
    Exited,

    /// <summary>The executable does not exist or cannot be started.</summary>
    NotFound,

    /// <summary>The timeout was reached and the process tree was killed.</summary>
    TimedOut,

    /// <summary>stdout or stderr exceeded the bound and the process tree was killed.</summary>
    OutputLimitExceeded,
}

/// <summary>The result of one process run. Output is decoded as UTF-8.</summary>
public sealed record ProcessResult(ProcessOutcome Outcome, int ExitCode, string StandardOutput, string StandardError)
{
    public static ProcessResult NotFound { get; } = new(ProcessOutcome.NotFound, -1, string.Empty, string.Empty);
}
