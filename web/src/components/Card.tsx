import { memo } from 'react';
import { formatRange } from '../lib/diff';
import { CLASSES } from '../lib/edit';
import { CLASS_ORDER, CLASS_TITLES, changeRank, shownPath } from '../lib/model';
import type { Change, Unit } from '../lib/types';
import { useActions } from './context';
import { useEdit } from './editContext';
import { DiffView } from './DiffView';
import { Markdown } from './Markdown';
import { MarkButton } from './MarkButton';

interface Props {
  cardKey: string;
  change: Change;
  unit: Unit;
  reviewed: boolean;
  expanded: boolean;
  focused: boolean;
  editing: boolean;
  selected: boolean;
  pending: boolean;
}

function Chevron({ open }: { open: boolean }) {
  return (
    <svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" focusable="false" className={open ? 'chev open' : 'chev'}>
      <path d="M4 2l4 4-4 4" fill="none" stroke="currentColor" strokeWidth="1.6" />
    </svg>
  );
}

export const Card = memo(function Card({ cardKey, change, unit, reviewed, expanded, focused, editing, selected, pending }: Props) {
  const actions = useActions();
  const edit = useEdit();
  const rank = changeRank(change);
  const cls = CLASS_ORDER[rank] ?? 'significant';
  const isHunk = unit.unit === 'hunk';
  const shown = shownPath(unit);
  const selection = change.selection && change.selection.length > 0 ? change.selection : null;

  return (
    <article
      className={`card${reviewed ? ' reviewed' : ''}${focused ? ' focused' : ''}${expanded ? ' open' : ''}`}
      data-card={cardKey}
      data-change={change.id}
      data-unit={unit.id}
      tabIndex={-1}
      aria-label={`${shown}, ${cls}${isHunk && unit.new ? `, ${formatRange(unit.old, '-')} ${formatRange(unit.new, '+')}` : ''}`}
      onFocus={() => actions.focusIn(cardKey)}
    >
      <div className="card-head">
        <button
          type="button"
          className="icon-btn"
          aria-expanded={expanded}
          aria-label={expanded ? 'Collapse' : 'Expand'}
          onClick={() => actions.toggleExpand(change.id, unit.id)}
        >
          <Chevron open={expanded} />
        </button>
        {editing && (
          <input
            type="checkbox"
            className="sel"
            checked={selected}
            aria-label={`Select the change in ${shown}`}
            onChange={() => edit.toggleSelect(change.id)}
          />
        )}
        {editing ? (
          <select className={`cls cls-select ${cls}`} aria-label={`Class of the change in ${shown}`} value={change.class ?? ''} onChange={(e) => edit.reclassifyOne(change.id, e.target.value)}>
            {!change.class && (
              <option value="" disabled>
                unclassified
              </option>
            )}
            {CLASSES.map((c) => (
              <option key={c} value={c}>
                {CLASS_TITLES[c].toLowerCase()}
              </option>
            ))}
          </select>
        ) : (
          <span className={`cls ${cls}`}>
            {cls}
            {change.class ? '' : ' (unclassified)'}
          </span>
        )}
        <span className="path">{shown}</span>
        <span className="badge">{unit.kind}</span>
        {isHunk && (
          <>
            <span className="rng">
              {formatRange(unit.old, '-')} {formatRange(unit.new, '+')}
            </span>
            <span className="cnt">
              <b className="p">+{unit.added}</b> <b className="m">-{unit.removed}</b>
            </span>
          </>
        )}
        {change.tags.map((t) => (
          <span key={t} className="tag">
            {t}
          </span>
        ))}
        {pending && <span className="tag tag-pending">edited in draft</span>}
        <span className="spacer" />
        {editing && (
          <button type="button" onClick={() => edit.openDialog({ kind: 'change', changeId: change.id })}>
            Edit reason / tags
          </button>
        )}
        <MarkButton complete={reviewed} locked={actions.locked} onToggle={(to) => actions.mark('hunk', unit.id, to)} />
      </div>
      {expanded && (
        <div className="card-body">
          {change.reason && <Markdown source={change.reason} className="reason" />}
          {selection && (
            <p className="selection">
              Part of this hunk: {selection.map((r) => `${r.side} ${r.startLine}-${r.endLine}`).join(', ')}
            </p>
          )}
          <DiffView unit={unit} />
        </div>
      )}
    </article>
  );
});
