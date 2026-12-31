import { CommentLinesButton } from './Comments';
import { BookmarkLinesButton } from './Bookmarks';
import { createContext, memo, useCallback, useContext, useEffect, useMemo, useRef, useState, type KeyboardEvent, type MouseEvent, type ReactNode } from 'react';
import { postRanges, type RangesFailure } from '../lib/api';
import {
  applyOp,
  clickLine,
  countIn,
  countLines,
  extendTo,
  fileKey,
  fullyCovers,
  linesLabel,
  neighbour,
  normalise,
  parseRangeFiles,
  sameView,
  selSpan,
  type CodeFile,
  type Selection,
  type Side,
  type Span,
} from '../lib/ranges';
import type { StoryRef } from '../lib/types';

/* Lines marked Reviewed. They live on the server (never in this browser) and are independent of the hunk marks. */

export interface RangeError {
  message: string;
  command?: string;
}

/** What the person is told when a mark could not be saved. */
export function describeRangesFailure(f: RangesFailure): RangeError {
  switch (f.kind) {
    case 'bad-request':
      return { message: 'The server did not accept those lines. Reload the page and try again.' };
    case 'limit-reached':
      return { message: 'This review has reached its limit of marked line ranges. Unmark some ranges, then try again.' };
    case 'not-fetched':
      return f.command
        ? { message: 'This file is not in the local cache, so its lines cannot be marked yet. Run this in a terminal, then reload:', command: f.command }
        : { message: 'This file is not in the local cache, so its lines cannot be marked yet.' };
    case 'not-found':
      return { message: 'That file is not part of this review, so its lines cannot be marked.' };
    case 'forbidden':
      return { message: 'Access refused. Open the login URL that `prtool serve` printed in this browser, then reload.' };
    case 'server':
      return { message: `The server could not save the marks (${f.status}).` };
    case 'network':
      return { message: `Could not reach the server: ${f.message}` };
  }
}

interface PendingOp {
  id: number;
  op: 'mark' | 'unmark';
  from: number;
  to: number;
}

export interface RangesState {
  /** Reviewed spans of a file: what the server last said, with the marks still being saved applied on top (optimistic). */
  spansOf: (f: CodeFile) => readonly Span[];
  sel: Selection | null;
}

interface DragStart {
  file: CodeFile;
  scope: string;
  from: number;
}

export interface RangesActions {
  mark: (f: CodeFile, op: 'mark' | 'unmark', from: number, to: number) => Promise<RangeError | null>;
  setSel: (next: Selection | null) => void;
  getSel: () => Selection | null;
  drag: { current: DragStart | null };
}

const StateContext = createContext<RangesState | null>(null);
const ActionsContext = createContext<RangesActions | null>(null);

export interface RangesStore {
  state: RangesState;
  actions: RangesActions;
}

/** The marked ranges of a story: held by the review page (it derives hunk marks from them) and provided to the code views. */
export function useRangesStore(storyRef: StoryRef, initial: unknown, resetKey: string): RangesStore {
  const [server, setServer] = useState<ReadonlyMap<string, readonly Span[]>>(() => new Map(parseRangeFiles(initial).map((e) => [fileKey(e), normalise(e.ranges)] as const)));
  const [ops, setOps] = useState<ReadonlyMap<string, readonly PendingOp[]>>(() => new Map());
  const [sel, setSelState] = useState<Selection | null>(null);
  const selRef = useRef<Selection | null>(null);
  const chain = useRef(new Map<string, Promise<unknown>>());
  const counter = useRef(0);
  const drag = useRef<DragStart | null>(null);

  const setSel = useCallback((next: Selection | null) => {
    selRef.current = next;
    setSelState(next);
  }, []);
  const getSel = useCallback(() => selRef.current, []);

  // A selection belongs to the page it was made on.
  useEffect(() => setSel(null), [resetKey, setSel]);
  useEffect(() => {
    const up = () => {
      drag.current = null;
    };
    window.addEventListener('mouseup', up);
    return () => window.removeEventListener('mouseup', up);
  }, []);

  const mark = useCallback(
    (f: CodeFile, op: 'mark' | 'unmark', from: number, to: number): Promise<RangeError | null> => {
      const key = fileKey(f);
      const id = ++counter.current;
      setOps((m) => new Map(m).set(key, [...(m.get(key) ?? []), { id, op, from, to }]));
      // One request per file at a time, in the order they were made, so the answers cannot arrive out of order.
      const run = (chain.current.get(key) ?? Promise.resolve()).then(async (): Promise<RangeError | null> => {
        const r = await postRanges(storyRef, { ...f, op, from, to });
        if (r.ok) setServer((m) => new Map(m).set(fileKey(r.data), r.data.ranges).set(key, r.data.ranges));
        setOps((m) => {
          const next = new Map(m);
          const rest = (m.get(key) ?? []).filter((o) => o.id !== id);
          if (rest.length > 0) next.set(key, rest);
          else next.delete(key);
          return next;
        });
        return r.ok ? null : describeRangesFailure(r.error);
      });
      chain.current.set(key, run);
      return run;
    },
    [storyRef],
  );

  const state = useMemo<RangesState>(
    () => ({
      sel,
      spansOf: (f) => {
        const key = fileKey(f);
        const pending = ops.get(key);
        const base = server.get(key) ?? NONE;
        return pending ? pending.reduce<readonly Span[]>((s, o) => applyOp(s, o.op, o.from, o.to), base) : base;
      },
    }),
    [server, ops, sel],
  );
  const actions = useMemo<RangesActions>(() => ({ mark, setSel, getSel, drag }), [mark, setSel, getSel]);

  return useMemo(() => ({ state, actions }), [state, actions]);
}

