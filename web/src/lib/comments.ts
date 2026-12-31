/** GitHub review comments as the local server serves them (docs/design/github-comments.md). Parsed defensively: anything odd is dropped. */

export const REACTIONS = [
  { content: 'THUMBS_UP', emoji: '\u{1F44D}', label: 'thumbs up' },
  { content: 'THUMBS_DOWN', emoji: '\u{1F44E}', label: 'thumbs down' },
  { content: 'LAUGH', emoji: '\u{1F604}', label: 'laugh' },
  { content: 'HOORAY', emoji: '\u{1F389}', label: 'hooray' },
  { content: 'CONFUSED', emoji: '\u{1F615}', label: 'confused' },
  { content: 'HEART', emoji: '\u2764\uFE0F', label: 'heart' },
  { content: 'ROCKET', emoji: '\u{1F680}', label: 'rocket' },
  { content: 'EYES', emoji: '\u{1F440}', label: 'eyes' },
] as const;
export type ReactionContent = (typeof REACTIONS)[number]['content'];

export interface Reaction {
  content: string;
  count: number;
  viewerReacted: boolean;
}

export interface CommentItem {
  id: string;
  databaseId: number | null;
  author: string;
  body: string;
  createdAt: string;
  updatedAt: string;
  canUpdate: boolean;
  canDelete: boolean;
  pending: boolean;
  reactions: Reaction[];
}

export interface Thread {
  id: string;
  resolved: boolean;
  outdated: boolean;
  path: string;
  side: 'LEFT' | 'RIGHT';
  line: number | null;
  startLine: number | null;
  startSide: 'LEFT' | 'RIGHT' | null;
  originalLine: number | null;
  canResolve: boolean;
  canUnresolve: boolean;
  comments: CommentItem[];
}

export interface PendingComment {
  id: string;
  threadId: string;
  path: string;
  side: string;
  line: number | null;
  startLine: number | null;
  body: string;
}

export interface CommentsDoc {
  viewer: string | null;
  fetchedAt: string | null;
  truncated: boolean;
  threads: Thread[];
  conversation: CommentItem[];
  pending: { id: string; comments: PendingComment[] } | null;
  throttled: boolean;
  cacheDamaged: boolean;
}

const obj = (v: unknown): Record<string, unknown> | null => (v && typeof v === 'object' && !Array.isArray(v) ? (v as Record<string, unknown>) : null);
const str = (v: unknown, d = ''): string => (typeof v === 'string' ? v : d);
const num = (v: unknown): number | null => (typeof v === 'number' && Number.isInteger(v) && v > 0 ? v : null);
const side = (v: unknown): 'LEFT' | 'RIGHT' | null => (v === 'LEFT' || v === 'RIGHT' ? v : null);

export function parseComment(v: unknown): CommentItem | null {
  const o = obj(v);
  if (!o || typeof o['id'] !== 'string' || typeof o['body'] !== 'string') return null;
  const reactions = Array.isArray(o['reactions'])
    ? o['reactions'].flatMap((r): Reaction[] => {
        const x = obj(r);
        return x && typeof x['content'] === 'string' && typeof x['count'] === 'number' ? [{ content: x['content'], count: x['count'], viewerReacted: x['viewerReacted'] === true }] : [];
      })
    : [];
  return {
    id: o['id'],
    databaseId: typeof o['databaseId'] === 'number' ? o['databaseId'] : null,
    author: str(o['author'], 'ghost'),
    body: o['body'],
    createdAt: str(o['createdAt']),
    updatedAt: str(o['updatedAt']),
    canUpdate: o['canUpdate'] === true,
    canDelete: o['canDelete'] === true,
    pending: o['pending'] === true,
    reactions,
  };
}

export function parseComments(v: unknown): CommentsDoc | null {
  const o = obj(v);
  if (!o) return null;
  const threads = (Array.isArray(o['threads']) ? o['threads'] : []).flatMap((t): Thread[] => {
    const x = obj(t);
    const s = x ? side(x['side']) : null;
    if (!x || !s || typeof x['id'] !== 'string' || typeof x['path'] !== 'string') return [];
    const comments = (Array.isArray(x['comments']) ? x['comments'] : []).flatMap((c) => parseComment(c) ?? []);
    if (comments.length === 0) return [];
    return [
      {
        id: x['id'],
        resolved: x['resolved'] === true,
        outdated: x['outdated'] === true,
        path: x['path'],
        side: s,
        line: num(x['line']),
        startLine: num(x['startLine']),
        startSide: side(x['startSide']),
        originalLine: num(x['originalLine']),
        canResolve: x['canResolve'] === true,
        canUnresolve: x['canUnresolve'] === true,
        comments,
      },
    ];
  });
  const pr = obj(o['pendingReview']);
  const pending = pr && typeof pr['id'] === 'string'
    ? {
        id: pr['id'],
        comments: (Array.isArray(pr['comments']) ? pr['comments'] : []).flatMap((c): PendingComment[] => {
          const x = obj(c);
          return x && typeof x['id'] === 'string' ? [{ id: x['id'], threadId: str(x['threadId']), path: str(x['path']), side: str(x['side']), line: num(x['line']), startLine: num(x['startLine']), body: str(x['body']) }] : [];
        }),
      }
    : null;
  const viewer = obj(o['viewer']);
  return {
    viewer: viewer && typeof viewer['login'] === 'string' ? viewer['login'] : null,
    fetchedAt: typeof o['fetchedAt'] === 'string' ? o['fetchedAt'] : null,
    truncated: o['truncated'] === true,
    threads,
    conversation: (Array.isArray(o['conversation']) ? o['conversation'] : []).flatMap((c) => parseComment(c) ?? []),
    pending,
    throttled: o['throttled'] === true,
    cacheDamaged: o['cacheDamaged'] === true,
  };
}

