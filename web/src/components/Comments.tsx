import { createContext, memo, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { fetchComments, postComments } from '../lib/api';
import { agoText, extendRange, indexThreads, mayRefresh, nextDelay, outdatedFor, parseComments, REACTIONS, spanOfThread, splitSuggestions, suggestionBlock, threadsAt, type CommentItem, type CommentsDoc, type LineRange, type Thread, type ThreadIndex } from '../lib/comments';
import { parseFlag, readPref, writePref } from '../lib/prefs';
import type { StoryRef } from '../lib/types';
import { CommentIcon } from './Icons';
import { Markdown } from './Markdown';

const KEY_SHOW = 'prtool.comments.show';

/* ---------- the provider: the document, refreshing, the composer, and every write through preview and confirm ---------- */

export interface Target {
  /** Names the file may be filed under (new and old path). */
  paths: readonly string[];
  /** The path sent to GitHub for this side. */
  path: string;
  side: 'LEFT' | 'RIGHT';
  from: number;
  to: number;
  /** The text of the selected lines, for a suggestion. */
  original: readonly string[];
}

interface WriteOpts {
  title: string;
  /** The exact text that will be posted, shown in the confirm step. */
  shown?: string;
}

interface Api {
  storyRef: StoryRef;
  doc: CommentsDoc | null;
  index: ThreadIndex;
  show: boolean;
  setShow: (on: boolean) => void;
  error: string | null;
  refreshing: boolean;
  refresh: () => void;
  agoText: string;
  composer: Target | null;
  openComposer: (t: Target) => void;
  closeComposer: () => void;
  /** Counts editors and composers that hold text (the silent refresh waits for them). */
  dirty: (id: string, on: boolean) => void;
  /** Preview, ask the reader to confirm, then post. Resolves true only when GitHub confirmed the write. */
  write: (fields: Record<string, unknown>, opts: WriteOpts) => Promise<boolean>;
  announce: (text: string) => void;
  pendingCount: number;
  viewer: string | null;
}

const Ctx = createContext<Api | null>(null);
export const useComments = (): Api | null => useContext(Ctx);

interface Confirm {
  fields: Record<string, unknown>;
  opts: WriteOpts;
  resolve: (ok: boolean) => void;
}

export function CommentsProvider({ storyRef, children }: { storyRef: StoryRef; children: ReactNode }) {
  const [doc, setDoc] = useState<CommentsDoc | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const [composer, setComposer] = useState<Target | null>(null);
  const [confirm, setConfirm] = useState<Confirm | null>(null);
  const [announced, setAnnounced] = useState('');
  const [show, setShowState] = useState(() => parseFlag(readPref(KEY_SHOW)) ?? true);
  const [now, setNow] = useState(() => Date.now());
  const dirtySet = useRef(new Set<string>());
  const busy = useRef(false);
  const failures = useRef(0);
  const throttled = useRef(false);
  const live = useRef(true);
  useEffect(() => () => void (live.current = false), []);

  const apply = useCallback((raw: unknown): boolean => {
    const d = parseComments(raw);
    if (!d) return false;
    setDoc(d);
    return true;
  }, []);

  const load = useCallback(
    async (fresh: boolean, silent: boolean) => {
      if (!silent) setRefreshing(true);
      const r = await fetchComments(storyRef, fresh);
      if (!live.current) return;
      setRefreshing(false);
      if (r.ok && apply(r.data)) {
        failures.current = 0;
        throttled.current = (r.data as { throttled?: boolean }).throttled === true;
        setError(null);
        setNow(Date.now());
      } else if (!r.ok) {
        failures.current += 1;
        // A silent failure is shown quietly; the comments already on screen stay.
        setError(r.message);
      }
    },
    [storyRef, apply],
  );
  // First the cache (nothing leaves the machine); the reader or the timer asks GitHub.
  useEffect(() => {
    void load(false, true);
  }, [load]);

  // The silent refresh: every minute, later after failures or throttling, never while hidden, editing or writing.
  useEffect(() => {
    let timer = 0;
    const schedule = (ms: number) => {
      timer = window.setTimeout(async () => {
        if (!live.current) return;
        if (!mayRefresh({ hidden: document.hidden, dirty: dirtySet.current.size, busy: busy.current })) return schedule(10_000);
        await load(true, true);
        schedule(nextDelay({ failures: failures.current, throttled: throttled.current }));
      }, ms);
    };
    schedule(nextDelay({ failures: 0, throttled: false }));
    return () => window.clearTimeout(timer);
  }, [load]);
  useEffect(() => {
    const t = window.setInterval(() => setNow(Date.now()), 15_000);
    return () => window.clearInterval(t);
  }, []);

  const index = useMemo(() => indexThreads(doc?.threads ?? []), [doc]);
  const setShow = useCallback((on: boolean) => {
    setShowState(on);
    writePref(KEY_SHOW, on ? '1' : '0');
  }, []);
  const dirty = useCallback((id: string, on: boolean) => {
    if (on) dirtySet.current.add(id);
    else dirtySet.current.delete(id);
  }, []);
  const write = useCallback((fields: Record<string, unknown>, opts: WriteOpts) => new Promise<boolean>((resolve) => setConfirm({ fields, opts, resolve })), []);

  const api = useMemo<Api>(
    () => ({
      storyRef,
      doc,
      index,
      show,
      setShow,
      error,
      refreshing,
      refresh: () => void load(true, false),
      agoText: agoText(doc?.fetchedAt ?? null, now),
      composer,
      openComposer: setComposer,
      closeComposer: () => setComposer(null),
      dirty,
      write,
      announce: setAnnounced,
      pendingCount: doc?.pending?.comments.length ?? 0,
      viewer: doc?.viewer ?? null,
    }),
    [storyRef, doc, index, show, setShow, error, refreshing, load, now, composer, dirty, write],
  );

  return (
    <Ctx.Provider value={api}>
      {children}
      <div className="sr-only" role="status" aria-live="polite">
        {announced}
      </div>
      {confirm && (
        <ConfirmDialog
          storyRef={storyRef}
          req={confirm}
          onBusy={(b) => void (busy.current = b)}
          onDone={(ok, fresh) => {
            if (ok) {
              if (fresh === null || !apply(fresh)) void load(true, true);
              setNow(Date.now());
              setAnnounced(`${confirm.opts.title}: done`);
            }
            confirm.resolve(ok);
            setConfirm(null);
          }}
        />
      )}
    </Ctx.Provider>
  );
}

/* ---------- the confirm step ---------- */

type Phase = { s: 'loading' } | { s: 'ready'; nonce: string; repo: string; number: number; login: string; summary: string } | { s: 'posting'; summary: string } | { s: 'error'; message: string; posted: false };

function ConfirmDialog({ storyRef, req, onBusy, onDone }: { storyRef: StoryRef; req: Confirm; onBusy: (b: boolean) => void; onDone: (ok: boolean, doc: unknown | null) => void }) {
  const [phase, setPhase] = useState<Phase>({ s: 'loading' });
  const root = useRef<HTMLDivElement>(null);
  const ref = { owner: storyRef.owner, repo: storyRef.repo, number: storyRef.number };
  useEffect(() => {
    let live = true;
    void postComments(ref, 'preview', req.fields).then((r) => {
      if (!live) return;
      if (!r.ok) return setPhase({ s: 'error', message: r.message, posted: false });
      const d = r.data as { nonce?: string; target?: { repo?: string; number?: number; login?: string }; summary?: string };
      if (typeof d.nonce !== 'string' || !d.target) return setPhase({ s: 'error', message: 'The server sent a preview the viewer could not read.', posted: false });
      setPhase({ s: 'ready', nonce: d.nonce, repo: String(d.target.repo ?? ''), number: Number(d.target.number ?? 0), login: String(d.target.login ?? ''), summary: String(d.summary ?? req.opts.title) });
    });
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  useEffect(() => {
    root.current?.querySelector<HTMLElement>('button.primary, button')?.focus();
  }, [phase.s]);
  const cancel = () => onDone(false, null);
  const confirm = async () => {
    if (phase.s !== 'ready') return;
    setPhase({ s: 'posting', summary: phase.summary });
    onBusy(true);
    const r = await postComments(ref, 'op', { ...req.fields, nonce: phase.nonce });
    onBusy(false);
    if (!r.ok) return setPhase({ s: 'error', message: r.message, posted: false });
    onDone(true, (r.data as { comments?: unknown }).comments ?? null);
  };
  const shown = req.opts.shown ?? (typeof req.fields['body'] === 'string' ? (req.fields['body'] as string) : '');
  return createPortal(
    <div className="cm-backdrop">
      <div
        ref={root}
        className="cm-dialog"
        role="dialog"
        aria-modal="true"
        aria-label={`Confirm: ${req.opts.title}`}
        onKeyDown={(e) => {
          if (e.key === 'Escape' && phase.s !== 'posting') {
            e.stopPropagation();
            cancel();
          }
          if (e.key === 'Tab') {
            const f = [...(root.current?.querySelectorAll<HTMLElement>('button:not([disabled])') ?? [])];
            if (f.length === 0) return;
            const first = f[0]!;
            const last = f[f.length - 1]!;
            if (e.shiftKey && document.activeElement === first) {
              e.preventDefault();
              last.focus();
            } else if (!e.shiftKey && document.activeElement === last) {
              e.preventDefault();
              first.focus();
            }
          }
        }}
      >
        <h2>{req.opts.title}</h2>
        {phase.s === 'loading' && <p role="status">Checking with GitHub…</p>}
        {(phase.s === 'ready' || phase.s === 'posting') && (
          <>
            <dl className="cm-target">
              <dt>Repository</dt>
              <dd>{phase.s === 'ready' ? phase.repo : `${storyRef.owner}/${storyRef.repo}`}</dd>
              <dt>Pull request</dt>
              <dd>#{phase.s === 'ready' ? phase.number : storyRef.number}</dd>
              {phase.s === 'ready' && (
                <>
                  <dt>Signed in as</dt>
                  <dd>{phase.login}</dd>
                </>
              )}
            </dl>
            <p>{phase.summary}</p>
            {shown && (
              <>
                <p className="muted">Exactly this text will be sent:</p>
                <pre className="cm-exact">{shown}</pre>
              </>
            )}
          </>
        )}
        {phase.s === 'error' && (
          <p role="alert" className="notice notice-error">
            {phase.message} Nothing was posted.
          </p>
        )}
        <div className="cm-actions">
          {(phase.s === 'ready' || phase.s === 'posting') && (
            <button type="button" className="primary" disabled={phase.s === 'posting'} onClick={() => void confirm()}>
              {phase.s === 'posting' ? 'Posting…' : 'Confirm and post to GitHub'}
            </button>
          )}{' '}
          <button type="button" disabled={phase.s === 'posting'} onClick={cancel}>
            {phase.s === 'error' ? 'Close' : 'Cancel'}
          </button>
        </div>
      </div>
    </div>,
    document.body,
  );
}

/* ---------- writing: the composer ---------- */

type ComposerKind = 'line' | 'reply' | 'conversation' | 'edit';

interface ComposerProps {
  id: string;
  kind: ComposerKind;
  initial?: string;
  /** Lines the comment is about (for the suggestion button). */
  original?: readonly string[];
  onSubmit: (body: string, pending: boolean) => Promise<boolean>;
  onCancel?: () => void;
  autoFocus?: boolean;
  submitLabel?: string;
}

/** Write and Preview tabs, a suggestion button, and the post buttons. The text stays until GitHub has confirmed the write. */
export function Composer({ id, kind, initial = '', original, onSubmit, onCancel, autoFocus, submitLabel }: ComposerProps) {
  const api = useComments();
  const [body, setBody] = useState(initial);
  const [tab, setTab] = useState<'write' | 'preview'>('write');
  const [busy, setBusy] = useState(false);
  const area = useRef<HTMLTextAreaElement>(null);
  useEffect(() => {
    api?.dirty(id, body.trim() !== '' && body !== initial);
    return () => api?.dirty(id, false);
  }, [api, id, body, initial]);
  useEffect(() => {
    if (autoFocus) area.current?.focus();
  }, [autoFocus]);
  if (!api) return null;
  const blank = body.trim() === '';
  const submit = async (pending: boolean) => {
    if (blank || busy) return;
    setBusy(true);
    const ok = await onSubmit(body, pending);
    setBusy(false);
    if (ok) {
      setBody('');
      onCancel?.();
    }
  };
  const suggest = () => {
    const el = area.current;
    const block = suggestionBlock(original ?? []);
    const at = el ? el.selectionStart : body.length;
    const next = `${body.slice(0, at)}${at > 0 && body[at - 1] !== '\n' ? '\n' : ''}${block}${body.slice(at)}`;
    setBody(next);
    setTab('write');
    requestAnimationFrame(() => area.current?.focus());
  };
  const reviewing = api.pendingCount > 0;
  const tabId = `${id}-tab`;
  return (
    <div className="cm-composer">
      <div className="cm-tabs" role="tablist" aria-label="Comment editor">
        <button type="button" role="tab" id={`${tabId}-write`} aria-selected={tab === 'write'} aria-controls={`${id}-panel`} onClick={() => setTab('write')}>
          Write
        </button>
        <button type="button" role="tab" id={`${tabId}-preview`} aria-selected={tab === 'preview'} aria-controls={`${id}-panel`} onClick={() => setTab('preview')}>
          Preview
        </button>
        <span className="spacer" />
        {kind === 'line' && original && original.length > 0 && tab === 'write' && (
          <button type="button" className="cm-suggest" title="Suggest a change to the selected lines" aria-label="Insert a suggestion for the selected lines" onClick={suggest}>
            ±
          </button>
        )}
      </div>
      <div id={`${id}-panel`} role="tabpanel" aria-labelledby={`${tabId}-${tab}`}>
        {tab === 'write' ? (
          <textarea
            ref={area}
            aria-label={kind === 'reply' ? 'Reply' : kind === 'conversation' ? 'Comment on the pull request' : kind === 'edit' ? 'Edit comment' : 'Comment on the selected lines'}
            rows={4}
            value={body}
            maxLength={65536}
            placeholder={kind === 'reply' ? 'Reply…' : 'Leave a comment'}
            onChange={(e) => setBody(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Escape' && onCancel) {
                e.stopPropagation();
                onCancel();
              }
              if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) {
                e.preventDefault();
                void submit(false);
              }
            }}
          />
        ) : (
          <div className="cm-preview" aria-live="polite">
            {blank ? <p className="muted">Nothing to preview</p> : <CommentBody body={body} original={original} />}
          </div>
        )}
      </div>
      <div className="cm-actions">
        {onCancel && (
          <button type="button" onClick={onCancel} disabled={busy}>
            Cancel
          </button>
        )}{' '}
        {kind === 'line' && (
          <>
            <button type="button" disabled={blank || busy} onClick={() => void submit(true)}>
              {reviewing ? 'Add review comment' : 'Start a review'}
            </button>{' '}
            <button type="button" className="primary" disabled={blank || busy} onClick={() => void submit(false)}>
              Add single comment
            </button>
          </>
        )}
        {kind !== 'line' && (
          <button type="button" className="primary" disabled={blank || busy} onClick={() => void submit(false)}>
            {submitLabel ?? (kind === 'reply' ? 'Reply' : kind === 'edit' ? 'Update comment' : 'Comment')}
          </button>
        )}
      </div>
    </div>
  );
}

/* ---------- reading: a comment ---------- */

/** Markdown through the allowlist renderer (https links only, no images); suggestion blocks as a diff against the original lines. */
export const CommentBody = memo(function CommentBody({ body, original }: { body: string; original?: readonly string[] | undefined }) {
  const parts = useMemo(() => splitSuggestions(body), [body]);
  return (
    <div className="cm-body">
      {parts.map((p, i) =>
        p.kind === 'text' ? (
          <Markdown key={i} source={p.text} />
        ) : (
          <div key={i} className="cm-suggestion">
            <p className="cm-suggestion-head">Suggested change</p>
            <pre className="cm-sug-diff" aria-label="Suggested change">
              {(original ?? []).map((l, j) => (
                <span key={`d${j}`} className="l l-del">
                  <span className="mk" aria-hidden="true">-</span>
                  <span className="code">{l}</span>
                </span>
              ))}
              {p.lines.map((l, j) => (
                <span key={`a${j}`} className="l l-add">
                  <span className="mk" aria-hidden="true">+</span>
                  <span className="code">{l}</span>
                </span>
              ))}
              {p.lines.length === 0 && <span className="muted cm-sug-empty">(removes the selected lines)</span>}
            </pre>
          </div>
        ),
      )}
    </div>
  );
});

const when = (iso: string): string => {
  const t = Date.parse(iso);
  return Number.isFinite(t) ? new Date(t).toLocaleString() : '';
};

export type Where = { kind: 'thread'; threadId: string } | { kind: 'conversation' };

export function CommentView({ c, where, original }: { c: CommentItem; where: Where; original?: readonly string[] | undefined }) {
  const api = useComments()!;
  const [editing, setEditing] = useState(false);
  const [menu, setMenu] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!menu) return;
    const away = (e: MouseEvent) => {
      if (!root.current?.contains(e.target as Node)) setMenu(false);
    };
    document.addEventListener('mousedown', away);
    return () => document.removeEventListener('mousedown', away);
  }, [menu]);
  const conv = where.kind === 'conversation';
  const op = (kind: 'edit' | 'delete') => (conv ? `conversation-${kind}` : c.pending ? `pending-${kind}` : kind);
  const edited = c.updatedAt && c.createdAt && c.updatedAt !== c.createdAt;
  const own = c.canUpdate || c.canDelete;
  return (
    <div className="cm-comment" ref={root} data-comment={c.id}>
      <div className="cm-head">
        <strong>{c.author}</strong>{' '}
        <span className="muted">{when(c.createdAt)}</span>
        {edited && <span className="muted"> · edited</span>}
        {c.pending && <span className="badge cm-pending">Pending</span>}
        <span className="spacer" />
        {own && (
          <span className="cm-menu-wrap">
            <button type="button" className="icon-btn" aria-haspopup="menu" aria-expanded={menu} aria-label="Comment actions" title="Comment actions" onClick={() => setMenu((m) => !m)}>
              …
            </button>
            {menu && (
              <ul className="cm-menu" role="menu" aria-label="Comment actions" onKeyDown={(e) => e.key === 'Escape' && (e.stopPropagation(), setMenu(false))}>
                {c.canUpdate && (
                  <li role="none">
                    <button type="button" role="menuitem" onClick={() => (setMenu(false), setEditing(true))}>
                      Edit
                    </button>
                  </li>
                )}
                {c.canDelete && (
                  <li role="none">
                    <button
                      type="button"
                      role="menuitem"
                      onClick={() => {
                        setMenu(false);
                        void api.write({ op: op('delete'), commentId: c.id }, { title: 'Delete comment', shown: c.body });
                      }}
                    >
                      Delete
                    </button>
                  </li>
                )}
              </ul>
            )}
          </span>
        )}
      </div>
      {editing ? (
        <Composer
          id={`edit-${c.id}`}
          kind="edit"
          initial={c.body}
          autoFocus
          original={original}
          onCancel={() => setEditing(false)}
          onSubmit={(body) => api.write({ op: op('edit'), commentId: c.id, body }, { title: 'Update comment' })}
        />
      ) : (
        <CommentBody body={c.body} original={original} />
      )}
      {!c.pending && <Reactions c={c} />}
    </div>
  );
}

