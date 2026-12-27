import type { ViewName } from '../lib/query';

const TABS: { view: ViewName; label: string; short: string }[] = [
  { view: 'story', label: 'Story', short: 'S' },
  { view: 'files', label: 'Files', short: 'F' },
  { view: 'cat', label: 'Category', short: 'C' },
];

interface Props {
  view: ViewName;
  onView: (v: ViewName) => void;
  onToggle: () => void;
}

/** The tree panel's own header: the view switcher and the collapse button. It stays put while the tree scrolls. */
export function RailHeader({ view, onView, onToggle }: Props) {
  return (
    <div className="rail-head" role="toolbar" aria-label="Tree panel">
      <div className="seg" role="group" aria-label="View">
        {TABS.map((t) => (
          <button key={t.view} type="button" aria-pressed={view === t.view} onClick={() => onView(t.view)}>
            {t.label}
          </button>
        ))}
      </div>
      <button type="button" className="icon-btn rail-collapse" aria-label="Hide tree" title="Hide tree (b)" onClick={onToggle}>
        <svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" focusable="false">
          <path d="M8 2L4 6l4 4" fill="none" stroke="currentColor" strokeWidth="1.6" />
        </svg>
      </button>
    </div>
  );
}

/** What is left of the tree panel when it is hidden: the expand button and the three views. */
export function RailStrip({ view, onView, onToggle }: Props) {
  return (
    <div className="rail-strip" role="toolbar" aria-label="Tree panel" aria-orientation="vertical">
      <button type="button" className="icon-btn" aria-label="Expand tree panel" title="Show tree (b)" onClick={onToggle}>
        <svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" focusable="false">
          <path d="M4 2l4 4-4 4" fill="none" stroke="currentColor" strokeWidth="1.6" />
        </svg>
      </button>
      <div className="strip-views" role="group" aria-label="View">
        {TABS.map((t) => (
          <button key={t.view} type="button" aria-label={t.label} title={t.label} aria-pressed={view === t.view} onClick={() => onView(t.view)}>
            {t.short}
          </button>
        ))}
      </div>
    </div>
  );
}
