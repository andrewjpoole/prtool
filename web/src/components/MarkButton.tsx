import { memo } from 'react';

interface Props {
  complete: boolean;
  /** Nothing to mark. */
  empty?: boolean;
  /** Marking is off while edits are pending. */
  locked?: boolean;
  /** Names: what is being marked, e.g. "group". Empty for a card: "Mark reviewed" / "Unmark". */
  what?: string;
  onToggle: (to: boolean) => void;
  className?: string;
}

export const MarkButton = memo(function MarkButton({ complete, empty, locked, what, onToggle, className }: Props) {
  const label = complete ? (what ? `Unmark ${what}` : 'Unmark') : what ? `Mark ${what} reviewed` : 'Mark reviewed';
  return (
    <button
      type="button"
      className={`mark ${complete ? 'mark-on' : ''} ${className ?? ''}`}
      disabled={empty || locked}
      title={locked ? 'Apply or discard your edits first' : undefined}
      aria-pressed={complete}
      onClick={() => onToggle(!complete)}
    >
      {complete ? <span aria-hidden="true">✓ </span> : null}
      {label}
    </button>
  );
});

export function Counts({ done, total }: { done: number; total: number }) {
  return (
    <span className={`n ${total > 0 && done === total ? 'n-done' : ''}`} title={`${done} of ${total} reviewed`}>
      {done}/{total}
    </span>
  );
}
