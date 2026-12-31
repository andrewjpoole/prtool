import { tipProps } from './GutterTips';
import { HoleIcon } from './Icons';
import { createPortal } from 'react-dom';
import { createContext, memo, useContext, useEffect, useRef, useState } from 'react';
import { holesLabel, toursInFile, type MarkerIndex, type MarkerStop } from '../lib/markers';
import { navigate } from '../lib/nav';
import { trailPath } from '../lib/route';
import type { StoryRef } from '../lib/types';
import { Link } from './Link';

/** Where rabbit holes start, for the gutter markers and the file badges. `show` is the reader's choice (default on). */
export interface MarkersInfo {
  show: boolean;
  index: MarkerIndex;
  storyRef: StoryRef;
  /** Lower-case owner/repo of the PR, so its own files share a key. */
  prRepo: string;
  /** The open trail and its current stop: its other stops stay marked, other trails' markers are dimmer. */
  active: { tourId: string; step: number } | null;
}

export const MarkersContext = createContext<MarkersInfo | null>(null);

const describe = (s: MarkerStop) => `${s.tourTitle}, stop ${s.step + 1}`;

/** A fixed-width cell at the start of every code line, so showing or hiding markers never moves anything. */
export const MarkerCell = memo(function MarkerCell({ stops }: { stops?: readonly MarkerStop[] | undefined }) {
  return (
    <span className="rhm-cell">
      {stops && stops.length > 0 && <RhMarker stops={stops} />}
    </span>
  );
});

function RhMarker({ stops }: { stops: readonly MarkerStop[] }) {
  const info = useContext(MarkersContext);
  const [open, setOpen] = useState(false);
  const [at, setAt] = useState<{ top: number; left: number } | null>(null);
  const root = useRef<HTMLSpanElement>(null);
  const menuRef = useRef<HTMLUListElement>(null);
  useEffect(() => {
    if (!open) return;
    const away = (e: MouseEvent) => {
      if (!root.current?.contains(e.target as Node) && !menuRef.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', away);
    return () => {
      document.removeEventListener('mousedown', away);
    };
  }, [open]);
  if (!info || !info.show) return null;
  const many = stops.length > 1;
  const inActive = info.active !== null && stops.some((s) => s.tourId === info.active?.tourId);
  const current = info.active !== null && stops.some((s) => s.tourId === info.active?.tourId && s.step === info.active.step);
  const label = many ? `${holesLabel(stops.length)} start here: ${stops.map(describe).join('; ')}` : `Rabbit hole: ${describe(stops[0]!)}`;
  const cls = `rhm${info.active && !inActive ? ' dim' : ''}${current ? ' current' : ''}`;
  const go = (s: MarkerStop) => navigate(trailPath(info.storyRef, s.tourId, s.step));
  return (
    <span ref={root} className="rhm-wrap" onKeyDown={(e) => {
      if (e.key === 'Escape' && open) {
        e.stopPropagation();
        setOpen(false);
        root.current?.querySelector('button')?.focus();
      }
    }}>
      <button
        type="button"
        className={cls}
        aria-label={label}
        aria-haspopup={many ? 'menu' : undefined}
        aria-expanded={many ? open : undefined}
        {...tipProps(many ? `${holesLabel(stops.length)} start here` : describe(stops[0]!), { hint: many ? 'Click to choose' : 'Click to open' })}
        onClick={(e) => {
          if (!many) return go(stops[0]!);
          // The menu sits on the page at the marker, so the code box never grows a scrollbar for it.
          const r = e.currentTarget.getBoundingClientRect();
          setAt({ top: r.bottom + window.scrollY + 2, left: r.left + window.scrollX });
          setOpen((o) => !o);
        }}
        onKeyDown={(e) => {
          // Enter and Space belong to this button, not to the app's shortcuts.
          if (e.key === 'Enter' || e.key === ' ') e.stopPropagation();
        }}
      >
        <HoleIcon />
        {many && <span className="rhm-n" aria-hidden="true">{stops.length}</span>}
      </button>
      {many &&
        open &&
        createPortal(
        <ul ref={menuRef} className="rhm-menu" role="menu" aria-label="Rabbit holes starting here" style={at ?? undefined}>
          {stops.map((s) => (
            <li key={`${s.tourId}/${s.step}`} role="none" onClick={() => setOpen(false)}>
              <Link role="menuitem" to={trailPath(info.storyRef, s.tourId, s.step)}>
                {describe(s)}
              </Link>
            </li>
          ))}
        </ul>,
        document.body,
      )}
    </span>
  );
}

/** "2 rabbit holes" on a file's header: spot the files with trails without scrolling. */
export function FileBadge({ path, repo }: { path: string | null | undefined; repo?: string | null }) {
  const info = useContext(MarkersContext);
  if (!info || !info.show) return null;
  const tours = toursInFile(info.index, path, repo && repo.toLowerCase() !== info.prRepo ? repo : null);
  if (tours.length === 0) return null;
  return (
    <span className="badge rhm-badge" title={tours.map((t) => t.title).join('\n')}>
      <HoleIcon size={12} />{' '}
      {holesLabel(tours.length)}
    </span>
  );
}

/** Show or hide the markers (kept in this browser). */
export function MarkersToggle({ show, onToggle, name }: { show: boolean; onToggle: () => void; name: string }) {
  return (
    <button type="button" className="toggle-btn" aria-pressed={show} onClick={onToggle} title="Gutter markers and file badges where rabbit holes start">
      {name}
    </button>
  );
}
