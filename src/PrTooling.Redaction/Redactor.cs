using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Redaction;

/// <summary>
/// The redaction engine (redaction-spec §4). A pure function of (input, context, key, policy
/// version). Every member fails closed: on any problem it throws <see cref="RedactionException"/>
/// and never returns the raw text. The exception never quotes the input.
/// </summary>
public sealed class Redactor : IRedactor
{
    /// <summary>Detection rounds per line before the line is declared UNSCANNABLE (fail closed).</summary>
    internal const int DefaultMaxRounds = 8;

    private readonly RedactionKey _key;
    private readonly IReadOnlySet<string> _knownPublicSha256;
    private readonly int _maxRounds;
    private readonly IReadOnlyList<LineDetector> _detectors;

    public Redactor(RedactionKey key)
        : this(key, KnownPublicValues.DefaultSha256)
    {
    }

    /// <summary>
    /// A redactor that also redacts the user's <c>CUSTOM_TERM</c> denylist (§3.6): each term is matched
    /// case-insensitively as a literal anywhere in a line. Terms are trimmed and blank terms ignored. A
    /// term containing a line break can never match a line, so it is refused (fail closed). Exception
    /// messages never quote a term.
    /// </summary>
    public Redactor(RedactionKey key, IEnumerable<string> customTerms)
        : this(key, KnownPublicValues.DefaultSha256, DefaultMaxRounds, customTerms ?? throw new ArgumentNullException(nameof(customTerms)))
    {
    }

    /// <summary>Test seam: supplies the known-public SHA-256 set (§3.7) in place of the built-in one.</summary>
    internal Redactor(RedactionKey key, IReadOnlySet<string> knownPublicSha256)
        : this(key, knownPublicSha256, DefaultMaxRounds)
    {
    }

    /// <summary>Test seam: also lowers the per-line round bound so the UNSCANNABLE fallback can be exercised.</summary>
    internal Redactor(RedactionKey key, IReadOnlySet<string> knownPublicSha256, int maxRounds, IEnumerable<string>? customTerms = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(knownPublicSha256);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRounds);
        _key = key;
        _knownPublicSha256 = knownPublicSha256;
        _maxRounds = maxRounds;
        _detectors = Detectors.WithCustomTerms(CustomTerms(customTerms));
    }

    private static List<string> CustomTerms(IEnumerable<string>? terms)
    {
        var result = new List<string>();
        if (terms is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? raw in terms)
        {
            if (raw is null)
            {
                throw new ArgumentException("A custom term is null.", nameof(terms));
            }

            string term = raw.Trim();
            if (term.Length == 0)
            {
                continue;
            }

            if (term.AsSpan().ContainsAny('\n', '\r'))
            {
                throw new ArgumentException("A custom term contains a line break; terms are matched within one line.", nameof(terms));
            }

            if (seen.Add(term))
            {
                result.Add(term);
            }
        }

        return result;
    }

    public RedactedText Redact(string text, RedactionContext context)
    {
        (string output, List<RedactionRecord> records) = Run(text, context, Mode.Redact);
        return new RedactedText(output, records);
    }

    public IReadOnlyList<RedactionRecord> Scan(string text, RedactionContext context) =>
        Run(text, context, Mode.Redact).Records.AsReadOnly();

    public ExcludedDiff ExcludeFiles(string diff, IReadOnlySet<string>? excludedPaths = null, IReadOnlySet<string>? clearedPaths = null)
    {
        var context = new RedactionContext(RedactionInputKind.DiffText) { ExcludedPaths = excludedPaths, ClearedPaths = clearedPaths };
        return FailClosed(() =>
        {
            CheckSize(diff);
            var engine = new Engine(_key, _knownPublicSha256, _maxRounds, _detectors, diff, context);
            string output = engine.Execute(Mode.ExcludeOnly);
            return new ExcludedDiff(output, DiffLayout.ExcludedFiles(engine.Entries));
        });
    }

    private (string Output, List<RedactionRecord> Records) Run(string text, RedactionContext context, Mode mode)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(context);
        return FailClosed(() =>
        {
            CheckSize(text);
            var engine = new Engine(_key, _knownPublicSha256, _maxRounds, _detectors, text, context);
            string output = engine.Execute(mode);
            return (output, engine.Records);
        });
    }

    private static void CheckSize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > RedactionPolicy.MaxInputBytes || Encoding.UTF8.GetByteCount(text) > RedactionPolicy.MaxInputBytes)
        {
            throw new RedactionException("The input is larger than the 20 MiB redaction limit; split it and redact each part.");
        }
    }

    private static T FailClosed<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (RedactionException)
        {
            throw;
        }
