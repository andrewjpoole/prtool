import { useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { expandable, extendText, roomAround, spanOf, stepReveal, STEP } from '../lib/expand';
import { setExpandedFile, useExpandedFile } from '../lib/expandPref';
import { loadFileText, type FileText } from '../lib/fileText';
import { isMarkdownPath } from '../lib/md/build';
import type { Unit } from '../lib/types';
import { CodeSnippet } from './CodeSnippet';
import { ExpandContext } from './context';
import { useMdPrefs } from './MarkdownView';

/** The card-head switch between "changed areas only" and "whole file". */
export function WholeToggle({ unit }: { unit: Unit }) {
  const path = unit.newPath ?? unit.path;
  const on = useExpandedFile(path);
  const info = useContext(ExpandContext);
  if (!info || !expandable(unit)) return null;
  return (
    <button type="button" className="whole-btn" aria-pressed={on} title={on ? 'Showing the whole file around the changes. Click to show only the changed areas.' : 'Show the whole file around the changes'} onClick={() => setExpandedFile(path, !on)}>
      Whole file
    </button>
  );
}

export interface ViewText {
  text: string;
  /** Distinguishes the extended text from the plain hunk for the highlight cache. */
  key: string;
}

/**
 * Wraps a hunk with expander rows above and below, and hands it the hunk text with the revealed lines added as context.
 * The revealed lines come from the new version of the file; the numbers on both sides follow from the hunk's header.
 */
export function Expandable({ unit, children }: { unit: Unit; children: (view: ViewText | undefined) => ReactNode }) {
  const info = useContext(ExpandContext);
  const path = unit.newPath ?? unit.path;
  const whole = useExpandedFile(path);
  const [shown, setShown] = useState({ before: 0, after: 0 });
  const [file, setFile] = useState<FileText | 'loading' | null>(null);
  const can = !!info && expandable(unit);
  const wanted = can && (whole || shown.before > 0 || shown.after > 0);
  const storyRef = info?.storyRef;
  useEffect(() => {
    if (!wanted || !storyRef) return;
    let live = true;
    setFile((f) => f ?? 'loading');
    void loadFileText(storyRef, path).then((r) => live && setFile(r));
    return () => {
      live = false;
    };
  }, [wanted, storyRef, path]);

  const total = file && file !== 'loading' && file.ok ? file.total : null;
  const room = useMemo(() => (info && can ? roomAround(unit, info.units, total) : { before: 0, after: 0 }), [info, can, unit, total]);

  // A bookmark jump asked for lines in a gap next to this hunk.
  const reveal = info?.reveal ?? null;
  useEffect(() => {
    if (!reveal || reveal.unitId !== unit.id) return;
    setShown((s) => (reveal.dir === 'before' ? { ...s, before: Math.max(s.before, reveal.count) } : { ...s, after: Math.max(s.after, reveal.count) }));
  }, [reveal, unit.id]);

  const before = whole ? room.before : Math.min(shown.before, room.before);
  const after = whole ? (Number.isFinite(room.after) ? room.after : 0) : Math.min(shown.after, room.after);
  const ready = file !== null && file !== 'loading' && file.ok ? file : null;

  const view = useMemo<ViewText | undefined>(() => {
    if (!ready || (before === 0 && after === 0)) return undefined;
    const span = spanOf(unit.text);
    if (!span) return undefined;
    const pick = (from: number, to: number) => {
      const out: string[] = [];
      for (let n = from; n <= to; n++) {
        const t = ready.lines[n - 1];
        if (t === undefined) break;
        out.push(t);
      }
      return out;
    };
    const b = pick(span.newStart - before, span.newStart - 1);
    const a = pick(span.newEnd, span.newEnd + after - 1);
    return { text: extendText(unit.text, b.length === before ? b : [], a), key: `${unit.id}+${b.length === before ? before : 0}+${a.length}` };
  }, [ready, before, after, unit.text, unit.id]);

  const roomAbove = room.before - before;
  const roomBelow = room.after - after;
  const loading = wanted && file === 'loading';
  const failed = file && file !== 'loading' && !file.ok ? file.message : null;
  const known = Number.isFinite(roomBelow);
  return (
    <>
      {can && roomAbove > 0 && (
        <Expander dir="above" room={roomAbove} known onMore={() => setShown((s) => ({ ...s, before: stepReveal(before, room.before) }))} onAll={() => setShown((s) => ({ ...s, before: room.before }))} />
      )}
      {children(view)}
      {can && roomBelow > 0 && (
        <Expander dir="below" room={roomBelow} known={known} onMore={() => setShown((s) => ({ ...s, after: stepReveal(after, room.after) }))} onAll={() => setShown((s) => ({ ...s, after: room.after }))} />
      )}
      {loading && (
        <p role="status" className="muted expander-note">
          Loading the file…
        </p>
      )}
      {failed && (
        <p role="alert" className="notice notice-error expander-note">
          {failed}
        </p>
      )}
    </>
  );
}

function Expander({ dir, room, known, onMore, onAll }: { dir: 'above' | 'below'; room: number; known: boolean; onMore: () => void; onAll: () => void }) {
  const step = Math.min(STEP, room);
  return (
    <div className={`expander expander-${dir}`} role="group" aria-label={`Unchanged lines ${dir} this change`}>
      <button type="button" onClick={onMore}>
        {dir === 'above' ? '↑' : '↓'} Show {known && room <= STEP ? room : step} more {step === 1 && known ? 'line' : 'lines'} {dir}
      </button>
      {known && room > STEP && (
        <button type="button" onClick={onAll}>
          Show all {room} {dir}
        </button>
      )}
      {!known && (
        <button type="button" onClick={onAll} aria-label={`Show all lines ${dir}`}>
          Show all {dir}
        </button>
      )}
    </div>
  );
}

/** Rendered markdown with "whole file" on: the whole rendered document, in the first change of the file. Null when it does not apply. */
export function useWholeDoc(unit: Unit): ReactNode | null {
  const info = useContext(ExpandContext);
  const path = unit.newPath ?? unit.path;
  const whole = useExpandedFile(path);
  const md = useMdPrefs();
  if (!info || !expandable(unit) || !whole || md.view !== 'rendered' || !isMarkdownPath(path)) return null;
  const first = info.units
    .filter((u) => expandable(u) && (u.newPath ?? u.path) === path)
    .sort((a, b) => (spanOf(a.text)?.newStart ?? 0) - (spanOf(b.text)?.newStart ?? 0))[0];
  return first?.id === unit.id ? (
    <div className="whole-doc">
      <CodeSnippet storyRef={info.storyRef} target={{ path, side: 'head' }} highlight={null} />
    </div>
  ) : (
    <p className="muted whole-note">The whole file is shown in the first change of this file.</p>
  );
}
