using System.Text;
using PrTooling.Core.Validation;

namespace PrTooling.Cli.Files;

/// <summary>
/// The one place that turns a file's bytes into lines for display and names the command that makes a file available.
/// Shared by <c>prtool files show</c> and the viewer's file route, so the two always agree.
/// Lines are split on LF only and one trailing CR is dropped; the count is the validator's (<see cref="TextLines.Count"/>), so
/// line numbers agree with anchor bounds. Control characters (except tab), bidirectional characters and U+2028/U+2029 become U+FFFD.
/// </summary>
internal sealed class FileText
{
    private readonly string[] _lines;

    private FileText(string[] lines) => _lines = lines;

    /// <summary>The number of lines by the validator's rule.</summary>
    public int TotalLines => _lines.Length;

    public static FileText Of(byte[] content)
    {
        int count = (int)TextLines.Count(content);
        string[] all = Encoding.UTF8.GetString(content).Split('\n');
        if (all.Length > count)
        {
            all = all[..count];
        }

        return new FileText(all);
    }

    /// <summary>Line <paramref name="n"/> (1-based), sanitised.</summary>
    public string Line(int n)
    {
        string text = _lines[n - 1];
        return Sanitise(text.EndsWith('\r') ? text[..^1] : text);
    }

    /// <summary>
    /// One line of untrusted file text: control (except tab), bidirectional and Unicode line-break characters become U+FFFD,
    /// so a line can never carry an escape sequence, reorder what follows or start a line of its own. (Not <c>Echo</c>, which
    /// would turn U+2028 into an escaped newline: the file's line numbering is by LF only.)
    /// </summary>
    public static string Sanitise(string line)
    {
        var sb = new StringBuilder(line.Length);
        foreach (char ch in line)
        {
            bool control = char.IsControl(ch) && ch != '\t';
            bool bidi = ch is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u061C';
            sb.Append(control || bidi || ch is '\u2028' or '\u2029' ? '\uFFFD' : ch);
        }

        return sb.ToString();
    }

    /// <summary>
    /// The command that would make a file available: <c>prtool files fetch --snapshot &lt;dir&gt; [--repo o/r --ref sha] &lt;path&gt;</c>.
    /// Every part is echo-sanitised, so untrusted text can never break the line.
    /// </summary>
    public static string FetchCommand(string snapshot, string? repo, string? sha, string path) =>
        repo is null || sha is null
            ? $"prtool files fetch --snapshot {FilesCommand.Echo(snapshot)} {FilesCommand.Echo(path)}"
            : $"prtool files fetch --snapshot {FilesCommand.Echo(snapshot)} --repo {FilesCommand.Echo(repo)} --ref {FilesCommand.Echo(sha)} {FilesCommand.Echo(path)}";
}
