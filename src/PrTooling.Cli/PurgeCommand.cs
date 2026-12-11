using System.CommandLine;
using PrTooling.Cli.Configuration;

namespace PrTooling.Cli;

/// <summary>
/// <c>prtool purge</c>: deletes <c>fixtures/raw/</c> and <c>.prtool/</c> in the prtool solution root,
/// after the user types the confirmation word (M0-plan WI-06 "Also"; threat model §1.1 item 7,
/// T-PII-2, T-EG-5). That covers raw snapshots, the git-fallback repositories under
/// <c>.prtool/git/</c> (which hold two commit objects with emails) and <c>.prtool/redaction.key</c>.
/// <list type="bullet">
/// <item>The root is the nearest directory above the prtool binary that holds PrTooling.slnx,
/// never the current directory. Its real path (realpath(3)) is the canonical root.</item>
/// <item>Each target that exists must be a directory whose real path is exactly the canonical root
/// plus <c>/fixtures/raw</c> or <c>/.prtool</c> (ordinal). A link at the target or at any parent
/// below the root (for example a linked <c>fixtures/</c>), a target that is a file, or a real path
/// that cannot be read refuses the whole purge: nothing is deleted, exit code 2, and the real path
/// is printed so the user sees what the spelled path points at.</item>
/// <item>After the confirmation, and immediately before each delete, the root and that target are
/// checked again (<see cref="RecheckBeforeDelete"/>). Any change refuses that target and everything
/// after it: exit code 2, the new real path is printed, and targets already deleted stay deleted.</item>
/// <item>The listing and the "Deleted" lines print the real path, which is the path deleted.</item>
/// <item>Only the exact line <c>purge</c> confirms (no trimming, no case folding). Anything else,
/// including end of input, deletes nothing. There is no flag that skips the confirmation.</item>
/// <item>Recursive deletion removes links inside the targets without following them.</item>
/// </list>
/// Exit codes: 0 deleted or nothing to delete, 1 not confirmed, 2 refused or failed.
/// </summary>
internal static class PurgeCommand
{
    public const string ConfirmationWord = "purge";
    public const int NotConfirmedExitCode = 1;
    public const int RefusedExitCode = 2;

    /// <summary>The targets, relative to the solution root, '/'-separated.</summary>
    internal static readonly string[] Targets = ["fixtures/raw", ".prtool"];

