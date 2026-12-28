import { memo, useEffect, useMemo, useRef, useState } from 'react';
import { cachedHighlight, highlightUnit } from '../lib/highlight';
import { canHighlight, parseHunk } from '../lib/hunk';
import { parseDiff } from '../lib/diff';
import { languageForUnit } from '../lib/language';
import { plainLine, segmentClass, segmentVars, type TokenLine } from '../lib/tokens';
import type { Unit } from '../lib/types';

export function Code({ tokens, code }: { tokens: TokenLine | null | undefined; code: string }) {
  const segs = tokens ?? plainLine(code);
  return (
    <span className="code">
      {segs.map((s, i) => {
        const cls = segmentClass(s);
        return cls ? (
          <span key={i} className={cls} style={segmentVars(s)}>
            {s.text}
          </span>
        ) : (
          s.text
        );
      })}
    </span>
  );
}

/** Whole-file units: the header text only, uncoloured. */
function HeaderText({ text }: { text: string }) {
  const lines = useMemo(() => parseDiff(text, false), [text]);
  return (
    <pre className="diff" tabIndex={0} aria-label="Diff">
      {lines.map((l, i) => (
        <span key={i} className="l l-meta">
          <span className="code">{l.text}</span>
        </span>
      ))}
    </pre>
  );
}

const Hunk = memo(function Hunk({ unit }: { unit: Unit }) {
  const lines = useMemo(() => parseHunk(unit.text), [unit.text]);
  const language = useMemo(() => (canHighlight(lines) ? languageForUnit(unit) : null), [lines, unit]);
  const [tokens, setTokens] = useState<(TokenLine | null)[] | null | undefined>(() => (language ? cachedHighlight(unit.id, unit.text, language) : null));

  // Plain text first, so expanding is instant. The highlighted version replaces it when its grammar is loaded:
  // cards near the viewport are tokenised first, the rest in idle time.
  const ref = useRef<HTMLPreElement>(null);
  useEffect(() => {
    if (!language) return;
    const cached = cachedHighlight(unit.id, unit.text, language);
    if (cached !== undefined) {
      setTokens(cached);
      return;
    }
    let live = true;
    const request = (high: boolean) =>
      void highlightUnit(unit.id, unit.text, language, high).then((t) => {
        if (live) setTokens(t);
      });
    request(false);
    const el = ref.current;
    let io: IntersectionObserver | null = null;
    if (el && typeof IntersectionObserver !== 'undefined') {
      io = new IntersectionObserver(
        (entries) => {
          if (entries.some((e) => e.isIntersecting)) {
            request(true);
            io?.disconnect();
          }
        },
        { rootMargin: '1200px 0px' },
      );
      io.observe(el);
    }
    return () => {
      live = false;
      io?.disconnect();
    };
  }, [language, unit.id, unit.text]);

  return (
    <pre ref={ref} className="diff" tabIndex={0} aria-label="Diff" data-highlighted={tokens ? 'true' : 'false'}>
      {lines.map((l, i) => (
        <span key={i} className={`l l-${l.kind}`}>
          <span className="gut" aria-hidden="true">{l.oldNo ?? ''}</span>
          <span className="gut" aria-hidden="true">{l.newNo ?? ''}</span>
          <span className="mk" aria-hidden="true">{l.marker}</span>
          <Code tokens={tokens?.[i]} code={l.code} />
        </span>
      ))}
    </pre>
  );
});

export function DiffView({ unit }: { unit: Unit }) {
  return unit.unit === 'hunk' ? <Hunk unit={unit} /> : <HeaderText text={unit.text} />;
}