function Reactions({ c }: { c: CommentItem }) {
  const api = useComments()!;
  const [pick, setPick] = useState(false);
  const toggle = (content: string, on: boolean) => void api.write({ op: on ? 'react-remove' : 'react-add', subjectId: c.id, content }, { title: on ? 'Remove reaction' : 'Add reaction', shown: '' });
  return (
    <div className="cm-reactions" role="group" aria-label="Reactions">
      {c.reactions
        .filter((r) => r.count > 0)
        .map((r) => {
          const info = REACTIONS.find((x) => x.content === r.content);
          if (!info) return null;
          return (
            <button key={r.content} type="button" className="cm-react" aria-pressed={r.viewerReacted} aria-label={`${info.label}, ${r.count}${r.viewerReacted ? ', you reacted' : ''}`} onClick={() => toggle(r.content, r.viewerReacted)}>
              <span aria-hidden="true">{info.emoji}</span> {r.count}
            </button>
          );
        })}
      <span className="cm-menu-wrap">
        <button type="button" className="cm-react" aria-haspopup="menu" aria-expanded={pick} aria-label="Add a reaction" title="Add a reaction" onClick={() => setPick((p) => !p)}>
          <span aria-hidden="true">☺</span>
        </button>
        {pick && (
          <div className="cm-picker" role="menu" aria-label="Reactions" onKeyDown={(e) => e.key === 'Escape' && (e.stopPropagation(), setPick(false))}>
            {REACTIONS.map((r) => {
              const mine = c.reactions.find((x) => x.content === r.content)?.viewerReacted ?? false;
              return (
                <button key={r.content} type="button" role="menuitemcheckbox" aria-checked={mine} aria-label={r.label} title={r.label} onClick={() => (setPick(false), toggle(r.content, mine))}>
                  {r.emoji}
                </button>
              );
            })}
          </div>
        )}
      </span>
    </div>
  );
}

