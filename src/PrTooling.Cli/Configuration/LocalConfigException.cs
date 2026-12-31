using System.Text;

namespace PrTooling.Cli.Configuration;

/// <summary>
/// A usage error: the exit code (<see cref="ExitCode"/>) and the one-line, control-safe printing shared by the commands.
/// </summary>
public sealed class LocalConfigException : Exception
{
    public const int ExitCode = 2;

    public LocalConfigException()
    {
    }

    public LocalConfigException(string message)
        : base(message)
    {
    }

    public LocalConfigException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Makes a value safe for one stderr line: control characters become '?', long values are cut.</summary>
    internal static string Printable(string value)
    {
        const int max = 200;
        var builder = new StringBuilder(Math.Min(value.Length, max + 3));
        foreach (char c in value)
        {
            if (builder.Length >= max)
            {
                builder.Append("...");
                break;
            }

            builder.Append(char.IsControl(c) ? '?' : c);
        }

        return builder.ToString();
    }
}
