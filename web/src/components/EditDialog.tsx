import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import {
  createGroup, deleteGroup, mergeGroups, moveChanges, renameGroup, splitGroup, splitPrecondition, updateChange, TEXT_MAX, TITLE_MAX,
  type Built, type EditOp,
} from '../lib/edit';
import type { Model } from '../lib/model';
import type { DialogSpec } from './editContext';

interface Props {
  spec: DialogSpec;
  model: Model;
  selected: ReadonlySet<string>;
  onQueue: (op: EditOp) => void;
  onClose: () => void;
}

function GroupSelect({ id, model, value, onChange, exclude, first }: { id: string; model: Model; value: string; onChange: (v: string) => void; exclude?: string; first?: ReactNode }) {
  return (
    <select id={id} value={value} onChange={(e) => onChange(e.target.value)}>
      {first}
      {model.groupsInOrder
        .filter((n) => n.group.id !== exclude)
        .map((n) => (
          <option key={n.group.id} value={n.group.id}>
            {'\u2003'.repeat(n.depth)}
            {n.group.title}
          </option>
        ))}
    </select>
  );
}

export function EditDialog({ spec, model, selected, onQueue, onClose }: Props) {
  const ref = useRef<HTMLDialogElement>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const d = ref.current;
    if (d && !d.open) d.showModal();
  }, []);

  const ids = [...selected];
  const group = 'groupId' in spec ? model.groupById.get(spec.groupId) : undefined;
  const change = spec.kind === 'change' ? model.changeById.get(spec.changeId) : undefined;

  // field state, initialised from the loaded story
  const [title, setTitle] = useState(spec.kind === 'rename' ? (group?.group.title ?? '') : '');
  const [text, setText] = useState(spec.kind === 'rename' ? (group?.group.rationale ?? '') : spec.kind === 'change' ? (change?.reason ?? '') : '');
  const [tags, setTags] = useState(spec.kind === 'change' ? (change?.tags ?? []).join(' ') : '');
  const others = model.groupsInOrder.filter((n) => !('groupId' in spec) || n.group.id !== spec.groupId);
  const [target, setTarget] = useState(spec.kind === 'merge' ? (others[0]?.group.id ?? '') : spec.kind === 'move' ? '' : spec.kind === 'newGroup' ? (spec.parentId ?? '') : spec.kind === 'delete' ? '' : '');

  const close = () => ref.current?.close();

  const submit = (e: FormEvent) => {
    e.preventDefault();
    let built: Built;
    switch (spec.kind) {
      case 'rename':
        built = renameGroup(model, spec.groupId, { title, rationale: text });
        break;
      case 'merge':
        built = mergeGroups(model, spec.groupId, target);
        break;
      case 'delete':
        built = deleteGroup(model, spec.groupId, target === '' ? null : target);
        break;
      case 'move':
        built = moveChanges(model, ids, target === '' ? null : target);
        break;
      case 'newGroup':
        built = createGroup(model, { title, changeIds: ids, rationale: text, ...(target ? { parentId: target } : {}) });
        break;
      case 'split':
        built = splitGroup(model, ids, title);
        break;
      case 'change':
        built = updateChange(model, spec.changeId, { reason: text, tags });
        break;
    }
    if (!built.ok) {
      setError(built.error);
      return;
    }
    onQueue(built.op);
    close();
  };

  const heading = {
    rename: 'Rename group',
    merge: 'Merge into another group',
    delete: 'Delete group',
    move: 'Move selected changes',
    newGroup: 'New group from selection',
    split: 'Split from its group',
    change: 'Edit reason and tags',
  }[spec.kind];

  const needsSelection = (spec.kind === 'move' || spec.kind === 'newGroup' || spec.kind === 'split') && ids.length === 0;
  const splitCheck = spec.kind === 'split' ? splitPrecondition(model, ids) : null;
  const subject = group?.group.title;

  return (
    <dialog ref={ref} className="edit-dialog" aria-labelledby="edit-dialog-title" onClose={onClose}>
      <form onSubmit={submit} noValidate>
        <h2 id="edit-dialog-title">{heading}</h2>
        {subject && <p className="muted">Group: {subject}</p>}
        {spec.kind === 'newGroup' && ids.length === 0 && <p>Select cards first: a new group is made from the selected changes.</p>}
        {(spec.kind === 'move' || spec.kind === 'newGroup' || spec.kind === 'split') && ids.length > 0 && <p className="muted">{ids.length} selected</p>}
        {splitCheck && !splitCheck.ok && <p role="note">{splitCheck.reason}</p>}

        {(spec.kind === 'rename' || spec.kind === 'newGroup' || spec.kind === 'split') && (
          <label className="field">
            <span>Title</span>
            <input value={title} maxLength={TITLE_MAX} onChange={(e) => setTitle(e.target.value)} autoFocus />
          </label>
        )}
        {(spec.kind === 'rename' || spec.kind === 'newGroup') && (
          <label className="field">
            <span>Rationale</span>
            <textarea value={text} maxLength={TEXT_MAX} rows={4} onChange={(e) => setText(e.target.value)} />
          </label>
        )}
        {spec.kind === 'change' && (
          <>
            <label className="field">
              <span>Reason</span>
              <textarea value={text} maxLength={TEXT_MAX} rows={5} onChange={(e) => setText(e.target.value)} autoFocus />
            </label>
            <label className="field">
              <span>Tags (space or comma separated)</span>
              <input value={tags} onChange={(e) => setTags(e.target.value)} />
            </label>
          </>
        )}
        {spec.kind === 'merge' && (
          <label className="field">
            <span>Merge into</span>
            <GroupSelect id="edit-target" model={model} value={target} onChange={setTarget} exclude={spec.groupId} />
          </label>
        )}
        {spec.kind === 'delete' && (
          <label className="field">
            <span>Move its changes and child groups into</span>
            <GroupSelect id="edit-target" model={model} value={target} onChange={setTarget} exclude={spec.groupId} first={<option value="">Its parent group, or Ungrouped at the top level</option>} />
          </label>
        )}
        {spec.kind === 'move' && (
          <label className="field">
            <span>Move to</span>
            <GroupSelect id="edit-target" model={model} value={target} onChange={setTarget} first={<option value="">Ungrouped</option>} />
          </label>
        )}
        {spec.kind === 'newGroup' && (
          <label className="field">
            <span>Parent group</span>
            <GroupSelect id="edit-target" model={model} value={target} onChange={setTarget} first={<option value="">None (top level)</option>} />
          </label>
        )}

        {error && (
          <p role="alert" className="form-error">
            {error}
          </p>
        )}
        <div className="dialog-actions">
          <button type="button" onClick={close}>
            Cancel
          </button>
          <button type="submit" className="primary" disabled={needsSelection || (splitCheck !== null && !splitCheck.ok)}>
            Add to draft
          </button>
        </div>
      </form>
    </dialog>
  );
}