/* ---------- a thread ---------- */

export function ThreadCard({ t, original }: { t: Thread; original?: readonly string[] | undefined }) {
  const api = useComments()!;
  const [open, setOpen] = useState(!t.resolved);
  const [replying, setReplying] = useState(false);
  useEffect(() => setOpen(!t.resolved), [t.resolved]);
  const span = spanOfThread(t);
  const lines = t.outdated ? `line ${t.originalLine ?? '?'}` : span && span.from !== span.to ? `lines ${span.from}-${span.to}` : `line ${span?.to ?? '?'}`;
  const first = t.comments[0]!;
  if (!open) {
    return (
      <div className="cm-thread resolved" role="group" aria-label={`Resolved conversation on ${t.path}, ${lines}`}>
        <button type="button" className="cm-collapsed" aria-expanded="false" onClick={() => setOpen(true)}>
          <span className="badge">Resolved</span> {first.author}: {first.body.split('\n')[0]!.slice(0, 80)} <span className="muted">Show conversation</span>
        </button>
      </div>
    );
  }
  return (
    <div className={`cm-thread${t.outdated ? ' outdated' : ''}`} role="group" aria-label={`Conversation on ${t.path}, ${lines}`} data-thread={t.id}>
      {t.resolved && (
        <p className="cm-thread-head">
          <span className="badge">Resolved</span>{' '}
          <button type="button" aria-expanded="true" onClick={() => setOpen(false)}>
            Hide conversation
          </button>
        </p>
      )}
      {t.outdated && <p className="cm-thread-head muted">Outdated: the lines this was on have changed ({t.path}, {lines}).</p>}
      {t.comments.map((c) => (
        <CommentView key={c.id} c={c} where={{ kind: 'thread', threadId: t.id }} original={original} />
      ))}
      <div className="cm-thread-foot">
        {replying ? (
          <Composer id={`reply-${t.id}`} kind="reply" autoFocus onCancel={() => setReplying(false)} onSubmit={(body) => api.write({ op: 'reply', threadId: t.id, body }, { title: 'Reply to conversation' })} />
        ) : (
          <button type="button" className="cm-reply" onClick={() => setReplying(true)}>
            Reply…
          </button>
        )}{' '}
        {t.canResolve && !t.resolved && (
          <button type="button" onClick={() => void api.write({ op: 'resolve', threadId: t.id }, { title: 'Resolve conversation', shown: '' })}>
            Resolve conversation
          </button>
        )}
        {t.canUnresolve && t.resolved && (
          <button type="button" onClick={() => void api.write({ op: 'unresolve', threadId: t.id }, { title: 'Unresolve conversation', shown: '' })}>
            Unresolve conversation
          </button>
        )}
      </div>
    </div>
  );
}

