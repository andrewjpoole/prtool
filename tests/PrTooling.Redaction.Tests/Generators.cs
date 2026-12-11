using System.Text;
using CsCheck;

namespace PrTooling.Redaction.Tests;

/// <summary>CsCheck generators for the §8 property cases. Secret-shaped fragments come from <see cref="FakeSecretFactory"/>.</summary>
internal static class Generators
{
    private static readonly Gen<string> SecretFragment = Gen.Int.Select(Gen.Int[0, 12], (seed, kind) =>
    {
        var f = new FakeSecretFactory(seed);
        return kind switch
        {
            0 => f.GitHubToken(),
            1 => f.LlmKey(),
            2 => f.Jwt(),
            3 => f.AwsAccessKey(),
            4 => f.EntraSecret(),
            5 => f.StorageKeyShape(),
            6 => "?sig=" + f.SasSignature(),
            7 => "Authorization: Bearer " + f.NextAlnum(30),
            8 => "amqp://u:" + f.NextAlnum(10) + "@h",
            9 => FakeSecretFactory.PemBegin(),
            10 => FakeSecretFactory.PemEnd(),
            11 => "[[REDACTED:GITHUB_TOKEN:" + f.Chars("0123456789abcdef", 8) + "]]",
            _ => f.DerBase64(220),
        };
    });

    /// <summary>Any UTF-16 code unit except '\n', including '\r' and lone surrogates.</summary>
    private static readonly Gen<string> NoiseFragment = Gen.String[Gen.Char[(char)0, (char)0xFFFF].Where(c => c != '\n'), 0, 40];

    private static readonly Gen<string> PunctuationFragment = Gen.OneOf(
        " ", "\"", "'", "=", ":", ";", "@", "/", "?", "&", "-", "+", "\\n", "\t", "\r", "@@", "{", "}", "[[", "]]", "Q~", "==");

    /// <summary>One line's content: no '\n'.</summary>
    public static Gen<string> LineContent { get; } =
        Gen.Frequency((3, NoiseFragment), (2, SecretFragment), (3, PunctuationFragment))
            .Array[0, 6]
            .Select(parts => string.Concat(parts));

    /// <summary>Multi-line text with a random mix of '\n' and '\r\n' endings.</summary>
    public static Gen<string> Text { get; } =
        Gen.Select(LineContent, Gen.Bool).Array[0, 12].Select(lines =>
        {
            var builder = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                builder.Append(lines[i].Item1);
                if (i < lines.Length - 1)
                {
                    builder.Append(lines[i].Item2 ? "\r\n" : "\n");
                }
            }

            return builder.ToString();
        });

    private static readonly Gen<string> DiffPath = Gen.OneOf("src/A.cs", "conf/app.json", "keys/sign.key", "certs/tls.pem", "docs/readme.md");

    private static readonly Gen<(char Prefix, string Content)> BodyLine =
        Gen.Select(Gen.OneOf(' ', '+', '-'), LineContent.Select(c => c.Replace("\r", string.Empty, StringComparison.Ordinal)));

    private static readonly Gen<string> Hunk = Gen.Select(Gen.Int[1, 500], LineContent, BodyLine.Array[1, 8], Gen.Bool).Select((start, context, body, noNewline) =>
    {
        int oldCount = body.Count(b => b.Prefix != '+');
        int newCount = body.Count(b => b.Prefix != '-');
        var builder = new StringBuilder();
        builder.Append("@@ -").Append(start).Append(',').Append(oldCount).Append(" +").Append(start).Append(',').Append(newCount).Append(" @@");
        string safeContext = context.Replace("\r", string.Empty, StringComparison.Ordinal);
        if (safeContext.Length > 0)
        {
            builder.Append(' ').Append(safeContext);
        }

        foreach ((char prefix, string content) in body)
        {
            builder.Append('\n').Append(prefix).Append(content);
        }

        if (noNewline)
        {
            builder.Append("\n\\ No newline at end of file");
        }

        return builder.ToString();
    });

    /// <summary>Well-formed git diffs with random hunk content (including excluded key files).</summary>
    public static Gen<string> Diff { get; } =
        Gen.Select(DiffPath, Hunk.Array[1, 3]).Array[1, 3].Select(files =>
        {
            var builder = new StringBuilder();
            foreach ((string path, string[] hunks) in files.DistinctBy(f => f.Item1))
            {
                builder.Append("diff --git a/").Append(path).Append(" b/").Append(path).Append('\n')
                    .Append("index 1111111..2222222 100644\n")
                    .Append("--- a/").Append(path).Append('\n')
                    .Append("+++ b/").Append(path).Append('\n');
                foreach (string hunk in hunks)
                {
                    builder.Append(hunk).Append('\n');
                }
            }

            return builder.ToString();
        });
}