    public static Command Create(CliHost host)
    {
        var command = new Command("purge", $"Delete fixtures/raw/ and .prtool/ (raw snapshots, git-fallback repositories, redaction key). Asks first: type exactly '{ConfirmationWord}' to confirm.");
        command.SetAction(parseResult => Run(host, parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal static int Run(CliHost host, TextWriter output, TextWriter error)
    {
        string? root = LocalConfigLoader.SolutionRoot(host.StartDirectory);
        if (root is null)
        {
            error.WriteLine($"error: no {LocalConfigLoader.SolutionFileName} at or above the prtool binary, so there is nothing to purge.");
            return RefusedExitCode;
        }

        string? canonicalRoot = RealPath(root);
        if (canonicalRoot is null)
        {
            error.WriteLine($"error: refused: the real path of the solution root {root} cannot be read; nothing was deleted.");
            return RefusedExitCode;
        }

        var existing = new List<string>();
        foreach (string target in Targets)
        {
            string spelled = root + "/" + target;
            // File.Exists is also true for a dangling link (.NET falls back to lstat), which then
            // fails realpath below and refuses the purge.
            if (!Directory.Exists(spelled) && !File.Exists(spelled))
            {
                continue;
            }

            string expected = canonicalRoot + "/" + target;
            string? real = RealPath(spelled);
            if (real is null)
            {
                error.WriteLine($"error: refused: the real path of {spelled} cannot be read (a dangling link?); nothing was deleted.");
                return RefusedExitCode;
            }

            if (!string.Equals(real, expected, StringComparison.Ordinal))
            {
                error.WriteLine($"error: refused: {spelled} resolves to {real}, not {expected} (a symbolic link at it or at a parent); nothing was deleted. Remove the link and its target yourself.");
                return RefusedExitCode;
            }

            if (!Directory.Exists(real))
            {
                error.WriteLine($"error: refused: {real} is a file, not a directory; nothing was deleted.");
                return RefusedExitCode;
            }

            existing.Add(real);
        }

        if (existing.Count == 0)
        {
            output.WriteLine("Nothing to purge.");
            return 0;
        }

        output.WriteLine("This permanently deletes:");
        foreach (string target in existing)
        {
            output.WriteLine("  " + target);
        }

        output.Write($"Type '{ConfirmationWord}' exactly to delete them: ");
        output.Flush();
        string? answer = host.Input.ReadLine();
        output.WriteLine();
        if (!string.Equals(answer, ConfirmationWord, StringComparison.Ordinal))
        {
            output.WriteLine("Not confirmed. Nothing was deleted.");
            return NotConfirmedExitCode;
        }

        foreach (string target in existing)
        {
            // Faramir WI-06 B2-r: the confirmation wait lasts as long as the user takes, so the checks
            // above do not hold at delete time. Check again immediately before each delete.
            string? changed = RecheckBeforeDelete(root, canonicalRoot, target);
            if (changed is not null)
            {
                error.WriteLine($"error: refused: {changed}; it changed while waiting for confirmation. Nothing further was deleted.");
                return RefusedExitCode;
            }

            try
            {
                Directory.Delete(target, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"error: could not delete {target} completely: {ex.GetType().Name}. Check its permissions and run purge again.");
                return RefusedExitCode;
            }

            output.WriteLine("Deleted " + target);
        }

        return 0;
    }

    /// <summary>
    /// The re-check run immediately before deleting <paramref name="target"/> (a canonical target
    /// path accepted before the prompt). The spelled root must still resolve to
    /// <paramref name="canonicalRoot"/>; the target itself must still be a directory and not a link
    /// (lstat); and its real path must still be <paramref name="target"/> exactly (ordinal), which
    /// catches a link at any parent. Returns null when all hold, otherwise what changed, naming the
    /// new real path. A residual window remains after this check, and it lasts as long as
    /// Directory.Delete's whole recursive walk. A parent swapped for a link during the walk
    /// redirects the rest of the delete, and the walk follows links at every level, so it can
    /// reach any directory the user can write. This is accepted only because no other user is
    /// assumed to be able to write the solution root, fixtures/ or .prtool, and a same-user process
    /// could already delete those paths. The real fix is a handle-based delete (openat with
    /// O_NOFOLLOW, then unlinkat relative to the handle), on the hardening backlog (Faramir A-2;
    /// threat model §5, purge residual).
    /// </summary>
    internal static string? RecheckBeforeDelete(string root, string canonicalRoot, string target)
    {
        string? rootNow = RealPath(root);
        if (!string.Equals(rootNow, canonicalRoot, StringComparison.Ordinal))
        {
            return $"the solution root {root} now resolves to {rootNow ?? "(a real path that cannot be read)"}, not {canonicalRoot}";
        }

        if (!IsDirectoryAndNotLink(target))
        {
            return $"{target} is no longer a directory (removed, or replaced by a link or a file); it now resolves to {RealPath(target) ?? "(a real path that cannot be read)"}";
        }

        string? targetNow = RealPath(target);
        if (!string.Equals(targetNow, target, StringComparison.Ordinal))
        {
            return $"{target} now resolves to {targetNow ?? "(a real path that cannot be read)"} (a symbolic link at a parent)";
        }

        return null;
    }

    /// <summary>lstat: true only for a directory that is not itself a symbolic link.</summary>
    private static bool IsDirectoryAndNotLink(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.Directory) != 0 && (attributes & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// realpath(3): every link resolved, on-disk spelling. Null when it fails or on an operating
    /// system without it (fail closed: purge refuses). Windows: Path.GetFullPath is not a real path,
    /// so purge refuses there (M0 targets macOS and Linux).
    /// </summary>
    internal static string? RealPath(string path)
    {
        if ((!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) || path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        IntPtr resolved = NativeMethods.RealPath(System.Text.Encoding.UTF8.GetBytes(path + "\0"), IntPtr.Zero);
        if (resolved == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            string? text = System.Runtime.InteropServices.Marshal.PtrToStringUTF8(resolved);
            return text is not null && Path.IsPathFullyQualified(text) ? text : null;
        }
        finally
        {
            NativeMethods.Free(resolved);
        }
    }

    private static class NativeMethods
    {
        // realpath(path, NULL) returns a malloc'd buffer that the caller frees.
        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "realpath", SetLastError = true)]
        [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.SafeDirectories)]
        internal static extern IntPtr RealPath(byte[] nulTerminatedUtf8Path, IntPtr resolved);

        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "free")]
        [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.SafeDirectories)]
        internal static extern void Free(IntPtr pointer);
    }
}