/* ---------- in the code: the gutter cell, thread rows, composer row ---------- */

export interface LineAnchor {
  paths: readonly string[];
  /** The path to send for a new comment on each side. */
  rightPath: string | null;
  leftPath: string | null;
  right: number | null;
  left: number | null;
  /** Whether a new comment can go here (the line is in the diff). */
  canAdd: boolean;
  textOf: (side: 'LEFT' | 'RIGHT', n: number) => string | undefined;
}

const dragStart: { current: { side: 'LEFT' | 'RIGHT'; n: number; path: string } | null } = { current: null };

/** A fixed-width cell: a comment icon where a conversation is anchored, a "+" on hover or focus where one can be started. */
export const CmCell = memo(function CmCell({ a }: { a: LineAnchor }) {
  const api = useComments();
  if (!api) return <span className="cm-cell" />;
  const side: 'LEFT' | 'RIGHT' = a.right !== null ? 'RIGHT' : 'LEFT';
  const n = (side === 'RIGHT' ? a.right : a.left) as number | null;
  const path = side === 'RIGHT' ? a.rightPath : a.leftPath;
  const threads = [...threadsAt(api.index, a.paths, 'RIGHT', a.right), ...threadsAt(api.index, a.paths, 'LEFT', a.left)];
  const first = threads[0];
  const text = first ? `${first.comments.length} ${first.comments.length === 1 ? 'comment' : 'comments'}${first.resolved ? ' (resolved)' : ''}` : '';
  const open = (e: React.MouseEvent<HTMLElement>) => {
    if (n === null || !path) return;
    const range = extendRange(api.composer && api.composer.side === side ? { side, n: api.composer.from } : null, { side, n }, e.shiftKey);
    api.openComposer(targetFor(a, path, range));
  };
  return (
    <span className="cm-cell">
      {api.show && first && (
        <button
          type="button"
          className="cm-glyph"
          aria-label={`Conversation: ${first.comments[0]!.author}, ${text}`}
          title={`${first.comments[0]!.author}: ${first.comments[0]!.body.split('\n')[0]!.slice(0, 80)} (${text})`}
          onClick={(e) => {
            const row = e.currentTarget.closest('.l')?.nextElementSibling;
            row?.querySelector<HTMLElement>('button, textarea')?.focus();
          }}
        >
          <CommentIcon />
        </button>
      )}
      {!first && a.canAdd && n !== null && path && (
        <button
          type="button"
          className="cm-add"
          data-n={n}
          data-side={side}
          data-path={path}
          aria-label={`Add a comment on ${side === 'RIGHT' ? 'line' : 'old line'} ${n}`}
          title="Add a comment (shift-click or drag to include more lines)"
          onMouseDown={(e) => {
            if (e.button === 0) dragStart.current = { side, n, path };
          }}
          onClick={open}
          onMouseUp={(e) => {
            const s = dragStart.current;
            dragStart.current = null;
            if (!s) return;
            const end = document.elementFromPoint(e.clientX, e.clientY)?.closest('.l')?.querySelector<HTMLElement>('.cm-add');
            if (!end || end === e.currentTarget || end.dataset['side'] !== s.side || end.dataset['path'] !== s.path) return;
            api.openComposer(targetFor(a, s.path, extendRange({ side: s.side, n: s.n }, { side: s.side, n: Number(end.dataset['n']) }, true)));
          }}
        >
          +
        </button>
      )}
    </span>
  );
});

