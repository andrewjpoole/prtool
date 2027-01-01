import { Fragment, memo, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { fetchFile, type FileData, type FileResult } from '../lib/api';
import { tokenizeLines } from '../lib/filelines';
import { loadTokenizer } from '../lib/highlight';
import { languageFor } from '../lib/language';
import type { FileTarget } from '../lib/route';
import type { TokenLine } from '../lib/tokens';
import type { StoryRef } from '../lib/types';
import { BannerContext, ExpandContext } from './context';
import { Code } from './DiffView';
import { MdBar, MdDoc, renderable, useMdPrefs } from './MarkdownView';
import { isMarkdownPath } from '../lib/md/build';
import { BmCell, useBookmarkLookup } from './Bookmarks';
import { CmCell, LineRows, useComments, type LineAnchor } from './Comments';
import { MarkerCell, MarkersContext } from './Markers';
import { markersAt, viewKeyOfFile, type MarkerStop } from '../lib/markers';
import type { Bookmark } from '../lib/bookmarks';
import { LineNo, RangeBar, useLineSelection, type LineSelectionApi } from './Ranges';
import { covers, type CodeFile, type Side } from '../lib/ranges';
import { StopBanner } from './StopBanner';

const PAGE = 5000;
const MAX_PAGES = 20;

type State = { s: 'loading' } | { s: 'done'; result: FileResult };

interface Props {
  storyRef: StoryRef;
  target: Pick<FileTarget, 'path' | 'side' | 'repo' | 'sha'>;
  /** Lines to mark (inclusive). */
  highlight: { from: number; to: number } | null;
  /** Scroll the first highlighted line to the middle of the screen once it is shown (the whole-file view). */
  scrollToHighlight?: boolean;
  /** Called when the file turns out to be shorter or longer than thought. */
  onLoaded?: (file: FileData) => void;
}

/** The command to fetch a file is shown as text, with a copy button. It is never run from here. */
function NotFetched({ command, path }: { command: string; path: string }) {
  const [copied, setCopied] = useState<'no' | 'yes' | 'failed'>('no');
  const copy = () => {
    const write = navigator.clipboard?.writeText(command);
    if (!write) return setCopied('failed');
    write.then(
      () => setCopied('yes'),
      () => setCopied('failed'),
    );
  };
  return (
    <div className="notice not-fetched" role="status">
      <h4>This file has not been fetched</h4>
      <p>
        <code>{path}</code> is not in the local snapshot. The viewer never fetches anything. Run this in a terminal, then reload:
      </p>
      <pre className="cmd" tabIndex={0} aria-label="Fetch command">
        <code>{command}</code>
      </pre>
      <button type="button" onClick={copy}>
        Copy command
      </button>{' '}
      <span className="muted" aria-live="polite">
        {copied === 'yes' ? 'Copied.' : copied === 'failed' ? 'Could not copy; select the command and copy it.' : ''}
      </span>
    </div>
  );
}

/** One line of a whole-file view. Memoised: marking or selecting lines re-renders only the lines whose state changed. */
const SnippetLine = memo(function SnippetLine({
  n,
  text,
  tokens,
  cls,
  side,
  stops,
  marks,
  reviewed,
  selected,
  tab,
  onDown,
  onEnter,
  onKey,
  anchor,
}: {
  anchor?: LineAnchor | undefined;
  n: number;
  text: string;
  tokens: TokenLine | null | undefined;
  cls: string;
  side: Side;
  stops?: readonly MarkerStop[] | undefined;
  marks?: readonly Bookmark[] | undefined;
  reviewed: boolean;
  selected: boolean;
  tab: boolean;
  onDown: LineSelectionApi['onDown'];
  onEnter: LineSelectionApi['onEnter'];
  onKey: LineSelectionApi['onKey'];
}) {
  return (
    <>
    <span className={`l${cls}${selected ? ' l-sel' : ''}`} data-line={n}>
      <MarkerCell stops={stops} />
      {anchor && <CmCell a={anchor} />}
      <BmCell marks={marks} />
      <LineNo n={n} side={side} reviewed={reviewed} selected={selected} tab={tab} onDown={onDown} onEnter={onEnter} onKey={onKey} />
      <span className="mk" aria-hidden="true"></span>
      <Code tokens={tokens} code={text} />
    </span>
    {anchor && <LineRows a={anchor} />}
    </>
  );
});

export function CodeSnippet({ storyRef, target, highlight, scrollToHighlight, onLoaded }: Props) {
  const [state, setState] = useState<State>({ s: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const [tokens, setTokens] = useState<TokenLine[] | null>(null);
  const loadedRef = useRef(onLoaded);
  loadedRef.current = onLoaded;
  const retry = useCallback(() => setAttempt((n) => n + 1), []);

  const { owner, repo, number, file } = storyRef;
  const { path, side, repo: srcRepo, sha: srcSha } = target;

  // The whole file: the server answers up to PAGE lines at a time; the next window is fetched until the file is complete.
  useEffect(() => {
    const abort = new AbortController();
    setState({ s: 'loading' });
    setTokens(null);
    const t = { path, side, ...(srcRepo !== undefined && srcSha !== undefined ? { repo: srcRepo, sha: srcSha } : {}) };
    const ref = { owner, repo, number, file };
    void (async () => {
      let merged = null as FileData | null;
      for (let page = 0; page < MAX_PAGES; page++) {
        const next = merged ? merged.to + 1 : 1;
        const r = await fetchFile(ref, t, page === 0 ? null : { from: next, to: next + PAGE - 1 }, abort.signal);
        if (r.kind !== 'ok') return setState({ s: 'done', result: r });
        merged = merged ? { ...merged, to: r.file.to, truncated: r.file.truncated, lines: merged.lines.concat(r.file.lines) } : r.file;
        if (!r.file.truncated) break;
      }
      if (merged) {
        setState({ s: 'done', result: { kind: 'ok', file: merged } });
        loadedRef.current?.(merged);
      }
    })().catch(() => undefined);
    return () => abort.abort();
  }, [owner, repo, number, file, path, side, srcRepo, srcSha, attempt]);

  const data = state.s === 'done' && state.result.kind === 'ok' ? state.result.file : null;

  // The inline note banner needs code to sit in; when there is none, the note goes back under the header.
  const bannerAll = useContext(BannerContext);
  const banner = bannerAll && bannerAll.unitId === null && highlight ? bannerAll : null;
  const failed = state.s === 'done' && state.result.kind !== 'ok';
  // The file's identity for range marks is the one the server reports with the lines.
  const rangeFile = useMemo<CodeFile | null>(() => (data && (data.side === 'head' || data.side === 'base') ? { path: data.path, side: data.side, repo: data.repo, sha: data.sha } : null), [data]);
  const md = useMdPrefs();
  const mk = useContext(MarkersContext);
  const bmAt = useBookmarkLookup();
  const markKey = mk && rangeFile ? viewKeyOfFile(rangeFile, mk.prRepo) : null;
  const sel = useLineSelection(rangeFile, 'file', highlight?.from ?? data?.lines[0]?.n ?? null);
  // Conversations and the "+" on the PR's own files (a comment can only go on a line that is in the diff).
  const cm = useComments();
  const info = useContext(ExpandContext);
  const anchors = useMemo(() => {
    if (!cm || !info || !data || !rangeFile) return null;
    const foreign = !!rangeFile.repo && rangeFile.repo.toLowerCase() !== `${info.storyRef.owner}/${info.storyRef.repo}`.toLowerCase();
    const texts = new Map(data.lines.map((l) => [l.n, l.text] as const));
    const gh = rangeFile.side === 'head' ? 'RIGHT' : 'LEFT';
    const textOf = (s: 'LEFT' | 'RIGHT', n: number) => (s === gh ? texts.get(n) : undefined);
    return (n: number): LineAnchor => ({ paths: foreign ? [] : [rangeFile.path], rightPath: gh === 'RIGHT' ? rangeFile.path : null, leftPath: gh === 'LEFT' ? rangeFile.path : null, right: gh === 'RIGHT' ? n : null, left: gh === 'LEFT' ? n : null, textOf });
  }, [cm, info, data, rangeFile]);
  // Threads of the PR's own file, under the rendered blocks they belong to.
  const mdComments = useMemo(() => {
    if (!cm || !info || !rangeFile) return undefined;
    const foreign = !!rangeFile.repo && rangeFile.repo.toLowerCase() !== `${info.storyRef.owner}/${info.storyRef.repo}`.toLowerCase();
    return foreign ? undefined : { paths: [rangeFile.path], side: rangeFile.side === 'head' ? ('RIGHT' as const) : ('LEFT' as const) };
  }, [cm, info, rangeFile]);
  const unavailable = banner?.unavailable;
  useEffect(() => {
    if (failed) unavailable?.();
  }, [failed, unavailable]);

  // Plain text first; the highlighted version replaces it when its grammar is loaded.
  useEffect(() => {
    if (!data) return;
    const language = languageFor(data.path);
    if (!language) return;
    let live = true;
    const texts = data.lines.map((l) => l.text);
    loadTokenizer(language).then(
      (tokenize) => {
        if (live) setTokens(tokenizeLines(texts, language, tokenize));
      },
      () => undefined,
    );
    return () => {
      live = false;
    };
  }, [data]);

  const preRef = useRef<HTMLPreElement>(null);
  useEffect(() => {
    if (!data || !scrollToHighlight || !highlight) return;
    const el = preRef.current?.querySelector('.stop-banner, .l-hl');
    if (!el) return;
    // The marked lines go to the top of the visible area, below the sticky headers (the lines carry a scroll margin).
    el.scrollIntoView({ block: 'start' });
    const again = requestAnimationFrame(() => el.scrollIntoView({ block: 'start' }));
    return () => cancelAnimationFrame(again);
  }, [data, scrollToHighlight, highlight]);

  const marked = useMemo(() => (highlight ? (n: number) => n >= highlight.from && n <= highlight.to : () => false), [highlight]);
  const edge = (n: number) => (highlight && n === highlight.from ? ' l-hl-s' : '') + (highlight && n === highlight.to ? ' l-hl-e' : '');

  if (state.s === 'loading') return <p role="status" className="muted">Loading code…</p>;
  const r = state.result;
  if (r.kind === 'not-fetched') return <NotFetched command={r.command} path={path} />;
  if (r.kind === 'error') {
    return (
      <div role="alert" className="notice notice-error">
        <p>{r.message}</p>
        <button type="button" onClick={retry}>
          Retry
        </button>
      </div>
    );
  }
  const f = r.file;
  const above = f.lines.length > 0 ? (f.lines[0]?.n ?? 1) - 1 : 0;
  const lastShown = f.lines.length > 0 ? (f.lines[f.lines.length - 1]?.n ?? 0) : 0;
  const below = f.totalLines - lastShown;
  // Markdown: rendered by default. A link to lines (a rabbit-hole stop) stays raw, so its marked lines work.
  const isMd = isMarkdownPath(f.path);
  const text = isMd && md.view === 'rendered' && !highlight ? f.lines.map((l) => l.text).join('\n') : '';
  if (isMd && md.view === 'rendered' && !highlight && !f.truncated && f.lines.length > 0 && renderable(text, f.lines.length)) {
    return (
      <div className="snippet">
        <MdBar diff={false} />
        <MdDoc text={text} firstLine={f.lines[0]?.n ?? 1} comments={mdComments} />
      </div>
    );
  }
  return (
    <div className="snippet">
      {isMd && <MdBar diff={false} note={highlight ? 'Showing raw: this link points at lines.' : md.view === 'rendered' ? 'Too large to render: showing raw.' : undefined} />}
      {f.lines.length === 0 ? (
        <p className="muted">This file is empty.</p>
      ) : (
        <pre ref={preRef} className="diff snippet-code" tabIndex={0} aria-label={`Code from ${f.path}`} data-highlighted={tokens ? 'true' : 'false'}>
          {above > 0 && <span className="l l-meta"><span className="code">… {above} {above === 1 ? 'line' : 'lines'} above</span></span>}
          {f.lines.map((l, i) => (
            <Fragment key={l.n}>
              {banner && highlight && l.n === highlight.from && <StopBanner info={banner} />}
              <SnippetLine
                n={l.n}
                text={l.text}
                tokens={tokens?.[i]}
                cls={marked(l.n) ? ` l-hl${edge(l.n)}` : ''}
                side={rangeFile?.side ?? 'head'}
                stops={mk && mk.show && markKey ? markersAt(mk.index, markKey, l.n) : undefined}
                marks={bmAt(rangeFile, l.n)}
                reviewed={covers(sel.spans, l.n)}
                selected={sel.span !== null && l.n >= sel.span[0] && l.n <= sel.span[1]}
                tab={sel.tabLine === l.n}
                onDown={sel.onDown}
                onEnter={sel.onEnter}
                onKey={sel.onKey}
                anchor={anchors?.(l.n)}
              />
            </Fragment>
          ))}
          {below > 0 && <span className="l l-meta"><span className="code">… {below} more {below === 1 ? 'line' : 'lines'} below{f.truncated ? ' (cut off at the display limit)' : ''}</span></span>}
        </pre>
      )}
      {rangeFile && <RangeBar file={rangeFile} scope="file" />}
    </div>
  );
}
