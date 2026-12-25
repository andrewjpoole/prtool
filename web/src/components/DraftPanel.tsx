import { useState } from 'react';
import { describeOp, type EditOp } from '../lib/edit';
import type { Model } from '../lib/model';

export interface EditFailure {
  message: string;
  violations: string[];
}

interface Props {
  model: Model;
  draft: readonly EditOp[];
  posting: boolean;
  failure: EditFailure | null;
  onUndo: () => void;
  onDiscard: () => void;
  onApply: () => void;
}

export function DraftPanel({ model, draft, posting, failure, onUndo, onDiscard, onApply }: Props) {
  const [open, setOpen] = useState(true);
  const n = draft.length;
  return (
    <section className="draft" aria-label="Draft edits">
      <button type="button" className="draft-head" aria-expanded={open} onClick={() => setOpen((o) => !o)}>
        <span>Draft</span> <span className="badge" aria-label={`${n} queued edits`}>{n}</span>
        <span className="spacer" />
        <span aria-hidden="true">{open ? '▾' : '▴'}</span>
      </button>
      {open && (
        <div className="draft-body">
          <p className="muted draft-note">Edits apply when you press Apply; the result opens as a new story file.</p>
          {n === 0 ? (
            <p className="muted">No edits queued. Use the ⋯ menus on groups, or select cards.</p>
          ) : (
            <ol className="draft-list">
              {draft.map((op, i) => (
                <li key={i}>
                  <span>{describeOp(op, model)}</span>
                  {i === n - 1 && (
                    <button type="button" className="link-btn" aria-label="Remove last edit" onClick={onUndo} disabled={posting}>
                      Remove
                    </button>
                  )}
                </li>
              ))}
            </ol>
          )}
          {failure && (
            <div role="alert" className="notice notice-error draft-error">
              <p>{failure.message}</p>
              {failure.violations.length > 0 && (
                <ul>
                  {failure.violations.map((v, i) => (
                    <li key={i}>{v}</li>
                  ))}
                </ul>
              )}
              <p className="muted">Your draft is kept. Remove or change an edit and apply again.</p>
            </div>
          )}
          <div className="draft-actions">
            <button type="button" onClick={onUndo} disabled={n === 0 || posting}>
              Undo last
            </button>
            <button type="button" onClick={onDiscard} disabled={n === 0 || posting}>
              Discard all
            </button>
            <span className="spacer" />
            <button type="button" className="primary" onClick={onApply} disabled={n === 0 || posting}>
              {posting ? 'Applying…' : `Apply ${n} edit${n === 1 ? '' : 's'}`}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