function targetFor(a: LineAnchor, path: string, r: LineRange): Target {
  const original: string[] = [];
  for (let i = r.from; i <= r.to; i++) {
    const t = a.textOf(r.side, i);
    if (t !== undefined) original.push(t);
  }
  return { paths: a.paths, path, side: r.side, from: r.from, to: r.to, original: original.length === r.to - r.from + 1 ? original : [] };
}

/** Threads and the open composer that belong right under a line. */
export function LineRows({ a }: { a: LineAnchor }) {
  const api = useComments();
  if (!api || !api.show) return api && api.composer && composerHere(api.composer, a) ? <ComposerRow t={api.composer} /> : null;
  const threads = [...threadsAt(api.index, a.paths, 'RIGHT', a.right), ...threadsAt(api.index, a.paths, 'LEFT', a.left)];
  const c = api.composer;
  const here = c && composerHere(c, a);
  if (threads.length === 0 && !here) return null;
  return (
    <div className="cm-rows">
      {threads.map((t) => (
        <ThreadCard key={t.id} t={t} original={originalOf(t, a)} />
      ))}
      {here && <ComposerRow t={c} />}
    </div>
  );
}

const originalOf = (t: Thread, a: LineAnchor): string[] | undefined => {
  const span = spanOfThread(t);
  if (!span) return undefined;
  const out: string[] = [];
  for (let i = span.from; i <= span.to; i++) {
    const x = a.textOf(t.side, i);
    if (x === undefined) return undefined;
    out.push(x);
  }
  return out;
};

