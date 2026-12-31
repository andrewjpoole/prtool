import { memo, useContext } from 'react';
import { formatRange } from '../lib/diff';
import { CLASS_ORDER, changeRank, shownPath } from '../lib/model';
import type { Change, Unit } from '../lib/types';
import { useActions } from './context';
import { DiffView } from './DiffView';
import { InlineFile } from './InlineFile';
import { WholeToggle } from './Expand';
import { OutdatedGroup } from './Comments';
import { ExpandContext } from './context';
import { FileBadge } from './Markers';
import { Markdown } from './Markdown';
import { MarkButton } from './MarkButton';

interface Props {
  cardKey: string;
  change: Change;
  unit: Unit;
  reviewed: boolean;
  expanded: boolean;
  focused: boolean;
}

function Chevron({ open }: { open: boolean }) {
  return (
    <svg width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" focusable="false" className={open ? 'chev open' : 'chev'}>
      <path d="M4 2l4 4-4 4" fill="none" stroke="currentColor" strokeWidth="1.6" />
    </svg>
  );
}

export const Card = memo(function Card({ cardKey, change, unit, reviewed, expanded, focused }: Props) {
  const actions = useActions();
  const rank = changeRank(change);
  const cls = CLASS_ORDER[rank] ?? 'significant';
  const isHunk = unit.unit === 'hunk';
  const shown = shownPath(unit);
  const ex = useContext(ExpandContext);
  // Outdated conversations of a file are listed once, in its first change.
  const firstOfFile = !ex || ex.units.find((u) => u.unit === 'hunk' && (u.newPath ?? u.path) === (unit.newPath ?? unit.path))?.id === unit.id;
  const selection = change.selection && change.selection.length > 0 ? change.selection : null;

  return (
    <article
      className={`card${reviewed ? ' reviewed' : ''}${focused ? ' focused' : ''}${expanded ? ' open' : ''}`}
      id={`card-${cardKey}`}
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
        <span className={`cls ${cls}`}>
          {cls}
          {change.class ? '' : ' (unclassified)'}
        </span>
        <span className="path">{shown}</span>
        <WholeToggle unit={unit} />
        <FileBadge path={unit.newPath ?? unit.path} />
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
        <span className="spacer" />
        <MarkButton complete={reviewed} onToggle={(to) => actions.mark('hunk', unit.id, to)} />
      </div>
      {expanded && (
        <div className="card-body">
          {change.reason && <Markdown source={change.reason} className="reason" />}
          {selection && (
            <p className="selection">
              Part of this hunk: {selection.map((r) => `${r.side} ${r.startLine}-${r.endLine}`).join(', ')}
            </p>
          )}
          {firstOfFile && isHunk && <OutdatedGroup paths={[unit.newPath ?? unit.path, unit.oldPath]} />}
          <DiffView unit={unit} scope={`card:${cardKey}`} />
          <InlineFile unitId={unit.id} />
        </div>
      )}
    </article>
  );
});
