import { Fragment, memo, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { cachedHighlight, highlightUnit } from '../lib/highlight';
import { canHighlight, parseHunk } from '../lib/hunk';
import { parseDiff } from '../lib/diff';
import { languageForUnit } from '../lib/language';
import { plainLine, segmentClass, segmentVars, type TokenLine } from '../lib/tokens';
import type { Unit } from '../lib/types';
import { BannerContext, HighlightContext } from './context';
import { StopBanner } from './StopBanner';
import { isMarkdownPath } from '../lib/md/build';
import { MdHunk } from './MarkdownView';
import { Expandable, useWholeDoc, type ViewText } from './Expand';
import { LineNo, RangeBar, useLineSelection } from './Ranges';
import { BmCell, useBookmarkLookup } from './Bookmarks';
import { MarkerCell, MarkersContext } from './Markers';
import { CmCell, LineRows, useComments, type LineAnchor } from './Comments';
import { markersAt, viewKey } from '../lib/markers';
import { covers, type CodeFile } from '../lib/ranges';
import { spanOf } from '../lib/expand';

const NO_ANCHOR: LineAnchor = { paths: [], rightPath: null, leftPath: null, right: null, left: null, canAdd: false, textOf: () => undefined };

function bothSides<T>(a: readonly T[] | undefined, b: readonly T[] | undefined): readonly T[] | undefined {
  return a && b ? [...a, ...b] : (a ?? b);
}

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

function isMarked(l: { kind: string; oldNo: number | null; newNo: number | null }, hl: { side: string; from: number; to: number }): boolean {
  const n = hl.side === 'base' ? (l.kind === 'add' ? null : l.oldNo) : l.kind === 'del' ? null : l.newNo;
  return n !== null && n >= hl.from && n <= hl.to;
}

const Hunk = memo(function Hunk({ unit, scope, view }: { unit: Unit; scope: string; view?: ViewText | undefined }) {
  // `view` is the hunk with revealed context lines added; everything else about the unit stays as it is.
  const text = view?.text ?? unit.text;
  const hlKey = view?.key ?? unit.id;
  const lines = useMemo(() => parseHunk(text), [text]);
  const hlAll = useContext(HighlightContext);
  const hl = hlAll && hlAll.unitId === unit.id ? hlAll : null;
  const bannerAll = useContext(BannerContext);
  const wantBanner = hl && bannerAll && bannerAll.unitId === unit.id ? bannerAll : null;
  // The same hunk can sit in several cards (one per change that uses it): only the first one carries the note.
  const [firstCard, setFirstCard] = useState(false);
  // Which lines are marked, and where the marked range starts and ends.
  const marks = useMemo(() => {
    const m = lines.map((l) => (hl ? isMarked(l, hl) : false));
    return { m, first: m.indexOf(true), last: m.lastIndexOf(true) };
  }, [lines, hl]);
  // Lines can be marked Reviewed on either side: the new file (head) for context and added lines, the old file (base) for context and removed ones.
  const headFile = useMemo<CodeFile>(() => ({ path: unit.newPath ?? unit.path, side: 'head', repo: null, sha: null }), [unit.newPath, unit.path]);
  const baseFile = useMemo<CodeFile>(() => ({ path: unit.oldPath ?? unit.path, side: 'base', repo: null, sha: null }), [unit.oldPath, unit.path]);
  const firstHead = useMemo(() => lines.find((l) => l.newNo !== null)?.newNo ?? null, [lines]);
  const firstBase = useMemo(() => lines.find((l) => l.oldNo !== null)?.oldNo ?? null, [lines]);
  const bmAt = useBookmarkLookup();
  const cm = useComments();
  const base = useMemo(() => spanOf(unit.text), [unit.text]);
  const anchors = useMemo(() => {
    if (!cm) return null;
    const headText = new Map<number, string>();
    const baseText = new Map<number, string>();
    for (const l of lines) {
      if (l.newNo !== null) headText.set(l.newNo, l.code);
      if (l.oldNo !== null) baseText.set(l.oldNo, l.code);
    }
    const paths = [unit.newPath ?? unit.path, unit.oldPath].filter((x): x is string => !!x);
    const textOf = (side: 'LEFT' | 'RIGHT', n: number) => (side === 'RIGHT' ? headText : baseText).get(n);
    return lines.map((l): LineAnchor | null => {
      if (l.kind === 'hunk' || l.kind === 'noeol') return null;
      const rightOk = l.newNo !== null && !!base && l.newNo >= base.newStart && l.newNo < base.newEnd;
      const leftOk = l.oldNo !== null && !!base && l.oldNo >= base.oldStart && l.oldNo < base.oldEnd;
      return { paths, rightPath: unit.newPath ?? unit.path, leftPath: unit.oldPath ?? unit.path, right: l.newNo, left: l.oldNo, canAdd: l.newNo !== null ? rightOk : leftOk, textOf };
    });
  }, [cm, lines, base, unit.newPath, unit.oldPath, unit.path]);
  const headSel = useLineSelection(headFile, scope, firstHead);
  const baseSel = useLineSelection(baseFile, scope, firstBase);
  const counts = useMemo(() => {
    const total = (pick: (l: (typeof lines)[number]) => number | null) => lines.reduce((n, l) => n + (pick(l) !== null ? 1 : 0), 0);
    const done = (spans: typeof headSel.spans, pick: (l: (typeof lines)[number]) => number | null) => lines.reduce((n, l) => n + (pick(l) !== null && covers(spans, pick(l) as number) ? 1 : 0), 0);
    return {
      head: [done(headSel.spans, (l) => l.newNo), total((l) => l.newNo)] as const,
      base: [done(baseSel.spans, (l) => l.oldNo), total((l) => l.oldNo)] as const,
    };
  }, [lines, headSel.spans, baseSel.spans]);
  const mk = useContext(MarkersContext);
  const headKey = useMemo(() => viewKey('head', null, null, headFile.path), [headFile.path]);
  const baseKey = useMemo(() => viewKey('base', null, null, baseFile.path), [baseFile.path]);
  const language = useMemo(() => (canHighlight(lines) ? languageForUnit(unit) : null), [lines, unit]);
  const [tokens, setTokens] = useState<(TokenLine | null)[] | null | undefined>(() => (language ? cachedHighlight(hlKey, text, language) : null));

  useLayoutEffect(() => {
    const card = ref.current?.closest('[data-card]');
    setFirstCard(!!wantBanner && !!card && document.querySelector(`[data-card][data-unit="${CSS.escape(unit.id)}"]`) === card);
  }, [wantBanner, unit.id]);
  const banner = firstCard ? wantBanner : null;

  // Plain text first, so expanding is instant. The highlighted version replaces it when its grammar is loaded:
  // cards near the viewport are tokenised first, the rest in idle time.
  const ref = useRef<HTMLPreElement>(null);
  useEffect(() => {
    if (!language) return;
    const cached = cachedHighlight(hlKey, text, language);
    if (cached !== undefined) {
      setTokens(cached);
      return;
    }
    let live = true;
    const request = (high: boolean) =>
      void highlightUnit(hlKey, text, language, high).then((t) => {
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
  }, [language, hlKey, text]);

  const inSel = (sel: { span: readonly [number, number] | null }, n: number | null) => sel.span !== null && n !== null && n >= sel.span[0] && n <= sel.span[1];
  return (
    <>
      {(counts.head[0] > 0 || counts.base[0] > 0) && (
        <p className="rv-count-line" title="Lines marked Reviewed in this hunk. This is separate from the Reviewed mark of the hunk.">
          {counts.head[0] > 0 && <span className="badge rv-count">{counts.head[0]} of {counts.head[1]} new-side lines reviewed</span>}{' '}
          {counts.base[0] > 0 && <span className="badge rv-count">{counts.base[0]} of {counts.base[1]} old-side lines reviewed</span>}
        </p>
      )}
      <pre ref={ref} className="diff" tabIndex={0} aria-label="Diff" data-highlighted={tokens ? 'true' : 'false'}>
        {lines.map((l, i) => {
          const selected = inSel(headSel, l.newNo) || inSel(baseSel, l.oldNo);
          return (
            <Fragment key={i}>
              {banner && i === marks.first && <StopBanner info={banner} />}
              <span className={`l l-${l.kind}${marks.m[i] ? ` l-hl${i === marks.first ? ' l-hl-s' : ''}${i === marks.last ? ' l-hl-e' : ''}` : ''}${selected ? ' l-sel' : ''}`}>
                <MarkerCell stops={mk && mk.show ? (markersAt(mk.index, headKey, l.newNo) ?? markersAt(mk.index, baseKey, l.oldNo)) : undefined} />
                <CmCell a={anchors?.[i] ?? NO_ANCHOR} />
                <BmCell marks={bothSides(bmAt(headFile, l.newNo), bmAt(baseFile, l.oldNo))} />
                {l.oldNo !== null ? (
                  <LineNo n={l.oldNo} side="base" reviewed={covers(baseSel.spans, l.oldNo)} selected={inSel(baseSel, l.oldNo)} tab={baseSel.tabLine === l.oldNo} onDown={baseSel.onDown} onEnter={baseSel.onEnter} onKey={baseSel.onKey} />
                ) : (
                  <span className="gut" aria-hidden="true" />
                )}
                {l.newNo !== null ? (
                  <LineNo n={l.newNo} side="head" reviewed={covers(headSel.spans, l.newNo)} selected={inSel(headSel, l.newNo)} tab={headSel.tabLine === l.newNo} onDown={headSel.onDown} onEnter={headSel.onEnter} onKey={headSel.onKey} />
                ) : (
                  <span className="gut" aria-hidden="true" />
                )}
                <span className="mk" aria-hidden="true">{l.marker}</span>
                <Code tokens={tokens?.[i]} code={l.code} />
              </span>
              {anchors?.[i] && <LineRows a={anchors[i]!} />}
            </Fragment>
          );
        })}
      </pre>
      <RangeBar file={headSel.span ? headFile : baseFile} scope={scope} />
    </>
  );
});

/** `scope` names the card, so a hunk that sits in two cards keeps one selection per card. */
export function DiffView({ unit, scope }: { unit: Unit; scope: string }) {
  const doc = useWholeDoc(unit);
  if (unit.unit !== 'hunk') return <HeaderText text={unit.text} />;
  if (doc) return <>{doc}</>;
  const raw = (
    <Expandable unit={unit}>{(view) => <Hunk unit={unit} scope={scope} view={view} />}</Expandable>
  );
  // In a markdown file the rendered view (the default) is of the change itself; the expanders belong to the raw lines.
  return isMarkdownPath(unit.newPath ?? unit.oldPath ?? unit.path) ? <MdHunk unit={unit} raw={raw} /> : raw;
}
