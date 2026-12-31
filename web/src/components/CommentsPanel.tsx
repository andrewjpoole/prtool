import { useEffect, useRef, useState } from 'react';
import { Composer, CommentBody, useComments } from './Comments';
import { CommentView } from './Comments';

/** Header controls: show or hide the comments, refresh (with how old they are), and the review bar. */
export function CommentsBar() {
  const api = useComments();
  const [dialog, setDialog] = useState(false);
  if (!api) return null;
  return (
    <>
      <button type="button" className="toggle-btn" aria-pressed={api.show} onClick={() => api.setShow(!api.show)} title="Show conversations and the comment markers in the code">
        Comments
      </button>
      <span className="cm-refresh">
        <button type="button" onClick={api.refresh} disabled={api.refreshing} aria-label="Refresh comments from GitHub" title="Refresh comments from GitHub">
          {api.refreshing ? 'Refreshing…' : 'Refresh'}
        </button>{' '}
        <span className="muted" role="status" aria-live="off" title={api.error ?? undefined}>
          {api.error ? 'could not refresh' : api.agoText}
        </span>
      </span>
      <button type="button" className="cm-review-btn" onClick={() => setDialog(true)} disabled={api.pendingCount === 0 && !api.viewer} title="Finish your review">
        Review{api.pendingCount > 0 ? ` (${api.pendingCount} pending)` : ''}
      </button>
      {dialog && <SubmitReview onClose={() => setDialog(false)} />}
    </>
  );
}

function SubmitReview({ onClose }: { onClose: () => void }) {
  const api = useComments()!;
  const [event, setEvent] = useState<'COMMENT' | 'APPROVE' | 'REQUEST_CHANGES'>('COMMENT');
  const [body, setBody] = useState('');
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);
  const root = useRef<HTMLDivElement>(null);
  useEffect(() => {
    api.dirty('submit-review', body.trim() !== '');
    return () => api.dirty('submit-review', false);
  }, [api, body]);
  useEffect(() => {
    root.current?.querySelector<HTMLElement>('textarea')?.focus();
  }, []);
  const submit = async () => {
    setBusy(true);
    setFailure(null);
    const r = await api.write({ op: 'review-submit', event, ...(body.trim() ? { body } : {}) }, { title: 'Submit review' });
    setBusy(false);
    if (r.ok) onClose();
    else setFailure(r.message);
  };
  const pending = api.doc?.pending?.comments ?? [];
  return (
    <div className="cm-backdrop">
      <div ref={root} className="cm-dialog" role="dialog" aria-modal="true" aria-label="Finish your review" onKeyDown={(e) => e.key === 'Escape' && !busy && (e.stopPropagation(), onClose())}>
        <h2>Finish your review</h2>
        <label className="cm-field">
          Review summary (optional)
          <textarea rows={4} value={body} maxLength={65536} onChange={(e) => setBody(e.target.value)} />
        </label>
        <fieldset className="cm-events">
          <legend>Review type</legend>
          {(
            [
              ['COMMENT', 'Comment', 'Submit general feedback without explicit approval.'],
              ['APPROVE', 'Approve', 'Submit feedback and approve merging these changes.'],
              ['REQUEST_CHANGES', 'Request changes', 'Submit feedback that must be addressed before merging.'],
            ] as const
          ).map(([v, name, help]) => (
            <label key={v}>
              <input type="radio" name="review-event" checked={event === v} onChange={() => setEvent(v)} /> <strong>{name}</strong> <span className="muted">{help}</span>
            </label>
          ))}
        </fieldset>
        <p className="muted">{pending.length === 0 ? 'No pending comments.' : `${pending.length} pending ${pending.length === 1 ? 'comment' : 'comments'} will be submitted with this review.`}</p>
        {busy && (
          <p className="muted" role="status">
            Posting…
          </p>
        )}
        {failure && (
          <p role="alert" className="notice notice-error">
            {failure} Nothing was posted.
          </p>
        )}
        <div className="cm-actions">
          <button type="button" className="primary" disabled={busy} onClick={() => void submit()}>
            Submit review
          </button>{' '}
          <button type="button" disabled={busy} onClick={onClose}>
            Cancel
          </button>
        </div>
      </div>
    </div>
  );
}

/** The conversation of the pull request, above the files. */
export function ConversationSection() {
  const api = useComments();
  if (!api || !api.doc) return null;
  const list = api.doc.conversation;
  return (
    <details className="cm-conversation" open={list.length > 0}>
      <summary>
        Conversation <span className="n">({list.length})</span>
      </summary>
      {api.doc.truncated && <p className="notice">GitHub has more comments than this view loads (100 per list).</p>}
      {list.map((c) => (
        <CommentView key={c.id} c={c} where={{ kind: 'conversation' }} />
      ))}
      <Composer id="conversation-new" kind="conversation" onSubmit={(body) => api.write({ op: 'conversation-add', body }, { title: 'Add comment to the pull request' })} />
    </details>
  );
}

export { CommentBody };
