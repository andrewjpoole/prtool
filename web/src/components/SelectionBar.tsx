import { splitPrecondition, CLASSES } from '../lib/edit';
import type { Model } from '../lib/model';
import { CLASS_TITLES } from '../lib/model';
import { useEdit } from './editContext';

interface Props {
  model: Model;
  selected: ReadonlySet<string>;
  onClear: () => void;
  onReclassify: (cls: string) => void;
}

export function SelectionBar({ model, selected, onClear, onReclassify }: Props) {
  const edit = useEdit();
  const ids = [...selected];
  const split = splitPrecondition(model, ids);
  return (
    <div className="selbar" role="region" aria-label="Selection">
      <strong>{selected.size} selected</strong>
      <button type="button" onClick={() => edit.openDialog({ kind: 'move' })}>
        Move to group…
      </button>
      <button type="button" onClick={() => edit.openDialog({ kind: 'newGroup' })}>
        New group from selection…
      </button>
      <span className="selbar-group" role="group" aria-label="Reclassify selection">
        {CLASSES.map((c) => (
          <button key={c} type="button" onClick={() => onReclassify(c)}>
            Reclassify as {CLASS_TITLES[c].toLowerCase()}
          </button>
        ))}
      </span>
      <button type="button" disabled={!split.ok} title={split.ok ? undefined : split.reason} onClick={() => edit.openDialog({ kind: 'split' })}>
        Split from its group…
      </button>
      {!split.ok && <span className="muted selbar-reason">Split: {split.reason}</span>}
      <span className="spacer" />
      <button type="button" onClick={onClear}>
        Clear selection
      </button>
    </div>
  );
}
