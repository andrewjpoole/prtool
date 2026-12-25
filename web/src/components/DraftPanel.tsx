import { useState } from 'react';
import type { DraftEntry, PreviewFailure } from '../lib/preview';

export interface EditFailure {
  message: string;
  violations: string[];
}

interface Props {
  draft: readonly DraftEntry[];
  posting: boolean;
  loading: boolean;
  canApply: boolean;
  /** The preview was refused or could not be fetched. */
  previewFailure: PreviewFailure | null;
  /** Applying was refused. */
  failure: EditFailure | null;
  onRetry: () => void;
  onUndo: () => void;
  onDiscard: () => void;
  onApply: () => void;
}

export function DraftPanel({ draft, posting, loading, canApply, previewFailure, failure, onRetry, onUndo, onDiscard, onApply }: Props) {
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
          <p className="muted draft-note">
            The page shows a preview of these edits. Edits apply when you press Apply; the result opens as a new story file.
          </p>
          {loading && (
            <p className="muted draft-note" role="status">
              Updating preview…
            </p>
          )}
          {n === 0 ? (
            <p className="muted">No edits queued. Use the ⋯ menus on groups, or select cards.</p>
          ) : (
            <ol className="draft-list">
              {draft.map((op, i) => (
                <li key={i}>
                  <span>{op.text}</span>
                  {i === n - 1 && (
                    <button type="button" className="link-btn" aria-label="Remove last edit" onClick={onUndo} disabled={posting}>
                      Remove
                    </button>
                  )}
                </li>
              ))}
            </ol>
          )}
          {previewFailure && (
            <div role="alert" className="notice notice-error draft-error">
              <p>{previewFailure.message}</p>
              {previewFailure.violations.length > 0 && (
                <ul>
                  {previewFailure.violations.map((v, i) => (
                    <li key={i}>{v}</li>
                  ))}
                </ul>
              )}
              <p className="muted">
                {previewFailure.kind === 'refused'
                  ? 'The preview still shows your last good edits. Undo or discard the edit that broke it to apply.'
                  : 'The preview could not be updated.'}
              </p>
              {previewFailure.kind === 'network' && (
                <button type="button" onClick={onRetry}>
                  Retry preview
                </button>
              )}
            </div>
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
            <button type="button" className="primary" onClick={onApply} disabled={!canApply || posting}>
              {posting ? 'Applying…' : `Apply ${n} edit${n === 1 ? '' : 's'}`}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
