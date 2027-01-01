using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace PrTooling.GitHub.Processes;

/// <summary>
/// The real <see cref="IProcessRunner"/>: argument list, no shell, timeout, cancellation and
/// bounded output (M0-plan WI-05). It never logs arguments, output or the environment.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Path.IsPathFullyQualified(request.FileName))
        {
            // A bare name would let Process search the app directory and the current directory
            // before PATH; callers resolve the executable first (ExecutableResolver).
            throw new ArgumentException("The executable must be an absolute path.", nameof(request));
        }

        var startInfo = new ProcessStartInfo(request.FileName)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (request.WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = request.WorkingDirectory;
        }

        foreach (string argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (request.InheritedAllowlist is { } allowlist)
        {
            foreach (string name in startInfo.Environment.Keys.ToList())
            {
                if (!IsAllowed(name, allowlist))
                {
                    startInfo.Environment.Remove(name);
                }
            }
        }

        foreach ((string name, string? value) in request.Environment)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return ProcessResult.NotFound;
            }
        }
        catch (Win32Exception)
        {
            return ProcessResult.NotFound;
        }

        using var timeout = new CancellationTokenSource(request.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var overflow = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);

        Task<BoundedText> stdout = ReadBoundedAsync(process.StandardOutput, request.MaxOutputBytes, overflow);
        Task<BoundedText> stderr = ReadBoundedAsync(process.StandardError, request.MaxOutputBytes, overflow);

        // The readers are already running, so a child that writes before it reads cannot deadlock the pipe.
        // Only a request that carries StandardInput sends any; closing stdin stops a child that would wait for it.
        try
        {
            if (request.StandardInput is { } input)
            {
                await process.StandardInput.BaseStream.WriteAsync(new UTF8Encoding(false).GetBytes(input), overflow.Token).ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // The child exited before reading its input (its exit code and stderr say why), or the run was cancelled (handled below).
        }

        try
        {
            await process.WaitForExitAsync(overflow.Token).ConfigureAwait(false);
            BoundedText output = await stdout.ConfigureAwait(false);
            BoundedText error = await stderr.ConfigureAwait(false);
            if (output.Exceeded || error.Exceeded)
            {
                return new ProcessResult(ProcessOutcome.OutputLimitExceeded, -1, output.Text, error.Text);
            }

            return new ProcessResult(ProcessOutcome.Exited, process.ExitCode, output.Text, error.Text);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            BoundedText output = await SafeAwait(stdout).ConfigureAwait(false);
            BoundedText error = await SafeAwait(stderr).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (output.Exceeded || error.Exceeded)
            {
                return new ProcessResult(ProcessOutcome.OutputLimitExceeded, -1, output.Text, error.Text);
            }

            return new ProcessResult(ProcessOutcome.TimedOut, -1, output.Text, error.Text);
        }
    }

    private static bool IsAllowed(string name, IReadOnlyCollection<string> allowlist)
    {
        foreach (string entry in allowlist)
        {
            if (entry.EndsWith('*')
                ? name.StartsWith(entry.AsSpan(0, entry.Length - 1), StringComparison.OrdinalIgnoreCase)
                : string.Equals(name, entry, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (Win32Exception)
        {
            // Best effort: the process may have exited between the check and the kill.
        }
    }

    private static async Task<BoundedText> SafeAwait(Task<BoundedText> task)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new BoundedText(string.Empty, false);
        }
        catch (IOException)
        {
            return new BoundedText(string.Empty, false);
        }
    }

    /// <summary>
    /// Reads a stream up to <paramref name="maxBytes"/> UTF-8 bytes. On overflow it cancels
    /// <paramref name="overflow"/> so the caller kills the process tree.
    /// </summary>
    private static async Task<BoundedText> ReadBoundedAsync(StreamReader reader, int maxBytes, CancellationTokenSource overflow)
    {
        var builder = new StringBuilder();
        long bytes = 0;
        char[] buffer = new char[4096];
        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(), overflow.Token).ConfigureAwait(false);
            if (read == 0)
            {
                return new BoundedText(builder.ToString(), false);
            }

            bytes += Encoding.UTF8.GetByteCount(buffer.AsSpan(0, read));
            if (bytes > maxBytes)
            {
                await overflow.CancelAsync().ConfigureAwait(false);
                return new BoundedText(builder.ToString(), true);
            }

            builder.Append(buffer, 0, read);
        }
    }

    private readonly record struct BoundedText(string Text, bool Exceeded);
}