const composerHere = (c: Target, a: LineAnchor): boolean => c.paths.some((p) => a.paths.includes(p)) && (c.side === 'RIGHT' ? a.right === c.to : a.left === c.to) && a.canAdd;

function ComposerRow({ t }: { t: Target }) {
  const api = useComments()!;
  const label = t.from === t.to ? `line ${t.from}` : `lines ${t.from}-${t.to}`;
  return (
    <div className="cm-composer-row" role="group" aria-label={`New comment on ${t.path}, ${label}`}>
      <p className="cm-composer-head">Commenting on {t.side === 'LEFT' ? 'old ' : ''}{label}</p>
      <Composer
        id={`new-${t.path}-${t.side}-${t.from}-${t.to}`}
        kind="line"
        autoFocus
        original={t.original}
        onCancel={api.closeComposer}
        onSubmit={(body, pending) => api.write({ op: 'comment-line', path: t.path, side: t.side, line: t.to, ...(t.from !== t.to ? { startLine: t.from, startSide: t.side } : {}), body, ...(pending ? { pending: true } : {}) }, { title: pending ? 'Add review comment (pending)' : 'Add single comment' })}
      />
    </div>
  );
}

/** Outdated conversations of a file, in their own group under its header. */
export function OutdatedGroup({ paths }: { paths: readonly (string | null | undefined)[] }) {
  const api = useComments();
  const list = api && api.show ? outdatedFor(api.index, paths) : [];
  if (list.length === 0) return null;
  return (
    <details className="cm-outdated">
      <summary>
        Outdated conversations ({list.length})
      </summary>
      {list.map((t) => (
        <ThreadCard key={t.id} t={t} />
      ))}
    </details>
  );
}
