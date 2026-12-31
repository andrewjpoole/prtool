import { useEffect, useId, useRef, useState } from 'react';
import { removePr } from '../lib/api';
import { confirmMatches, confirmString, outcomeOf, type PrRef, type RemoveOutcome } from '../lib/remove';

interface Props {
  pr: PrRef;
  /** Called after the PR is gone (removed, or it was already gone). */
  onDone: (outcome: Extract<RemoveOutcome, { kind: 'removed' | 'gone' }>) => void;
  onCancel: () => void;
}

/** Deleting a PR is final, so the reader types its name. A native modal dialog gives focus trapping, Escape and focus return. */
export function RemoveDialog({ pr, onDone, onCancel }: Props) {
  const ref = useRef<HTMLDialogElement>(null);
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const titleId = useId();
  const name = confirmString(pr);

  useEffect(() => {
    const d = ref.current;
    if (d && !d.open) d.showModal();
  }, []);

  const ok = confirmMatches(text, pr) && !busy;
  const submit = async () => {
    if (!ok) return;
    setBusy(true);
    setError(null);
    const out = outcomeOf(await removePr(pr, name));
    setBusy(false);
    if (out.kind === 'removed' || out.kind === 'gone') return onDone(out);
    setError(out.kind === 'mismatch' ? 'The server did not accept the confirmation text. Nothing was deleted.' : out.message);
  };

  return (
    <dialog
      ref={ref}
      className="dialog remove-dialog"
      aria-labelledby={titleId}
      onCancel={(e) => {
        e.preventDefault();
        if (!busy) onCancel();
      }}
      onClick={(e) => {
        if (e.target === e.currentTarget && !busy) onCancel();
      }}
    >
      <form
        method="dialog"
        onSubmit={(e) => {
          e.preventDefault();
          void submit();
        }}
      >
        <h2 id={titleId}>Delete {name}?</h2>
        <p>This permanently deletes everything prtool holds for this PR:</p>
        <ul>
          <li>the fetched snapshot</li>
          <li>its stories</li>
          <li>your review marks (reviewed hunks and line ranges)</li>
        </ul>
        <p>
          <strong>This cannot be undone.</strong> To review it again you need to fetch it again and make a new story.
        </p>
        <label>
          Type <code>{name}</code> to confirm
          <input type="text" value={text} onChange={(e) => setText(e.target.value)} autoComplete="off" autoCapitalize="off" spellCheck={false} className="confirm-input" aria-describedby={error ? `${titleId}-err` : undefined} />
        </label>
        {error && (
          <p role="alert" id={`${titleId}-err`} className="notice notice-error">
            {error}
          </p>
        )}
        <div className="dialog-actions">
          <button type="button" onClick={onCancel} disabled={busy}>
            Cancel
          </button>{' '}
          <button type="submit" className="danger" disabled={!ok}>
            {busy ? 'Deleting…' : 'Delete'}
          </button>
        </div>
      </form>
    </dialog>
  );
}
