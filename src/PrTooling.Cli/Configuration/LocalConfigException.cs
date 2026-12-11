using System.Text;

namespace PrTooling.Cli.Configuration;

/// <summary>
/// The local configuration cannot be used. The message is one actionable line that names the
/// file and (when there is one) the key, and points to prtool.example.json. The command exits
/// with <see cref="ExitCode"/> before any gh, git or LLM call (ADR-0001 §2.1).
/// </summary>
public sealed class LocalConfigException : Exception
{
    public const int ExitCode = 2;
    public const string ExampleFileName = "prtool.example.json";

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

    internal static string Format(string? path, string? key, string problem)
    {
        var builder = new StringBuilder("error: local configuration");
        if (path is not null)
        {
            builder.Append(' ').Append(Printable(path));
        }

        if (key is not null)
        {
            builder.Append(": ").Append(Printable(key));
        }

        builder.Append(": ").Append(problem)
            .Append(". See ").Append(ExampleFileName).Append(" for the format.");
        return builder.ToString();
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