export function RangesProvider({ store, children }: { store: RangesStore; children: ReactNode }) {
  return (
    <ActionsContext.Provider value={store.actions}>
      <StateContext.Provider value={store.state}>{children}</StateContext.Provider>
    </ActionsContext.Provider>
  );
}

const NONE: readonly Span[] = [];

/* ---------- selecting lines in a code view ---------- */

export interface LineSelectionApi {
  spans: readonly Span[];
  /** The selected run in this view, or null. */
  span: Span | null;
  /** The one line number in this view that is a tab stop (the others are reached with the arrow keys). */
  tabLine: number | null;
  onDown: (n: number, e: MouseEvent<HTMLElement>) => void;
  onEnter: (n: number) => void;
  onKey: (n: number, e: KeyboardEvent<HTMLElement>) => void;
}

const NO_API: LineSelectionApi = { spans: NONE, span: null, tabLine: null, onDown: () => undefined, onEnter: () => undefined, onKey: () => undefined };

/** The reviewed spans and the selection of one side of one file in one view, with stable handlers for its line-number cells. */
export function useLineSelection(file: CodeFile | null, scope: string, firstLine: number | null): LineSelectionApi {
  const state = useContext(StateContext);
  const actions = useContext(ActionsContext);
  const fileRef = useRef(file);
  fileRef.current = file;
  const scopeRef = useRef(scope);
  scopeRef.current = scope;

  const onDown = useCallback(
    (n: number, e: MouseEvent<HTMLElement>) => {
      const f = fileRef.current;
      if (!actions || !f || e.button !== 0) return;
      e.preventDefault();
      e.currentTarget.focus();
      const cur = actions.getSel();
      if (e.shiftKey) {
        actions.drag.current = null;
        actions.setSel(extendTo(cur, f, scopeRef.current, n));
      } else {
        actions.drag.current = { file: f, scope: scopeRef.current, from: n };
        actions.setSel(clickLine(cur, f, scopeRef.current, n));
      }
    },
    [actions],
  );
  const onEnter = useCallback(
    (n: number) => {
      const f = fileRef.current;
      const d = actions?.drag.current;
      if (!actions || !f || !d || d.scope !== scopeRef.current || fileKey(d.file) !== fileKey(f)) return;
      actions.setSel({ file: f, scope: scopeRef.current, anchor: d.from, head: n });
    },
    [actions],
  );
  const onKey = useCallback(
    (n: number, e: KeyboardEvent<HTMLElement>) => {
      const f = fileRef.current;
      if (!actions || !f) return;
      const cur = actions.getSel();
      const scope = scopeRef.current;
      switch (e.key) {
        case 'ArrowDown':
        case 'ArrowUp': {
          e.preventDefault();
          e.stopPropagation();
          const pre = e.currentTarget.closest('pre');
          const cells = pre ? Array.from(pre.querySelectorAll<HTMLElement>(`[data-side="${f.side}"][data-n]`)) : [];
          const next = neighbour(
            cells.map((c) => Number(c.dataset['n'])),
            n,
            e.key === 'ArrowDown' ? 1 : -1,
          );
          cells.find((c) => Number(c.dataset['n']) === next)?.focus();
          if (e.shiftKey) actions.setSel(extendTo(cur, f, scope, next, n));
          break;
        }
        case 'Enter':
        case ' ':
          e.preventDefault();
          e.stopPropagation();
          actions.setSel(e.shiftKey ? extendTo(cur, f, scope, n) : clickLine(cur, f, scope, n));
          break;
        case 'Escape':
          if (cur) {
            e.preventDefault();
            e.stopPropagation();
            actions.setSel(null);
          }
          break;
      }
    },
    [actions],
  );

  return useMemo(() => {
    if (!state || !actions || !file) return NO_API;
    const sel = state.sel && sameView(state.sel, file, scope) ? state.sel : null;
    return { spans: state.spansOf(file), span: sel ? selSpan(sel) : null, tabLine: sel ? sel.head : firstLine, onDown, onEnter, onKey };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [state, actions, file?.path, file?.side, file?.repo, file?.sha, scope, firstLine, onDown, onEnter, onKey]);
}

/** One line-number cell: a button that selects the line (click, shift+click, drag, or the keyboard) and shows when it is reviewed. */
export const LineNo = memo(function LineNo({
  n,
  side,
  reviewed,
  selected,
  tab,
  onDown,
  onEnter,
  onKey,
}: {
  n: number;
  side: Side;
  reviewed: boolean;
  selected: boolean;
  tab: boolean;
  onDown: (n: number, e: MouseEvent<HTMLElement>) => void;
  onEnter: (n: number) => void;
  onKey: (n: number, e: KeyboardEvent<HTMLElement>) => void;
}) {
  const name = `${side === 'base' ? 'Old line' : 'Line'} ${n}${reviewed ? ', reviewed' : ''}`;
  return (
    <span
      className={`gut gut-btn${reviewed ? ' gut-rv' : ''}${selected ? ' gut-sel' : ''}`}
      role="button"
      tabIndex={tab ? 0 : -1}
      aria-pressed={selected}
      aria-label={name}
      data-n={n}
      data-side={side}
      onMouseDown={(e) => onDown(n, e)}
      onMouseEnter={() => onEnter(n)}
      onKeyDown={(e) => onKey(n, e)}
    >
      {n}
    </span>
  );
});

/* ---------- the action bar ---------- */

function ErrorText({ error }: { error: RangeError }) {
  return (
    <p role="alert" className="range-err">
      {error.message}
      {error.command && (
        <>
          {' '}
          <code>{error.command}</code>
        </>
      )}
    </p>
  );
}

/** Shown under the code view that holds the selection: mark the selected lines Reviewed, or unmark them. */
export function RangeBar({ file, scope }: { file: CodeFile; scope: string }) {
  const state = useContext(StateContext);
  const actions = useContext(ActionsContext);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<RangeError | null>(null);
  const sel = state?.sel ?? null;
  useEffect(() => setError(null), [sel?.anchor, sel?.head]);
  if (!state || !actions || !sel || !sameView(sel, file, scope)) return null;
  const [from, to] = selSpan(sel);
  const spans = state.spansOf(file);
  const full = fullyCovers(spans, from, to);
  const some = countIn(spans, from, to) > 0;
  const label = linesLabel(from, to);
  const run = async (op: 'mark' | 'unmark') => {
    setBusy(true);
    setError(null);
    const failed = await actions.mark(file, op, from, to);
    setBusy(false);
    setError(failed);
  };
  return (
    <div
      className="range-bar"
      role="group"
      aria-label="Selected lines"
      aria-busy={busy}
      onKeyDown={(e) => {
        if (e.key === 'Escape') {
          e.stopPropagation();
          actions.setSel(null);
        }
      }}
    >
      <div className="range-bar-row">
        <span className="range-bar-text" role="status">
          {label.charAt(0).toUpperCase() + label.slice(1)} selected{some && !full ? ` (${countIn(spans, from, to)} already reviewed)` : full ? ' (reviewed)' : ''}
        </span>
        {!full && (
          <button type="button" className="primary" disabled={busy} onClick={() => void run('mark')}>
            Mark {label} reviewed
          </button>
        )}
        {some && (
          <button type="button" disabled={busy} onClick={() => void run('unmark')}>
            {full ? `Unmark ${label}` : 'Unmark'}
          </button>
        )}
        <BookmarkLinesButton file={file} from={from} to={to} />
        <CommentLinesButton file={file} from={from} to={to} />
        <button type="button" className="linkish" disabled={busy} onClick={() => actions.setSel(null)}>
          Clear selection
        </button>
      </div>
      {error && <ErrorText error={error} />}
    </div>
  );
}

/** "12 of 35 lines reviewed" for a whole file (or the part of it a view shows). */
export function RangesCount({ file, total }: { file: CodeFile | null; total: number }) {
  const state = useContext(StateContext);
  if (!state || !file || total <= 0) return null;
  const n = countLines(state.spansOf(file));
  return (
    <span className="badge rv-count" title="Lines marked Reviewed in this file. This is separate from the Reviewed mark of a hunk.">
      {n} of {total} lines reviewed
    </span>
  );
}

/** One click to mark (or unmark) the lines a rabbit-hole stop points at. */
export function StopRangeButton({ file, from, to }: { file: CodeFile; from: number; to: number }) {
  const state = useContext(StateContext);
  const actions = useContext(ActionsContext);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<RangeError | null>(null);
  const key = fileKey(file);
  useEffect(() => setError(null), [key, from, to]);
  if (!state || !actions) return null;
  const full = fullyCovers(state.spansOf(file), from, to);
  const onClick = async () => {
    setBusy(true);
    setError(null);
    const failed = await actions.mark(file, full ? 'unmark' : 'mark', from, to);
    setBusy(false);
    setError(failed);
  };
  return (
    <span className="stop-range">
      <button type="button" className="range-btn" disabled={busy} title={`${full ? 'Unmark' : 'Mark'} ${linesLabel(from, to)} of this stop as reviewed`} onClick={() => void onClick()}>
        {full ? 'Unmark this range' : 'Mark this range reviewed'}
      </button>
      {error && <ErrorText error={error} />}
    </span>
  );
}