#pragma warning disable CA1031 // Fail closed (§1.1): any fault becomes a RedactionException that quotes no input.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            throw new RedactionException($"Redaction failed ({ex.GetType().Name}); nothing was produced.");
        }
    }

    internal enum Mode
    {
        Redact,
        ExcludeOnly,
    }

    private readonly record struct Span(int Start, int End, string Category, Severity Severity, string DetectorId, int Order, bool Redact, bool Probe = false);

    private readonly record struct Block(string Id, string DetectorId);

    private readonly record struct Created(int Start, int Length, string Category, Severity Severity, string DetectorId, string Id);

    /// <summary>One run over one input.</summary>
    private sealed class Engine
    {
        private const string PemBlockDetector = "pem.block";
        private const string PuttyDetector = "pem.putty";
        private const string PemInlineDetector = "pem.inline";
        private const string UnscannableDetector = "limit.unscannable";
        private const string ExcludedDetector = "file.excluded";
        private const string KnownPublicDetector = "allow.known-public";

        private readonly int _maxRounds;
        private readonly RedactionKey _key;
        private readonly IReadOnlySet<string> _knownPublic;
        private readonly IReadOnlyList<LineDetector> _detectors;
        private readonly RedactionContext _context;
        private readonly string _input;
        private readonly string[] _lines;
        private readonly bool[] _hasCr;
        private readonly LineInfo[] _infos;
        private readonly Block?[] _blocks;

        public Engine(RedactionKey key, IReadOnlySet<string> knownPublic, int maxRounds, IReadOnlyList<LineDetector> detectors, string input, RedactionContext context)
        {
            _key = key;
            _detectors = detectors;
            _maxRounds = maxRounds;
            _knownPublic = knownPublic;
            _context = context;
            _input = input;

            // Step 1: split on '\n', keeping '\r' aside so it is restored per line.
            _lines = input.Split('\n');
            _hasCr = new bool[_lines.Length];
            for (int i = 0; i < _lines.Length; i++)
            {
                if (_lines[i].EndsWith('\r'))
                {
                    _hasCr[i] = true;
                    _lines[i] = _lines[i][..^1];
                }
            }

            if (context.Kind == RedactionInputKind.DiffText)
            {
                (_infos, Entries) = DiffLayout.Analyze(_lines, context.ExcludedPaths, context.ClearedPaths);
            }
            else
            {
                _infos = DiffLayout.Plain(_lines.Length, context);
                Entries = [];
            }

            _blocks = new Block?[_lines.Length];
        }

        public List<FileEntry> Entries { get; }

        public List<RedactionRecord> Records { get; } = [];

        public string Execute(Mode mode)
        {
            if (mode == Mode.Redact)
            {
                MarkPrivateKeyBlocks();
            }

            var output = new string[_lines.Length];
            for (int i = 0; i < _lines.Length; i++)
            {
                output[i] = mode == Mode.Redact ? RedactLine(i) : ExcludeLine(i);
            }

            var builder = new StringBuilder(_input.Length + 64);
            for (int i = 0; i < output.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append('\n');
                }

                builder.Append(output[i]);
                if (_hasCr[i])
                {
                    builder.Append('\r');
                }
            }

            string result = builder.ToString();

            // Step 7: the line count must not change (§1.2). Callers fail closed on the throw.
            if (result.AsSpan().Count('\n') != _input.AsSpan().Count('\n'))
            {
                throw new RedactionException("Redaction changed the line count; nothing was produced.");
            }

            return result;
        }

        // ---- §3.1 multi-line private keys ----

        private void MarkPrivateKeyBlocks()
        {
            foreach (List<int> view in Views())
            {
                MarkBlocksInView(view);
            }
        }

        /// <summary>
        /// Line sequences the §3.1 state machine runs over: per hunk, the head side (context and
        /// added lines) then the base side (context and removed lines); runs of plain lines; or the
        /// whole text for non-diff input. A block never crosses a view boundary.
        /// </summary>
        private List<List<int>> Views()
        {
            var plain = new List<int>();
            var head = new List<int>();
            var baseSide = new List<int>();
            int hunk = -1;
            var views = new List<List<int>>();

            for (int i = 0; i < _lines.Length; i++)
            {
                LineInfo info = _infos[i];
                if (info.Role == LineRole.Plain)
                {
                    plain.Add(i);
                    continue;
                }

                Flush(plain);
                if (info.Role != LineRole.Body)
                {
                    continue;
                }

                if (info.Hunk != hunk)
                {
                    Flush(head);
                    Flush(baseSide);
                    hunk = info.Hunk;
                }

                if (info.Change is DiffChange.Context or DiffChange.Added)
                {
                    head.Add(i);
                }

                if (info.Change is DiffChange.Context or DiffChange.Removed)
                {
                    baseSide.Add(i);
                }
            }

            Flush(plain);
            Flush(head);
            Flush(baseSide);

            // Head views first: a context line in a block on both sides takes the head side's id.
            return views;

            void Flush(List<int> lines)
            {
                if (lines.Count > 0)
                {
                    views.Add([.. lines]);
                    lines.Clear();
                }
            }
        }

        private void MarkBlocksInView(List<int> view)
        {
            int k = 0;
            while (k < view.Count)
            {
                ReadOnlySpan<char> content = Content(view[k]);
                int last;
                int first = k;
                string detector;

                if (content.TrimStart().StartsWith(PrivateKeyMarkers.PuttyHeader, StringComparison.Ordinal))
                {
                    detector = PuttyDetector;
                    last = FindBlockEnd(view, k, static c => c.TrimStart().StartsWith(PrivateKeyMarkers.PuttyMacLine, StringComparison.Ordinal));
                }
                else
                {
                    string line = _lines[view[k]];
                    int open = UnclosedBegin(line, Math.Min(_infos[view[k]].ScanStart, line.Length));
                    if (open < 0)
                    {
                        // No BEGIN, or every BEGIN is closed on the same line: the single-line form only.
                        k++;
                        continue;
                    }

                    detector = PemBlockDetector;
                    last = FindBlockEnd(view, k, static c => PrivateKeyMarkers.End.IsMatch(c));

                    // B1: an escaped "\n" after an unclosed BEGIN (a key in a C# concatenation or a
                    // wrapped JSON string) keeps the BEGIN line's inline span, and the key body on the
                    // following physical lines is still a block, through END, the view boundary or the cap.
                    if (line.IndexOf("\\n", open, StringComparison.Ordinal) >= 0)
                    {
                        first = k + 1;
                    }
                }

                var blockText = new StringBuilder();
                for (int j = k; j <= last; j++)
                {
                    blockText.Append(Content(view[j])).Append('\n');
                }

                string id = _key.ComputeId(blockText.ToString().AsSpan(0, blockText.Length - 1));
                for (int j = first; j <= last; j++)
                {
                    _blocks[view[j]] ??= new Block(id, detector);
                }

                // A line that ends this block can open the next one (a second key after the END marker).
                k = last > k && UnclosedBegin(_lines[view[last]], EndOfEndMarker(view[last])) >= 0 ? last : last + 1;
            }
        }

        /// <summary>
        /// The index just after the last BEGIN marker in <paramref name="line"/> (from <paramref name="from"/>)
        /// that has no END marker after it on the same line, or -1 when there is none.
        /// </summary>
        private static int UnclosedBegin(string line, int from)
        {
            int position = from;
            while (position <= line.Length)
            {
                Match begin = PrivateKeyMarkers.Begin.Match(line, position);
                if (!begin.Success)
                {
                    return -1;
                }

                int after = begin.Index + begin.Length;
                Match end = PrivateKeyMarkers.End.Match(line, after);
                if (!end.Success)
                {
                    return after;
                }

                position = end.Index + end.Length;
            }

            return -1;
        }

        /// <summary>The index just after the first END marker on <paramref name="line"/>'s content, or its scan start when there is none.</summary>
        private int EndOfEndMarker(int line)
        {
            int scanStart = Math.Min(_infos[line].ScanStart, _lines[line].Length);
            Match end = PrivateKeyMarkers.End.Match(_lines[line], scanStart);
            return end.Success ? end.Index + end.Length : scanStart;
        }

        /// <summary>The END line, or the last line within the 200-line cap or before the view boundary (fail closed).</summary>
        private int FindBlockEnd(List<int> view, int start, Func<string, bool> isEnd)
        {
            int limit = Math.Min(view.Count, start + RedactionPolicy.MaxPrivateKeyBlockLines);
            for (int j = start + 1; j < limit; j++)
            {
                if (isEnd(Content(view[j]).ToString()))
                {
                    return j;
                }
            }

            return limit - 1;
        }

        // ---- per-line redaction ----

        private ReadOnlySpan<char> Content(int line) => _lines[line].AsSpan(Math.Min(_infos[line].ScanStart, _lines[line].Length));

        private string ExcludeLine(int i) => _infos[i].Role switch
        {
            LineRole.ExcludedBody => ReplaceExcluded(i),
            LineRole.ExcludedHunkHeader => ReplaceExcluded(i),
            _ => _lines[i],
        };

        private string RedactLine(int i)
        {
            LineInfo info = _infos[i];
            switch (info.Role)
            {
                case LineRole.Header or LineRole.Marker:
                    return _lines[i];
                case LineRole.ExcludedBody or LineRole.ExcludedHunkHeader:
                    return ReplaceExcluded(i);
            }

            if (_blocks[i] is Block block)
            {
                return ReplaceBlockLine(i, block);
            }

            string line = _lines[i];
            int scanStart = Math.Min(info.ScanStart, line.Length);
            string content = line[scanStart..];
            if (content.Length == 0)
            {
                return line;
            }

            if (LengthWithoutPlaceholders(content) > RedactionPolicy.MaxLineLength)
            {
                return Unscannable(i, scanStart, content);
            }

            // Detect and replace until nothing new is found. A replacement can change a neighbour's
            // boundary (a "\b" or a delimiter class next to a token), so one pass is not always
            // stable; iterating makes the output a fixpoint, which is what makes redaction
            // idempotent (§8 test 31). Each round only replaces text outside placeholders.
            string current = content;
            var created = new List<Created>();
            List<Span> flags;
            for (int round = 0; ; round++)
            {
                List<Span> spans;
                try
                {
                    spans = Detect(current, info.Path);
                }
                catch (RegexMatchTimeoutException)
                {
                    return Unscannable(i, scanStart, content);
                }

                if (!spans.Exists(s => s.Redact))
                {
                    flags = spans;
                    break;
                }

                if (round == _maxRounds)
                {
                    // Not converging: fail closed on the whole line.
                    return Unscannable(i, scanStart, content);
                }

                current = Apply(current, spans, created);
            }

            if (created.Count == 0 && flags.Count == 0)
            {
                return line;
            }

            foreach (Created c in created)
            {
                AddRecord(i, scanStart + c.Start, c.Length, c.Category, c.Severity, c.DetectorId, c.Id, redacted: true);
            }

            foreach (Span flag in flags)
            {
                string id = _key.ComputeId(current.AsSpan(flag.Start, flag.End - flag.Start));
                AddRecord(i, scanStart + flag.Start, flag.End - flag.Start, flag.Category, flag.Severity, flag.DetectorId, id, redacted: false);
            }

            SortLineRecords(i);
            return line[..scanStart] + current;
        }

        private void SortLineRecords(int line)
        {
            int first = Records.FindIndex(r => r.Line == line + 1);
            if (first >= 0)
            {
                Records.Sort(first, Records.Count - first, Comparer<RedactionRecord>.Create(static (a, b) => a.StartCol.CompareTo(b.StartCol)));
            }
        }

        private string ReplaceExcluded(int i)
        {
            LineInfo info = _infos[i];
            string line = _lines[i];
            int scanStart = Math.Min(info.ScanStart, line.Length);
            if (scanStart == line.Length)
            {
                // Nothing after the prefix (or an empty function context): nothing to replace.
                return line;
            }

            string id = _key.ComputeId(Entries[info.Entry].IdPath);
            string placeholder = Placeholder.Format(RedactionCategories.ExcludedFile, id);
            string head = line[..scanStart] + (info.Role == LineRole.ExcludedHunkHeader ? " " : string.Empty);
            AddRecord(i, head.Length, placeholder.Length, RedactionCategories.ExcludedFile, Severity.Info, ExcludedDetector, id, redacted: true);
            return head + placeholder;
        }

        private string ReplaceBlockLine(int i, Block block)
        {
            string line = _lines[i];
            int scanStart = Math.Min(_infos[i].ScanStart, line.Length);
            ReadOnlySpan<char> content = line.AsSpan(scanStart);
            int indent = content.Length - content.TrimStart().Length;
            string head = line[..(scanStart + indent)];
            string placeholder = Placeholder.Format(RedactionCategories.PrivateKey, block.Id);
            AddRecord(i, head.Length, placeholder.Length, RedactionCategories.PrivateKey, Severity.Critical, block.DetectorId, block.Id, redacted: true);
            return head + placeholder;
        }

        private string Unscannable(int i, int scanStart, string content)
        {
            string id = _key.ComputeId(content);
            string placeholder = Placeholder.Format(RedactionCategories.Unscannable, id);
            AddRecord(i, scanStart, placeholder.Length, RedactionCategories.Unscannable, Severity.Low, UnscannableDetector, id, redacted: true);
            return _lines[i][..scanStart] + placeholder;
        }

        private static int LengthWithoutPlaceholders(string content)
        {
            if (content.Length <= RedactionPolicy.MaxLineLength || !content.Contains(Placeholder.Prefix, StringComparison.Ordinal))
            {
                return content.Length;
            }

            int length = content.Length;
            foreach (ValueMatch m in Placeholder.Anywhere.EnumerateMatches(content))
            {
                length -= m.Length;
            }

            return length;
        }

        // ---- steps 3 and 4: detect, allowlist, merge ----

        private List<Span> Detect(string content, string? path)
        {
            var candidates = new List<Span>();

            // §3.1 single-line form.
            foreach (Match begin in PrivateKeyMarkers.Begin.Matches(content))
            {
                Match end = PrivateKeyMarkers.End.Match(content, begin.Index + begin.Length);
                candidates.Add(new Span(begin.Index, end.Success ? end.Index + end.Length : content.Length,
                    RedactionCategories.PrivateKey, Severity.Critical, PemInlineDetector, 0, true));
            }

            // Line-context rules (line filters, integrity lines, severity context) ignore placeholders
            // already in the line: a category name such as CERTIFICATE_BLOB must not satisfy a "cert"
            // filter on a second pass, or redaction would not be idempotent (§8 test 31).
            string lineContext = MaskPlaceholders(content);

            // §3.2 to §3.6, in table order.
            bool? integrity = null;
            for (int d = 0; d < _detectors.Count; d++)
            {
                LineDetector detector = _detectors[d];
                if (detector.LineGate is not null && !detector.LineGate(lineContext))
                {
                    continue;
                }

                if (detector.SkipInIntegrityContext && (integrity ??= Allowlists.IsIntegrityHashContext(path, lineContext)))
                {
                    continue;
                }

                if (detector.SkipOnPublicKeyLine && Allowlists.IsPublicKeyLine(lineContext))
                {
                    continue;
                }

                string text = detector.MatchMasked ? lineContext : content;
                Severity severity = detector.SeverityFor(lineContext);
                if (detector.Terms is { } terms)
                {
                    foreach ((int start, int length) in terms.Matches(text))
                    {
                        candidates.Add(new Span(start, start + length, detector.Category, severity, detector.Id, d + 1, Redact: true));
                    }

                    continue;
                }

                Regex pattern = detector.Pattern ?? throw new InvalidOperationException("A detector has neither a pattern nor terms.");
                int position = 0;
                while (position <= text.Length)
                {
                    Match m = pattern.Match(text, position);
                    if (!m.Success)
                    {
                        break;
                    }

                    if (detector.Parts is { } rule)
                    {
                        // §3.6 window coverage: every disjoint passing part is a span, and scanning resumes
                        // after the first separator in the match, so a number that the match cap cut off (or
                        // that follows a swallowed word or digit group) is reached by a later match.
                        foreach (Candidate part in FinancialData.PassingParts(text, new Candidate(m.Index, m.Length, detector.Category, severity, detector.Id), rule))
                        {
                            candidates.Add(new Span(part.Start, part.Start + part.Length, part.Category, part.Severity, part.DetectorId, d + 1, Redact: true));
                        }

                        int separator = text.AsSpan(m.Index, m.Length).IndexOfAny(rule.Separators);
                        position = separator >= 0 ? m.Index + separator + 1 : m.Index + Math.Max(m.Length, 1);
                        continue;
                    }

                    Group g = m.Groups[detector.Group];
                    if (g.Success && g.Length > 0)
                    {
                        var found = new Candidate(g.Index, g.Length, detector.Category, severity, detector.Id);
                        if ((detector.Refine is null ? found : detector.Refine(text, lineContext, m, found)) is Candidate kept && kept.Length > 0)
                        {
                            candidates.Add(new Span(kept.Start, kept.Start + kept.Length, kept.Category, kept.Severity, kept.DetectorId, d + 1,
                                Redact: !detector.FlagOnly, Probe: detector.KnownPublicProbe));
                        }
                    }

                    // Resume at the end of the replaced group, so that a boundary character consumed
                    // by this match can start the next one.
                    position = Math.Max(g.Success ? g.Index + g.Length : m.Index + m.Length, m.Index + 1);
                }
            }

            return Filter(content, candidates);
        }

        private static string MaskPlaceholders(string content)
        {
            if (!content.Contains(Placeholder.Prefix, StringComparison.Ordinal))
            {
                return content;
            }

            char[] masked = content.ToCharArray();
            foreach (ValueMatch m in Placeholder.Anywhere.EnumerateMatches(content))
            {
                masked.AsSpan(m.Index, m.Length).Fill(' ');
            }

            return new string(masked);
        }

        /// <summary>§3.7 allowlists, then the §4 step 4 merge.</summary>
        private List<Span> Filter(string content, List<Span> candidates)
        {
            if (candidates.Count == 0)
            {
                return candidates;
            }

            var existing = new List<(int Start, int End)>();
            if (content.Contains(Placeholder.Prefix, StringComparison.Ordinal))
            {
                foreach (ValueMatch m in Placeholder.Anywhere.EnumerateMatches(content))
                {
                    existing.Add((m.Index, m.Index + m.Length));
                }
            }

            var redact = new List<Span>();
            var flags = new List<Span>();
            foreach (Span span in candidates)
            {
                // Placeholders already in the text are allowlisted, so redaction is idempotent (§3.7),
                // but only the text they cover (B3b): a span that also covers text outside them is
                // redacted in the parts outside them, and a span wholly inside them is dropped. The
                // inline private-key span is kept whole: it starts at a BEGIN marker, which must not
                // survive (a surviving marker would start a multi-line block on the next pass).
                if (span.DetectorId == PemInlineDetector || existing.Count == 0)
                {
                    Consider(span);
                    continue;
                }

                int cursor = span.Start;
                foreach ((int start, int end) in existing)
                {
                    if (end <= cursor || start >= span.End)
                    {
                        continue;
                    }

                    if (start > cursor)
                    {
                        Consider(span with { Start = cursor, End = start });
                    }

                    cursor = end;
                }

                if (cursor < span.End)
                {
                    Consider(span with { Start = cursor });
                }
            }

            void Consider(Span span)
            {
                // Flag-only detectors (PUBLIC_IP) record without redacting; no value allowlist applies.
                if (!span.Redact && !span.Probe)
                {
                    flags.Add(span);
                    return;
                }

                // WI-R2 (Faramir R4): the user's denylist wins over the §3.7 value allowlists, so a term such as
                // "Example", "Todo" or "zz" is redacted, not dropped as a placeholder or known-public value.
                if (span.DetectorId == RedactionDetectorIds.CustomTerm)
                {
                    redact.Add(span);
                    return;
                }

                ReadOnlySpan<char> value = content.AsSpan(span.Start, span.End - span.Start);
                if (Allowlists.IsPlaceholderValue(value))
                {
                    return;
                }

                if (KnownPublicValues.Contains(_knownPublic, value))
                {
                    flags.Add(span with { Category = RedactionCategories.KnownPublic, Severity = Severity.Info, DetectorId = KnownPublicDetector, Redact = false, Probe = false });
                    return;
                }

                // A known-public probe span that is not known-public is neither redacted nor recorded.
                if (span.Probe)
                {
                    return;
                }

                redact.Add(span);
            }

            List<Span> merged = Merge(redact);
            foreach (Span flag in flags)
            {
                // Flags already added are in merged too, so a second detector flagging the same value
                // (an emulator key found by both the storage-key shape and AccountKey=) is recorded once.
                if (!merged.Exists(m => flag.Start < m.End && m.Start < flag.End))
                {
                    merged.Add(flag);
                }
            }

            merged.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            return merged;
        }

        /// <summary>Merges overlapping or adjacent spans: highest severity wins, ties go to the earlier detector.</summary>
        private static List<Span> Merge(List<Span> spans)
        {
            spans.Sort(static (a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Order.CompareTo(b.Order));
            var merged = new List<Span>(spans.Count);
            foreach (Span span in spans)
            {
                if (merged.Count > 0 && span.Start <= merged[^1].End)
                {
                    Span current = merged[^1];
                    Span winner = Wins(span, current) ? span : current;
                    merged[^1] = winner with { Start = current.Start, End = Math.Max(current.End, span.End) };
                }
                else
                {
                    merged.Add(span);
                }
            }

            return merged;
        }

        private static bool Wins(Span candidate, Span current) =>
            candidate.Severity > current.Severity || (candidate.Severity == current.Severity && candidate.Order < current.Order);

        // ---- steps 5 and 6: replace and record ----

        /// <summary>
        /// Replaces the redacting spans of one round (step 5) and records the placeholders it creates.
        /// Placeholders from earlier rounds are never inside a span, so their offsets only shift.
        /// </summary>
        private string Apply(string content, List<Span> spans, List<Created> created)
        {
            var builder = new StringBuilder(content.Length + (spans.Count * 32));
            var added = new List<Created>();
            var shifts = new List<(int OldEnd, int Delta)>();
            int cursor = 0;
            foreach (Span span in spans)
            {
                if (!span.Redact)
                {
                    continue;
                }

                builder.Append(content, cursor, span.Start - cursor);
                string id = _key.ComputeId(content.AsSpan(span.Start, span.End - span.Start));
                string placeholder = Placeholder.Format(span.Category, id);
                added.Add(new Created(builder.Length, placeholder.Length, span.Category, span.Severity, span.DetectorId, id));
                builder.Append(placeholder);
                shifts.Add((span.End, placeholder.Length - (span.End - span.Start)));
                cursor = span.End;
            }

            builder.Append(content, cursor, content.Length - cursor);

            for (int k = 0; k < created.Count; k++)
            {
                int start = created[k].Start;
                int delta = shifts.Where(s => s.OldEnd <= start).Sum(s => s.Delta);
                created[k] = created[k] with { Start = start + delta };
            }

            created.AddRange(added);
            return builder.ToString();
        }

        private void AddRecord(int line, int column, int width, string category, Severity severity, string detectorId, string id, bool redacted)
        {
            LineInfo info = _infos[line];
            Records.Add(new RedactionRecord(
                info.Path,
                info.Side,
                line + 1,
                column + 1,
                column + 1 + width,
                category,
                severity,
                detectorId,
                id,
                redacted,
                info.FileLine,
                info.Change));
        }
    }
}
