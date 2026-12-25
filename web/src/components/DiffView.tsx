import { memo, useEffect, useMemo, useState } from 'react';
import { cachedHighlight, highlightUnit } from '../lib/highlight';
import { canHighlight, parseHunk } from '../lib/hunk';
import { parseDiff } from '../lib/diff';
import { languageForUnit } from '../lib/language';
import { plainLine, type TokenLine } from '../lib/tokens';
import type { Unit } from '../lib/types';

function Code({ tokens, code }: { tokens: TokenLine | null | undefined; code: string }) {
  const segs = tokens ?? plainLine(code);
  return (
    <span className="code">
      {segs.map((s, i) => (s.cls ? <span key={i} className={s.cls}>{s.text}</span> : s.text))}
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

  // Plain text first, so expanding is instant; the highlighted version replaces it when its grammar is loaded.
  useEffect(() => {
    if (!language) return;
    const cached = cachedHighlight(unit.id, unit.text, language);
    if (cached !== undefined) {
      setTokens(cached);
      return;
    }
    let live = true;
    void highlightUnit(unit.id, unit.text, language).then((t) => {
      if (live) setTokens(t);
    });
    return () => {
      live = false;
    };
  }, [language, unit.id, unit.text]);

  return (
    <pre className="diff" tabIndex={0} aria-label="Diff" data-highlighted={tokens ? 'true' : 'false'}>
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
