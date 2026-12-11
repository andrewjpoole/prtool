using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Core.Validation.Schema;

/// <summary>
/// A JSON Schema <c>pattern</c> evaluated with ECMA-262 semantics in Unicode mode (the <c>u</c> flag,
/// ajv 8's default), translated to a .NET regex. Only a closed subset of the ECMA grammar is accepted;
/// anything else is refused when the schema loads (<see cref="SchemaLoadException"/>), never guessed.
/// <para>
/// Accepted: literals, <c>.</c>, character classes with ranges and negation, the class escapes
/// <c>\d \D \s \S \w \W</c>, the character escapes <c>\t \n \v \f \r \0 \xHH \uHHHH \u{H..}</c> and
/// escaped syntax characters, groups <c>( )</c> and <c>(?: )</c> (no backreferences), lookaheads
/// <c>(?= )</c> and <c>(?! )</c>, alternation, the quantifiers <c>* + ? {n} {n,} {n,m}</c> (greedy or
/// lazy), and the assertions <c>^</c> and <c>$</c>. Refused: backreferences, named groups,
/// lookbehind, <c>\b</c>, <c>\B</c>, <c>\p</c>, <c>\c</c>, quantified lookaheads, and any literal or
/// range that names a surrogate or a code point above U+FFFF.
/// </para>
/// <para>
/// ECMA semantics, not .NET's: <c>$</c> is the end of input (<c>\z</c>; .NET's <c>$</c> also matches
/// before a final LF); <c>.</c> excludes LF, CR, U+2028 and U+2029; <c>\s</c> is ECMA white space
/// and line terminators (it includes U+FEFF and excludes U+0085); <c>\d</c> and <c>\w</c> are ASCII.
/// </para>
/// <para>
/// Code points, not UTF-16 units: in <c>u</c> mode a class or <c>.</c> matches one code point and
/// <c>{n,m}</c> counts code points. Every set the translator emits treats all supplementary code
/// points and all surrogates alike (it contains all of them or none, otherwise the pattern is
/// refused), so the input is matched after replacing each surrogate pair with the single unit
/// U+D800. Each code point is then one unit, and membership is unchanged.
/// </para>
/// </summary>
internal sealed class EcmaPattern
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private readonly Regex _regex;

    private EcmaPattern(string source, string dotnet)
    {
        Source = source;
        DotnetPattern = dotnet;
        _regex = new Regex(dotnet, RegexOptions.CultureInvariant, MatchTimeout);
    }

    /// <summary>The ECMA source, as written in the schema.</summary>
    public string Source { get; }

    /// <summary>The translated .NET pattern (exposed for tests).</summary>
    public string DotnetPattern { get; }

    /// <exception cref="SchemaLoadException">The pattern is outside the accepted subset or is not valid ECMA.</exception>
    public static EcmaPattern Translate(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var parser = new Parser(source);
        string dotnet = parser.ParsePattern();
        try
        {
            return new EcmaPattern(source, dotnet);
        }
        catch (ArgumentException ex)
        {
            throw new SchemaLoadException($"pattern {Quote(source)} could not be translated: {ex.Message}");
        }
    }

    /// <summary>
    /// ECMA <c>RegExp.prototype.test</c> with the <c>u</c> flag: true when the pattern matches anywhere in
    /// <paramref name="value"/>. A match that runs past the time limit throws <see cref="RegexMatchTimeoutException"/>;
    /// callers treat that as a failed match (fail closed).
    /// </summary>
    public bool IsMatch(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _regex.IsMatch(FoldSupplementary(value));
    }

    // One unit per code point: each well-formed surrogate pair becomes U+D800. Lone surrogates stay
    // as they are; they are code points of their own in u mode, and every emitted set treats them
    // like supplementary code points.
    internal static string FoldSupplementary(string value)
    {
        int first = -1;
        for (int i = 0; i < value.Length - 1; i++)
        {
            if (char.IsHighSurrogate(value[i]) && char.IsLowSurrogate(value[i + 1]))
            {
                first = i;
                break;
            }
        }

        if (first < 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        builder.Append(value, 0, first);
        for (int i = first; i < value.Length; i++)
        {
            if (i + 1 < value.Length && char.IsHighSurrogate(value[i]) && char.IsLowSurrogate(value[i + 1]))
            {
                builder.Append('\uD800');
                i++;
            }
            else
            {
                builder.Append(value[i]);
            }
        }

        return builder.ToString();
    }

    internal static string Quote(string source) => "\"" + source + "\"";

    /// <summary>A set of code points as sorted, disjoint, non-adjacent inclusive ranges.</summary>
    private sealed class CodePointSet
    {
        public const int MaxCodePoint = 0x10FFFF;

        private readonly List<(int Low, int High)> _ranges = [];

        public static CodePointSet Of(params (int Low, int High)[] ranges)
        {
            var set = new CodePointSet();
            foreach ((int low, int high) in ranges)
            {
                set.Add(low, high);
            }

            return set;
        }

        public IReadOnlyList<(int Low, int High)> Ranges => _ranges;

        public void Add(int low, int high)
        {
            _ranges.Add((low, high));
            _ranges.Sort((a, b) => a.Low.CompareTo(b.Low));
            var merged = new List<(int Low, int High)>();
            foreach ((int l, int h) in _ranges)
            {
                if (merged.Count > 0 && l <= merged[^1].High + 1)
                {
                    merged[^1] = (merged[^1].Low, Math.Max(merged[^1].High, h));
                }
                else
                {
                    merged.Add((l, h));
                }
            }

            _ranges.Clear();
            _ranges.AddRange(merged);
        }

        public void AddAll(CodePointSet other)
        {
            foreach ((int l, int h) in other._ranges)
            {
                Add(l, h);
            }
        }

        public CodePointSet Complement()
        {
            var result = new CodePointSet();
            int next = 0;
            foreach ((int l, int h) in _ranges)
            {
                if (l > next)
                {
                    result._ranges.Add((next, l - 1));
                }

                next = h + 1;
            }

            if (next <= MaxCodePoint)
            {
                result._ranges.Add((next, MaxCodePoint));
            }

            return result;
        }

        // Covered count of [low, high].
        public int CountIn(int low, int high)
        {
            int count = 0;
            foreach ((int l, int h) in _ranges)
            {
                int a = Math.Max(l, low);
                int b = Math.Min(h, high);
                if (a <= b)
                {
                    count += b - a + 1;
                }
            }

            return count;
        }
    }

    private sealed class Parser(string source)
    {
        private const int SurrogateLow = 0xD800;
        private const int SurrogateHigh = 0xDFFF;
        private const int SupplementaryLow = 0x10000;

        private static readonly CodePointSet Digit = CodePointSet.Of(('0', '9'));

        private static readonly CodePointSet Word = CodePointSet.Of(('0', '9'), ('A', 'Z'), ('_', '_'), ('a', 'z'));

        // ECMA-262 WhiteSpace and LineTerminator.
        private static readonly CodePointSet Space = CodePointSet.Of(
            (0x09, 0x0D), (0x20, 0x20), (0xA0, 0xA0), (0x1680, 0x1680), (0x2000, 0x200A),
            (0x2028, 0x2029), (0x202F, 0x202F), (0x205F, 0x205F), (0x3000, 0x3000), (0xFEFF, 0xFEFF));

        // '.' without the s flag: everything except the line terminators.
        private static readonly CodePointSet Dot = CodePointSet.Of((0x0A, 0x0A), (0x0D, 0x0D), (0x2028, 0x2029)).Complement();

        private readonly string _s = source;
        private int _i;

        public string ParsePattern()
        {
            string result = ParseDisjunction();
            if (_i < _s.Length)
            {
                throw Refuse($"unexpected '{_s[_i]}' at offset {_i}");
            }

            return result;
        }

        private string ParseDisjunction()
        {
            var builder = new StringBuilder(ParseAlternative());
            while (Peek('|'))
            {
                _i++;
                builder.Append('|').Append(ParseAlternative());
            }

            return builder.ToString();
        }

        private string ParseAlternative()
        {
            var builder = new StringBuilder();
            while (_i < _s.Length && _s[_i] != '|' && _s[_i] != ')')
            {
                builder.Append(ParseTerm());
            }

            return builder.ToString();
        }

        private string ParseTerm()
        {
            char c = _s[_i];
            if (c == '^')
            {
                _i++;
                return @"\A";
            }

            if (c == '$')
            {
                _i++;
                return @"\z";
            }

            if (_s.AsSpan(_i).StartsWith("(?=", StringComparison.Ordinal) || _s.AsSpan(_i).StartsWith("(?!", StringComparison.Ordinal))
            {
                string open = _s.Substring(_i, 3);
                _i += 3;
                string inner = ParseDisjunction();
                Expect(')');
                if (_i < _s.Length && IsQuantifierStart())
                {
                    throw Refuse("a quantified lookahead is not valid in u mode");
                }

                return open + inner + ")";
            }

            string atom = ParseAtom();
            return atom + ParseQuantifier();
        }

        private string ParseAtom()
        {
            char c = _s[_i];
            switch (c)
            {
                case '.':
                    _i++;
                    return Emit(Dot);
                case '[':
                    return Emit(ParseClass());
                case '\\':
                    _i++;
                    return ParseAtomEscape();
                case '(':
                    _i++;
                    if (Peek('?'))
                    {
                        if (_s.AsSpan(_i).StartsWith("?:", StringComparison.Ordinal))
                        {
                            _i += 2;
                        }
                        else
                        {
                            throw Refuse($"group syntax at offset {_i - 1} is not supported (only ( ), (?: ), (?= ) and (?! ))");
                        }
                    }

                    string inner = ParseDisjunction();
                    Expect(')');
                    return "(?:" + inner + ")";
                case ')' or ']' or '{' or '}' or '*' or '+' or '?':
                    throw Refuse($"'{c}' at offset {_i} is a syntax character and must be escaped");
                default:
                    _i++;
                    return EmitLiteral(c);
            }
        }

        private string ParseAtomEscape()
        {
            if (_i >= _s.Length)
            {
                throw Refuse("the pattern ends with '\\'");
            }

            char e = _s[_i];
            CodePointSet? set = ClassEscape(e);
            if (set is not null)
            {
                _i++;
                return Emit(set);
            }

            if (e is 'b' or 'B')
            {
                throw Refuse("word boundaries (\\b, \\B) are not supported");
            }

            return EmitLiteral(CharacterEscape());
        }

        private static CodePointSet? ClassEscape(char e) => e switch
        {
            'd' => Digit,
            'D' => Digit.Complement(),
            's' => Space,
            'S' => Space.Complement(),
            'w' => Word,
            'W' => Word.Complement(),
            _ => null,
        };

        // After the backslash. Returns the code point and consumes the escape.
        private int CharacterEscape()
        {
            char e = _s[_i];
            _i++;
            switch (e)
            {
                case 't': return '\t';
                case 'n': return '\n';
                case 'v': return '\v';
                case 'f': return '\f';
                case 'r': return '\r';
                case '0':
                    if (_i < _s.Length && char.IsAsciiDigit(_s[_i]))
                    {
                        throw Refuse("\\0 followed by a digit is not valid in u mode");
                    }

                    return 0;
                case 'x':
                    return Hex(2);
                case 'u':
                    if (Peek('{'))
                    {
                        _i++;
                        int end = _s.IndexOf('}', _i);
                        if (end < 0 || end == _i || end - _i > 6)
                        {
                            throw Refuse("malformed \\u{...} escape");
                        }

                        int value = ParseHex(_s.AsSpan(_i, end - _i));
                        _i = end + 1;
                        return value;
                    }

                    return Hex(4);
                default:
                    // u mode identity escapes: syntax characters and '/' only. '-' is allowed in classes.
                    if ("^$\\.*+?()[]{}|/".Contains(e, StringComparison.Ordinal))
                    {
                        return e;
                    }

                    if (char.IsAsciiDigit(e))
                    {
                        throw Refuse("backreferences are not supported");
                    }

                    throw Refuse($"the escape \\{e} is not supported");
            }
        }

        private int Hex(int digits)
        {
            if (_i + digits > _s.Length)
            {
                throw Refuse("truncated hex escape");
            }

            int value = ParseHex(_s.AsSpan(_i, digits));
            _i += digits;
            return value;
        }

        private int ParseHex(ReadOnlySpan<char> hex)
        {
            foreach (char h in hex)
            {
                if (!char.IsAsciiHexDigit(h))
                {
                    throw Refuse("malformed hex escape");
                }
            }

            int value = int.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (value > CodePointSet.MaxCodePoint)
            {
                throw Refuse("escape above U+10FFFF");
            }

            return value;
        }

        private CodePointSet ParseClass()
        {
            Expect('[');
            bool negate = false;
            if (Peek('^'))
            {
                negate = true;
                _i++;
            }

            var set = new CodePointSet();
            while (true)
            {
                if (_i >= _s.Length)
                {
                    throw Refuse("unterminated character class");
                }

                if (_s[_i] == ']')
                {
                    _i++;
                    break;
                }

                (int? low, CodePointSet? lowSet) = ClassAtom();
                if (lowSet is not null && Peek('-') && _i + 1 < _s.Length && _s[_i + 1] != ']')
                {
                    throw Refuse("a class escape cannot start a range");
                }

                if (low is not null && Peek('-') && _i + 1 < _s.Length && _s[_i + 1] != ']')
                {
                    _i++;
                    (int? high, CodePointSet? highSet) = ClassAtom();
                    if (high is null || highSet is not null)
                    {
                        throw Refuse("a class range must be between two characters");
                    }

                    if (high < low)
                    {
                        throw Refuse("a class range is out of order");
                    }

                    set.Add(RequireBmp(low.Value), RequireBmp(high.Value));
                }
                else if (lowSet is not null)
                {
                    set.AddAll(lowSet);
                }
                else
                {
                    int cp = RequireBmp(low!.Value);
                    set.Add(cp, cp);
                }
            }

            return negate ? set.Complement() : set;
        }

        // One class atom: a single code point, or a class escape's set.
        private (int? CodePoint, CodePointSet? Set) ClassAtom()
        {
            char c = _s[_i];
            if (c != '\\')
            {
                _i++;
                return (c, null);
            }

            _i++;
            if (_i >= _s.Length)
            {
                throw Refuse("unterminated escape in a character class");
            }

            char e = _s[_i];
            CodePointSet? set = ClassEscape(e);
            if (set is not null)
            {
                _i++;
                return (null, set);
            }

            if (e == 'b')
            {
                _i++;
                return ('\b', null);
            }

            if (e == '-')
            {
                _i++;
                return ('-', null);
            }

            return (CharacterEscape(), null);
        }

        private string ParseQuantifier()
        {
            if (_i >= _s.Length)
            {
                return string.Empty;
            }

            string quantifier;
            char c = _s[_i];
            if (c is '*' or '+' or '?')
            {
                _i++;
                quantifier = c.ToString();
            }
            else if (c == '{')
            {
                int close = _s.IndexOf('}', _i);
                if (close < 0)
                {
                    throw Refuse("unterminated {n,m} quantifier");
                }

                string body = _s.Substring(_i + 1, close - _i - 1);
                string[] parts = body.Split(',');
                if (parts.Length is < 1 or > 2 || !IsNumber(parts[0]) || (parts.Length == 2 && parts[1].Length > 0 && !IsNumber(parts[1])))
                {
                    throw Refuse($"malformed quantifier {{{body}}}");
                }

                if (parts.Length == 2 && parts[1].Length > 0 &&
                    int.Parse(parts[1], CultureInfo.InvariantCulture) < int.Parse(parts[0], CultureInfo.InvariantCulture))
                {
                    throw Refuse($"quantifier {{{body}}} is out of order");
                }

                _i = close + 1;
                quantifier = "{" + body + "}";
            }
            else
            {
                return string.Empty;
            }

            if (Peek('?'))
            {
                _i++;
                quantifier += "?";
            }

            if (_i < _s.Length && IsQuantifierStart())
            {
                throw Refuse("a quantifier cannot follow a quantifier");
            }

            return quantifier;
        }

        private static bool IsNumber(string text) =>
            text.Length is > 0 and <= 6 && text.All(char.IsAsciiDigit);

        private bool IsQuantifierStart() => _s[_i] is '*' or '+' or '?' or '{';

        private bool Peek(char c) => _i < _s.Length && _s[_i] == c;

        private void Expect(char c)
        {
            if (!Peek(c))
            {
                throw Refuse($"expected '{c}' at offset {_i}");
            }

            _i++;
        }

        private int RequireBmp(int codePoint)
        {
            if (codePoint >= SupplementaryLow || codePoint is >= SurrogateLow and <= SurrogateHigh)
            {
                throw Refuse("a literal surrogate or supplementary code point is not supported");
            }

            return codePoint;
        }

        private string EmitLiteral(int codePoint)
        {
            RequireBmp(codePoint);
            return string.Create(CultureInfo.InvariantCulture, $"\\u{codePoint:X4}");
        }

        // A class over UTF-16 units of the folded input (see the type remarks).
        private string Emit(CodePointSet set)
        {
            int surrogates = set.CountIn(SurrogateLow, SurrogateHigh);
            int supplementary = set.CountIn(SupplementaryLow, CodePointSet.MaxCodePoint);
            bool all = surrogates == SurrogateHigh - SurrogateLow + 1 && supplementary == CodePointSet.MaxCodePoint - SupplementaryLow + 1;
            bool none = surrogates == 0 && supplementary == 0;
            if (!all && !none)
            {
                throw Refuse("a set that holds some but not all surrogates or supplementary code points is not supported");
            }

            var builder = new StringBuilder("[");
            bool empty = true;
            foreach ((int low, int high) in set.Ranges)
            {
                int l = low;
                int h = Math.Min(high, 0xFFFF);
                if (l > h)
                {
                    continue;
                }

                empty = false;
                builder.Append(CultureInfo.InvariantCulture, $"\\u{l:X4}");
                if (h > l)
                {
                    builder.Append(CultureInfo.InvariantCulture, $"-\\u{h:X4}");
                }
            }

            return empty ? "(?!)" : builder.Append(']').ToString();
        }

        private SchemaLoadException Refuse(string reason) => new($"pattern {Quote(_s)} is refused: {reason}.");
    }
}
