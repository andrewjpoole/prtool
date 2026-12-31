import { createContext, memo, useCallback, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { describeBookmarkError, fetchAllBookmarks, postBookmarks } from '../lib/api';
import {
  addBody, bookmarkOf, defaultLabel, findExact, indexBookmarks, linesLabel, MAX_BOOKMARKS, MAX_LABEL, MAX_NOTE, parseAll, parseBookmarks, rangeText, storyLinkOf, withAdded, withPatched, withReplaced, withoutId,
  type BmFile, type Bookmark, type PrBookmarks,
} from '../lib/bookmarks';
import { navigate } from '../lib/nav';
import type { StoryRef } from '../lib/types';
import { BookmarkIcon } from './Icons';

interface Api {
  list: readonly Bookmark[];
  at: (f: BmFile, n: number) => readonly Bookmark[] | undefined;
  /** Bookmark these lines (or open the editor of the bookmark already there). */
  toggle: (f: BmFile & { side: 'head' | 'base' }, from: number, to: number, anchor: HTMLElement) => void;
  edit: (id: string, anchor: HTMLElement) => void;
  remove: (id: string) => void;
  storyRef: StoryRef;
  /** Go to a bookmark in the story view: scroll to its lines in place (or open its file). */
  go: (b: Bookmark) => void;
}

const Ctx = createContext<Api | null>(null);

export function useBookmarks(): Api | null {
  return useContext(Ctx);
}

let tmpCounter = 0;

/** This reader's bookmarks of the PR. Changes show at once and are put back if the server refuses them. */
export function BookmarksProvider({ storyRef, initial, onJump, children }: { storyRef: StoryRef; initial: unknown; onJump?: (b: Bookmark) => void; children: ReactNode }) {
  const [list, setList] = useState<Bookmark[]>(() => parseBookmarks(initial));
  const listRef = useRef(list);
  listRef.current = list;
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<{ id: string; anchor: HTMLElement } | null>(null);
  const editingRef = useRef(editing);
  editingRef.current = editing;

  const toggle = useCallback<Api['toggle']>(
    (f, from, to, anchor) => {
      const have = findExact(listRef.current, f, from, to);
      if (have) return setEditing({ id: have.id, anchor });
      if (listRef.current.length >= MAX_BOOKMARKS) return setError(describeBookmarkError({ kind: 'server', status: 409, message: '' }));
      const tmp: Bookmark = { id: `tmp-${++tmpCounter}`, path: f.path, side: f.side, repo: f.repo, sha: f.sha, from, to, label: defaultLabel(f.path, from, to), story: storyRef.file, createdAt: '' };
      setList((l) => withAdded(l, tmp));
      setEditing({ id: tmp.id, anchor });
      setError(null);
      void postBookmarks(storyRef, addBody(f, from, to, tmp.label, storyRef.file)).then((r) => {
        const real = r.ok ? bookmarkOf(r.data) : null;
        if (real) {
          setList((l) => withReplaced(l, tmp.id, real));
          setEditing((e) => (e && e.id === tmp.id ? { ...e, id: real.id } : e));
          return;
        }
        setList((l) => withoutId(l, tmp.id));
        setEditing((e) => (e && e.id === tmp.id ? null : e));
        setError(r.ok ? 'The bookmark could not be saved. Try again.' : describeBookmarkError(r.error));
      });
    },
    [storyRef],
  );

  const update = useCallback(
    (id: string, patch: { label?: string; note?: string }) => {
      const before = listRef.current;
      setList((l) => withPatched(l, id, patch));
      setError(null);
      void postBookmarks(storyRef, { op: 'update', id, ...patch }).then((r) => {
        if (r.ok) return;
        setList((l) => l.map((x) => (x.id === id ? (before.find((y) => y.id === id) ?? x) : x)));
        setError(describeBookmarkError(r.error));
      });
    },
    [storyRef],
  );

  const remove = useCallback(
    (id: string) => {
      const gone = listRef.current.find((b) => b.id === id);
      if (!gone || id.startsWith('tmp-')) return;
      setList((l) => withoutId(l, id));
      setEditing((e) => (e?.id === id ? null : e));
      setError(null);
      void postBookmarks(storyRef, { op: 'remove', id }).then((r) => {
        // Already gone on the server is as good as removed.
        if (r.ok || r.error.kind === 'not-found') return;
        setList((l) => (l.some((x) => x.id === id) ? l : [...l, gone].sort((a, b) => a.createdAt.localeCompare(b.createdAt))));
        setError(describeBookmarkError(r.error));
      });
    },
    [storyRef],
  );

  const at = useMemo(() => indexBookmarks(list), [list]);
  const api = useMemo<Api>(() => ({ list, at, toggle, edit: (id, anchor) => setEditing({ id, anchor }), remove, storyRef, go: (b) => (onJump && (b.story ?? storyRef.file) === storyRef.file ? onJump(b) : navigate(storyLinkOf(b, storyRef))) }), [list, at, toggle, remove, storyRef, onJump]);
  const current = editing ? list.find((b) => b.id === editing.id) : undefined;

  return (
    <Ctx.Provider value={api}>
      {children}
      {editing && current && <Editor key="editor" bookmark={current} anchor={editing.anchor} onSave={(p) => update(current.id, p)} onRemove={() => remove(current.id)} onClose={() => { editing.anchor.isConnected && editing.anchor.focus(); setEditing(null); }} />}
      {error && (
        <div className="bm-toast" role="alert">
          {error}{' '}
          <button type="button" onClick={() => setError(null)} aria-label="Dismiss">
            ×
          </button>
        </div>
      )}
    </Ctx.Provider>
  );
}

/** Label and note of one bookmark, in a small popover next to what opened it. Enter saves, Escape closes. */
function Editor({ bookmark, anchor, onSave, onRemove, onClose }: { bookmark: Bookmark; anchor: HTMLElement; onSave: (p: { label?: string; note?: string }) => void; onRemove: () => void; onClose: () => void }) {
  const [label, setLabel] = useState(bookmark.label);
  const [note, setNote] = useState(bookmark.note ?? '');
  const pending = bookmark.id.startsWith('tmp-');
  const root = useRef<HTMLDivElement>(null);
  const first = useRef<HTMLInputElement>(null);
  const [at, setAt] = useState<{ top: number; left: number }>({ top: 0, left: 0 });

  useLayoutEffect(() => {
    const r = anchor.getBoundingClientRect();
    setAt({ top: r.bottom + window.scrollY + 4, left: Math.max(8, Math.min(r.left + window.scrollX, window.innerWidth - 348)) });
  }, [anchor]);
  useEffect(() => {
    first.current?.focus();
    first.current?.select();
    const away = (e: MouseEvent) => {
      if (!root.current?.contains(e.target as Node) && !anchor.contains(e.target as Node)) onClose();
    };
    document.addEventListener('mousedown', away);
    return () => document.removeEventListener('mousedown', away);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Saved while the bookmark is still being created on the server: kept, and sent as soon as it has its id.
  const [queued, setQueued] = useState<{ label?: string; note?: string } | null>(null);
  const finish = (patch: { label?: string; note?: string }) => {
    if (patch.label !== undefined || patch.note !== undefined) onSave(patch);
    onClose();
  };
  useEffect(() => {
    if (!pending && queued) finish(queued);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pending, queued]);
  const save = () => {
    const clean = label.trim();
    if (!clean || queued) return;
    const patch: { label?: string; note?: string } = {};
    if (clean !== bookmark.label) patch.label = clean;
    if (note !== (bookmark.note ?? '')) patch.note = note;
    if (pending) return setQueued(patch);
    finish(patch);
  };
  return createPortal(
    <div
      ref={root}
      className="bm-editor"
      role="dialog"
      aria-label="Edit bookmark"
      onKeyDown={(e) => {
        if (e.key === 'Escape') {
          e.stopPropagation();
          onClose();
        }
      }}
    >
      <PositionVars root={root} top={at.top} left={at.left} />
      <form
        onSubmit={(e) => {
          e.preventDefault();
          save();
        }}
      >
        <p className="bm-where">
          {rangeText(bookmark.path, bookmark.from, bookmark.to)}
          {bookmark.side === 'base' ? ' (old side)' : ''}
        </p>
        <label>
          Label (short title)
          <input ref={first} type="text" value={label} maxLength={MAX_LABEL} onChange={(e) => setLabel(e.target.value)} />
        </label>
        <label>
          Text (shown in the list, optional)
          <textarea value={note} maxLength={MAX_NOTE} rows={3} onChange={(e) => setNote(e.target.value)} />
        </label>
        <div className="bm-actions">
          <button type="submit" className="primary" disabled={!!queued || !label.trim()}>
            {queued ? 'Saving…' : 'Save'}
          </button>{' '}
          <button type="button" onClick={onClose}>
            Close
          </button>{' '}
          <button type="button" className="danger-text" disabled={pending} onClick={onRemove}>
            Remove
          </button>
        </div>
      </form>
    </div>,
    document.body,
  );
}

/** Positions the popover through CSS custom properties (the CSP allows no style attribute, but CSSOM is fine). */
function PositionVars({ root, top, left }: { root: React.RefObject<HTMLDivElement | null>; top: number; left: number }) {
  useLayoutEffect(() => {
    root.current?.style.setProperty('--bm-top', `${top}px`);
    root.current?.style.setProperty('--bm-left', `${left}px`);
  }, [root, top, left]);
  return null;
}

/* ---------- the gutter ---------- */

/** The bookmark glyph of a line where a bookmark starts. Same fixed cell on every line, so nothing moves. */
export const BmCell = memo(function BmCell({ marks }: { marks?: readonly Bookmark[] | undefined }) {
  const api = useBookmarks();
  const first = marks?.[0];
  const tip = useBookmarkTip(first, 'Click to edit', (marks?.length ?? 1) - 1);
  return (
    <span className="bm-cell">
      {api && first && (
        <button
          type="button"
          className="bm-glyph"
          aria-label={marks.length > 1 ? `${marks.length} bookmarks start here: ${marks.map((m) => m.label).join('; ')}. Edit the first` : `Bookmark: ${first.label}, ${linesLabel(first.from, first.to)}. Edit`}
          {...tip.props}
          onClick={(e) => api.edit(first.id, e.currentTarget)}
        >
          <BookmarkIcon />
        </button>
      )}
      {tip.node}
    </span>
  );
});

/* ---------- the tooltip: label, text, lines and a hint; on hover and on keyboard focus, Escape dismisses ---------- */

let tipCounter = 0;

/** Props for the element that shows the tooltip, and the tooltip itself (in a portal, so a code box never grows a scrollbar for it). */
export function useBookmarkTip(b: Bookmark | undefined, hint: string, more = 0) {
  const [id] = useState(() => `bm-tip-${++tipCounter}`);
  const [at, setAt] = useState<{ top: number; left: number } | null>(null);
  const show = useCallback((el: HTMLElement) => {
    const r = el.getBoundingClientRect();
    setAt({ top: r.top + window.scrollY, left: r.right + window.scrollX + 6 });
  }, []);
  const hide = useCallback(() => setAt(null), []);
  useEffect(() => {
    if (!at) return;
    // Escape closes it from wherever the pointer or focus is.
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.stopPropagation();
        setAt(null);
      }
    };
    document.addEventListener('keydown', onKey, true);
    return () => document.removeEventListener('keydown', onKey, true);
  }, [at]);
  const props = {
    'aria-describedby': at ? id : undefined,
    onMouseEnter: (e: React.MouseEvent<HTMLElement>) => show(e.currentTarget),
    onMouseLeave: hide,
    onFocus: (e: React.FocusEvent<HTMLElement>) => e.currentTarget.matches(':focus-visible') && show(e.currentTarget),
    onBlur: hide,
  };
  const node = at && b ? createPortal(<BookmarkTip id={id} b={b} hint={hint} more={more} at={at} />, document.body) : null;
  return { props, node };
}

function BookmarkTip({ id, b, hint, more, at }: { id: string; b: Bookmark; hint: string; more: number; at: { top: number; left: number } }) {
  const root = useRef<HTMLDivElement>(null);
  return (
    <div ref={root} id={id} role="tooltip" className="bm-tip">
      <PositionVars root={root} top={at.top} left={at.left} />
      <strong className="bm-tip-label">{b.label}</strong>
      {b.note && <span className="bm-tip-text">{b.note}</span>}
      <span className="bm-tip-where">
        {linesLabel(b.from, b.to)}
        {b.side === 'base' ? ' (old side)' : ''}
        {more > 0 ? `, and ${more} more here` : ''}
      </span>
      <span className="bm-tip-hint">{hint}</span>
    </div>
  );
}

/** The marks that start at a line, for a code view (a diff passes both of its sides). */
export function useBookmarkLookup(): (f: BmFile | null, n: number | null) => readonly Bookmark[] | undefined {
  const api = useBookmarks();
  return useCallback((f, n) => (api && f && n !== null ? api.at(f, n) : undefined), [api]);
}

/** "Bookmark lines a-b" next to the selection's other actions. */
export function BookmarkLinesButton({ file, from, to }: { file: BmFile & { side: 'head' | 'base' }; from: number; to: number }) {
  const api = useBookmarks();
  if (!api) return null;
  const have = !!findExact(api.list, file, from, to);
  const what = linesLabel(from, to);
  return (
    <button type="button" aria-pressed={have} className="bm-btn" onClick={(e) => api.toggle(file, from, to, e.currentTarget)}>
      <BookmarkIcon filled={have} size={14} /> {have ? `Bookmarked ${what}` : `Bookmark ${what}`}
    </button>
  );
}

/* ---------- the tree rail ---------- */

export function BookmarksRail({ open }: { open: { isOpen: (k: string, d: boolean) => boolean; set: (k: string, o: boolean, d: boolean) => void } }) {
  const api = useBookmarks();
  if (!api) return null;
  const isOpen = open.isOpen('bookmarks', true);
  return (
    <li className="rail-bookmarks">
      <details open={isOpen} onToggle={(e) => open.set('bookmarks', e.currentTarget.open, true)}>
        <summary>
          <span className="dir">Bookmarks</span> <span className="n" aria-label={`${api.list.length} bookmarks`}>{api.list.length}</span>
        </summary>
        {api.list.length === 0 ? (
          <p className="muted bm-empty">Select lines in a file, then Bookmark.</p>
        ) : (
          <ul aria-label="Bookmarks">
            {api.list.map((b) => (
              <RailItem key={b.id} b={b} api={api} />
            ))}
          </ul>
        )}
      </details>
    </li>
  );
}

function RailItem({ b, api }: { b: Bookmark; api: Api }) {
  const tip = useBookmarkTip(b, 'Click to jump to it');
  // The link already carries the label, range and text, so the tooltip is a sighted extra, not a second description.
  const { 'aria-describedby': _d, ...props } = tip.props;
  return (
    <li className="bm-item">
      <a
        href={storyLinkOf(b, api.storyRef)}
        className="bm-link"
        {...props}
        onClick={(e) => {
          if (e.metaKey || e.ctrlKey || e.shiftKey || e.button !== 0) return;
          e.preventDefault();
          api.go(b);
        }}
      >
        <span className="bm-label">
          <BookmarkIcon size={12} /> {b.label}
        </span>
        <span className="bm-range muted">{rangeText(b.path, b.from, b.to)}{b.side === 'base' ? ' (old)' : ''}</span>
        {b.note && <span className="bm-note muted">{b.note}</span>}
      </a>
      <button type="button" className="bm-x" aria-label={`Remove bookmark: ${b.label}`} onClick={() => api.remove(b.id)}>
        ×
      </button>
      {tip.node}
    </li>
  );
}

function PanelItem({ b, p }: { b: Bookmark; p: PrBookmarks }) {
  const tip = useBookmarkTip(b, 'Click to jump to it');
  const { 'aria-describedby': _d, ...props } = tip.props;
  const to = storyLinkOf(b, { owner: p.owner, repo: p.repo, number: p.number, file: b.story ?? 'story.json' });
  return (
    <li className="bm-panel-item">
      <a
        href={to}
        {...props}
        onClick={(e) => {
          if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
          e.preventDefault();
          navigate(to);
        }}
      >
        <BookmarkIcon size={12} /> {b.label}
      </a>{' '}
      <span className="muted">{rangeText(b.path, b.from, b.to)}</span>
      {b.note && <span className="bm-note muted">{b.note}</span>}
      {tip.node}
    </li>
  );
}

/* ---------- the landing page ---------- */

/** Bookmarks of every PR, each a link into the file view at its lines. Hidden when there are none (or the server has none to give). */
export function BookmarksPanel({ reload }: { reload: number }) {
  const [prs, setPrs] = useState<PrBookmarks[]>([]);
  useEffect(() => {
    let live = true;
    void fetchAllBookmarks().then((r) => {
      if (live) setPrs(r.ok ? parseAll(r.data) : []);
    });
    return () => {
      live = false;
    };
  }, [reload]);
  if (prs.length === 0) return null;
  return (
    <section className="bm-panel" aria-labelledby="bm-panel-h">
      <h2 id="bm-panel-h">Bookmarks</h2>
      {prs.map((p) => (
        <div key={p.id} className="bm-pr">
          <h3>
            {p.id}
            {p.title && <span className="muted"> {p.title}</span>}
          </h3>
          <ul>
            {p.bookmarks.map((b) => (
              <PanelItem key={b.id} b={b} p={p} />
            ))}
          </ul>
        </div>
      ))}
    </section>
  );
}