/* ---------- where a thread belongs in the diff ---------- */

/** The last line a thread covers (its anchor) on its side; outdated threads have only their original line. */
export const anchorLine = (t: Thread): number | null => (t.outdated ? null : t.line);

export interface ThreadIndex {
  /** Current threads by `path|side|line`. */
  at: Map<string, Thread[]>;
  /** Threads whose anchor is gone from the current diff, grouped by file path. */
  outdated: Map<string, Thread[]>;
}

const key = (path: string, s: 'LEFT' | 'RIGHT', n: number) => `${path}|${s}|${n}`;

export function indexThreads(threads: readonly Thread[]): ThreadIndex {
  const at = new Map<string, Thread[]>();
  const outdated = new Map<string, Thread[]>();
  for (const t of threads) {
    const line = anchorLine(t);
    if (line === null) {
      outdated.set(t.path, [...(outdated.get(t.path) ?? []), t]);
      continue;
    }
    const k = key(t.path, t.side, line);
    at.set(k, [...(at.get(k) ?? []), t]);
  }
  return { at, outdated };
}

/** Threads anchored at a line. A deleted-side line may be filed under the file's old or new name. */
export function threadsAt(index: ThreadIndex, paths: readonly (string | null | undefined)[], s: 'LEFT' | 'RIGHT', n: number | null): readonly Thread[] {
  if (n === null) return [];
  const out: Thread[] = [];
  for (const p of new Set(paths.filter((x): x is string => !!x))) out.push(...(index.at.get(key(p, s, n)) ?? []));
  return out;
}

/** Outdated threads of a file, wherever it is shown. */
export const outdatedFor = (index: ThreadIndex, paths: readonly (string | null | undefined)[]): readonly Thread[] => [...new Set(paths.filter((x): x is string => !!x))].flatMap((p) => index.outdated.get(p) ?? []);

/** A thread, as the first and last line it spans. */
export const spanOfThread = (t: Thread): { from: number; to: number } | null => {
  const to = anchorLine(t);
  return to === null ? null : { from: t.startLine ?? to, to };
};

/* ---------- selecting lines to comment on ---------- */

export interface LineRange {
  side: 'LEFT' | 'RIGHT';
  from: number;
  to: number;
}

/** A click on "+" starts a range; shift-click or a drag to another line on the same side extends it (either direction). Another side starts afresh. */
export function extendRange(start: { side: 'LEFT' | 'RIGHT'; n: number } | null, to: { side: 'LEFT' | 'RIGHT'; n: number }, extend: boolean): LineRange {
  if (!extend || !start || start.side !== to.side) return { side: to.side, from: to.n, to: to.n };
  return { side: to.side, from: Math.min(start.n, to.n), to: Math.max(start.n, to.n) };
}

/* ---------- suggestions ---------- */

export type BodyPart = { kind: 'text'; text: string } | { kind: 'suggestion'; lines: string[] };

/** Splits a comment body at ```suggestion fences. Other fences stay in the text for the markdown renderer. */
export function splitSuggestions(body: string): BodyPart[] {
  const parts: BodyPart[] = [];
  const lines = body.replace(/\r\n/g, '\n').split('\n');
  let text: string[] = [];
  let i = 0;
  while (i < lines.length) {
    const open = /^(\s{0,3})(`{3,})suggestion\s*$/.exec(lines[i]!);
    if (open) {
      const fence = open[2]!;
      let j = i + 1;
      const sug: string[] = [];
      while (j < lines.length && !new RegExp(`^\\s{0,3}\`{${fence.length},}\\s*$`).test(lines[j]!)) sug.push(lines[j++]!);
      if (j < lines.length) {
        if (text.length) parts.push({ kind: 'text', text: text.join('\n') });
        text = [];
        parts.push({ kind: 'suggestion', lines: sug });
        i = j + 1;
        continue;
      }
    }
    text.push(lines[i]!);
    i++;
  }
  if (text.length) parts.push({ kind: 'text', text: text.join('\n') });
  return parts;
}

/** The suggestion block to insert for the selected lines. */
export const suggestionBlock = (lines: readonly string[]): string => `\`\`\`suggestion\n${lines.join('\n')}\n\`\`\``;

/* ---------- refreshing ---------- */

export const REFRESH_MS = 60_000;
export const MAX_BACKOFF_MS = 15 * 60_000;

export interface RefreshState {
  failures: number;
  throttled: boolean;
}

/** Wait before the next silent refresh: a minute, doubling per failure up to 15 minutes; twice as long while GitHub throttles. */
export function nextDelay(s: RefreshState): number {
  const base = REFRESH_MS * 2 ** Math.min(s.failures, 5);
  return Math.min(MAX_BACKOFF_MS, s.throttled ? Math.max(base, REFRESH_MS * 2) : base);
}

/** The silent refresh waits while the tab is hidden, an editor or composer has text, or a write is in flight. */
export const mayRefresh = (o: { hidden: boolean; dirty: number; busy: boolean }): boolean => !o.hidden && o.dirty === 0 && !o.busy;

export function agoText(fetchedAt: string | null, now: number): string {
  if (!fetchedAt) return 'not loaded yet';
  const t = Date.parse(fetchedAt);
  if (!Number.isFinite(t)) return 'updated at an unknown time';
  const s = Math.max(0, Math.round((now - t) / 1000));
  if (s < 5) return 'updated just now';
  if (s < 60) return `updated ${s}s ago`;
  const m = Math.floor(s / 60);
  return m < 60 ? `updated ${m}m ago` : `updated ${Math.floor(m / 60)}h ago`;
}
