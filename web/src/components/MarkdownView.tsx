import { useContext, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { buildDiff, buildDoc, docSpans, isMarkdownPath, MAX_RENDER_BYTES, MAX_RENDER_LINES, type DiffStats, type Layout, type RowSpan } from '../lib/md/build';
import { threadsAt, threadsInFile, type Thread } from '../lib/comments';
import { assignThreads, shiftSpans } from '../lib/mdComments';
import { ThreadCard, useComments } from './Comments';
import { highlightFences } from '../lib/md/fences';
import { parseHunk } from '../lib/hunk';
import { KEY_MD_LAYOUT, KEY_MD_VIEW, parseMdLayout, parseMdView, readPref, writePref, type MdLayout, type MdView } from '../lib/prefs';
import type { Unit } from '../lib/types';
import { HighlightContext } from './context';

/* ---------- the two switches (kept in this browser, shared by every markdown view) ---------- */

const listeners = new Set<() => void>();
const snapshot = () => `${parseMdView(readPref(KEY_MD_VIEW))}|${parseMdLayout(readPref(KEY_MD_LAYOUT))}`;

function subscribe(cb: () => void): () => void {
  listeners.add(cb);
  window.addEventListener('storage', cb);
  return () => {
    listeners.delete(cb);
    window.removeEventListener('storage', cb);
  };
}

export function useMdPrefs(): { view: MdView; layout: MdLayout; setView: (v: MdView) => void; setLayout: (l: MdLayout) => void } {
  const s = useSyncExternalStore(subscribe, snapshot, snapshot);
  const [view, layout] = s.split('|') as [MdView, MdLayout];
  return {
    view,
    layout,
    setView: (v) => {
      writePref(KEY_MD_VIEW, v);
      listeners.forEach((l) => l());
    },
    setLayout: (l) => {
      writePref(KEY_MD_LAYOUT, l);
      listeners.forEach((fn) => fn());
    },
  };
}

function Seg<T extends string>({ label, value, options, onChange }: { label: string; value: T; options: readonly (readonly [T, string])[]; onChange: (v: T) => void }) {
  return (
    <span className="md-seg" role="group" aria-label={label}>
      {options.map(([v, name]) => (
        <button key={v} type="button" aria-pressed={value === v} onClick={() => onChange(v)}>
          {name}
        </button>
      ))}
    </span>
  );
}

/** The Raw / Rendered switch (and, for a diff in Rendered mode, the layout), with a one-line explanation of what is shown. */
export function MdBar({ diff, note, stats }: { diff: boolean; note?: ReactNode; stats?: DiffStats | null }) {
  const p = useMdPrefs();
  return (
    <div className="md-bar" role="group" aria-label="Markdown view">
      <Seg label="Markdown view" value={p.view} options={[['rendered', 'Rendered'], ['raw', 'Raw']]} onChange={p.setView} />
      {diff && p.view === 'rendered' && <Seg label="Layout" value={p.layout} options={[['side', 'Side-by-side'], ['inline', 'Inline']]} onChange={p.setLayout} />}
      {stats && (
        <span className="md-stats" role="status">
          {stats.added} added, {stats.removed} removed, {stats.changed} changed{stats.ws > 0 ? `, ${stats.ws} whitespace only` : ''}
        </span>
      )}
      {p.view === 'rendered' && diff && <span className="md-hint muted">Switch to Raw to mark or comment on specific lines. Mark reviewed applies to the whole hunk.</span>}
      {p.view === 'rendered' && !diff && <span className="md-hint muted">Switch to Raw to select, mark and comment on specific lines.</span>}
      {note && <span className="md-hint muted">{note}</span>}
    </div>
  );
}

/** Mounts a built DOM tree, then colours its code fences. */
function Mount({ build, deps, className, onRoot }: { build: () => { root: HTMLElement; stats?: DiffStats }; deps: unknown[]; className: string; onRoot?: (root: HTMLElement | null) => void }) {
  const ref = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const host = ref.current;
    if (!host) return;
    let live = true;
    const { root } = build();
    host.replaceChildren(root);
    onRoot?.(root);
    highlightFences(root, () => live);
    return () => {
      live = false;
      onRoot?.(null);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
  return <div ref={ref} className={className} />;
}

/* ---------- comment threads in the rendered view: portals into the empty `.md-slot` after each block ---------- */

function MdThreads({ root, rows, threads }: { root: HTMLElement | null; rows: readonly RowSpan[]; threads: readonly Thread[] }) {
  const api = useComments();
  const placed = useMemo(() => assignThreads(rows, threads), [rows, threads]);
  const slots = useMemo(() => (root ? Array.from(root.querySelectorAll<HTMLElement>('.md-slot')) : []), [root]);
  if (!api || !api.show || !root) return null;
  return (
    <>
      {[...placed.byRow].map(([i, list]) => {
        const slot = slots[i];
        return slot
          ? createPortal(
              <div className="md-threads">
                {list.map((t) => (
                  <ThreadCard key={t.id} t={t} />
                ))}
              </div>,
              slot,
              `slot-${i}`,
            )
          : null;
      })}
      {placed.unmapped.length > 0 && (
        <details className="cm-outdated md-unmapped" open>
          <summary>Comments not shown inline ({placed.unmapped.length})</summary>
          {placed.unmapped.map((t) => (
            <ThreadCard key={t.id} t={t} />
          ))}
        </details>
      )}
    </>
  );
}

/** A whole markdown file, rendered. `comments` names the file's path and side so its threads can be shown under their blocks; `firstLine` is the file line of the text's first line. */
export function MdDoc({ text, comments, firstLine = 1 }: { text: string; comments?: { paths: readonly string[]; side: 'LEFT' | 'RIGHT' } | undefined; firstLine?: number }) {
  const api = useComments();
  const [root, setRoot] = useState<HTMLElement | null>(null);
  const rows = useMemo<RowSpan[]>(() => {
    const spans = docSpans(text).map((s): [number, number] => [s[0] + firstLine - 1, s[1] + firstLine - 1]);
    return spans.map((s) => (comments?.side === 'LEFT' ? { old: s, new: null } : { old: null, new: s }));
  }, [text, firstLine, comments?.side]);
  const threads = useMemo(() => (api && comments ? threadsInFile(api.index, comments.paths, comments.side) : []), [api, comments]);
  return (
    <>
      <Mount className="md-rendered" build={() => ({ root: buildDoc(text) })} deps={[text]} onRoot={setRoot} />
      {comments && <MdThreads root={root} rows={rows} threads={threads} />}
    </>
  );
}

export function MdDiff({ oldText, newText, layout, onStats, unit }: { oldText: string; newText: string; layout: Layout; onStats?: (s: DiffStats) => void; unit?: Unit }) {
  const api = useComments();
  const [root, setRoot] = useState<HTMLElement | null>(null);
  const spans = useRef<RowSpan[]>([]);
  const [rows, setRows] = useState<RowSpan[]>([]);
  const paths = useMemo(() => (unit ? [unit.newPath ?? unit.path, unit.oldPath].filter((x): x is string => !!x) : []), [unit]);
  // Threads on lines of this hunk, either side.
  const threads = useMemo(() => {
    if (!api || !unit) return [];
    const out = new Set<Thread>();
    for (let n = unit.new?.start ?? 0; unit.new && n < unit.new.start + unit.new.count; n++) for (const t of threadsAt(api.index, paths, 'RIGHT', n)) out.add(t);
    for (let n = unit.old?.start ?? 0; unit.old && n < unit.old.start + unit.old.count; n++) for (const t of threadsAt(api.index, paths, 'LEFT', n)) out.add(t);
    return [...out];
  }, [api, unit, paths]);
  return (
    <>
      <Mount
        className="md-rendered"
        build={() => {
          const r = buildDiff(oldText, newText, layout);
          onStats?.(r.stats);
          spans.current = r.spans;
          return r;
        }}
        deps={[oldText, newText, layout]}
        onRoot={(r) => {
          setRoot(r);
          setRows(r && unit ? shiftSpans(spans.current, unit.old?.start ?? null, unit.new?.start ?? null) : []);
        }}
      />
      {unit && <MdThreads root={root} rows={rows} threads={threads} />}
    </>
  );
}

/** Is a text small enough to render? (Lines and bytes.) */
export function renderable(text: string, lines?: number): boolean {
  const n = lines ?? text.split('\n').length;
  return n <= MAX_RENDER_LINES && text.length <= MAX_RENDER_BYTES;
}

/** The old and the new text of a hunk: its context and removed lines, its context and added lines. */
export function hunkTexts(text: string): { oldText: string; newText: string } {
  const o: string[] = [];
  const n: string[] = [];
  for (const l of parseHunk(text)) {
    if (l.kind === 'ctx') (o.push(l.code), n.push(l.code));
    else if (l.kind === 'del') o.push(l.code);
    else if (l.kind === 'add') n.push(l.code);
  }
  return { oldText: o.join('\n'), newText: n.join('\n') };
}

/** A hunk of a markdown file: Raw (the usual diff) or Rendered (blocks with the changes marked). */
export function MdHunk({ unit, raw }: { unit: Unit; raw: ReactNode }) {
  const p = useMdPrefs();
  // A bookmark jump into this hunk needs the lines: show Raw for now, without changing the saved choice.
  const jumpHere = useContext(HighlightContext)?.unitId === unit.id;
  const [stats, setStats] = useState<DiffStats | null>(null);
  const { oldText, newText } = useMemo(() => hunkTexts(unit.text), [unit.text]);
  const ok = renderable(oldText) && renderable(newText);
  if (p.view === 'raw' || jumpHere) return <><MdBar diff note={jumpHere && p.view === 'rendered' ? 'Showing raw to show the bookmarked lines.' : undefined} />{raw}</>;
  if (!ok) return <><MdBar diff note="This change is too large to render (over 2000 lines): showing the raw diff." />{raw}</>;
  return (
    <>
      <MdBar diff stats={stats} />
      <MdDiff oldText={oldText} newText={newText} layout={p.layout} onStats={setStats} unit={unit} />
    </>
  );
}

export { isMarkdownPath };
