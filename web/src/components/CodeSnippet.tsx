import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { fetchFile, type FileData, type FileResult } from '../lib/api';
import { tokenizeLines } from '../lib/filelines';
import { loadTokenizer } from '../lib/highlight';
import { languageFor } from '../lib/language';
import type { FileTarget } from '../lib/route';
import type { TokenLine } from '../lib/tokens';
import type { StoryRef } from '../lib/types';
import { Code } from './DiffView';

type State = { s: 'loading' } | { s: 'done'; result: FileResult };

interface Props {
  storyRef: StoryRef;
  target: Pick<FileTarget, 'path' | 'side' | 'repo' | 'sha'>;
  /** The lines to fetch; null is the whole file. */
  window: { from: number; to: number } | null;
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

export function CodeSnippet({ storyRef, target, window: win, highlight, scrollToHighlight, onLoaded }: Props) {
  const [state, setState] = useState<State>({ s: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const [tokens, setTokens] = useState<TokenLine[] | null>(null);
  const loadedRef = useRef(onLoaded);
  loadedRef.current = onLoaded;
  const retry = useCallback(() => setAttempt((n) => n + 1), []);

  const { owner, repo, number, file } = storyRef;
  const { path, side, repo: srcRepo, sha: srcSha } = target;
  const from = win?.from;
  const to = win?.to;

  useEffect(() => {
    const abort = new AbortController();
    setState({ s: 'loading' });
    setTokens(null);
    const t = { path, side, ...(srcRepo !== undefined && srcSha !== undefined ? { repo: srcRepo, sha: srcSha } : {}) };
    fetchFile({ owner, repo, number, file }, t, from !== undefined && to !== undefined ? { from, to } : null, abort.signal).then(
      (result) => {
        setState({ s: 'done', result });
        if (result.kind === 'ok') loadedRef.current?.(result.file);
      },
      () => undefined,
    );
    return () => abort.abort();
  }, [owner, repo, number, file, path, side, srcRepo, srcSha, from, to, attempt]);

  const data = state.s === 'done' && state.result.kind === 'ok' ? state.result.file : null;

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
    const el = preRef.current?.querySelector('.l-hl');
    if (el) el.scrollIntoView({ block: 'center' });
  }, [data, scrollToHighlight, highlight]);

  const marked = useMemo(() => (highlight ? (n: number) => n >= highlight.from && n <= highlight.to : () => false), [highlight]);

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
  return (
    <div className="snippet">
      {f.lines.length === 0 ? (
        <p className="muted">This file is empty.</p>
      ) : (
        <pre ref={preRef} className="diff snippet-code" tabIndex={0} aria-label={`Code from ${f.path}`} data-highlighted={tokens ? 'true' : 'false'}>
          {above > 0 && <span className="l l-meta"><span className="code">… {above} {above === 1 ? 'line' : 'lines'} above</span></span>}
          {f.lines.map((l, i) => (
            <span key={l.n} className={`l${marked(l.n) ? ' l-hl' : ''}`} data-line={l.n}>
              <span className="gut" aria-hidden="true">{l.n}</span>
              <span className="mk" aria-hidden="true">{marked(l.n) ? '▸' : ''}</span>
              <Code tokens={tokens?.[i]} code={l.text} />
            </span>
          ))}
          {below > 0 && <span className="l l-meta"><span className="code">… {below} more {below === 1 ? 'line' : 'lines'} below{f.truncated ? ' (cut off at the display limit)' : ''}</span></span>}
        </pre>
      )}
    </div>
  );
}
