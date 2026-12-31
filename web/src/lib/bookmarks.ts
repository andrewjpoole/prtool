import type { FileTarget } from './route';
import { filePath, storyPath } from './route';
import type { StoryRef } from './types';

/** A bookmark is a line or a range of lines in a file, for this reader only. */
export interface Bookmark {
  id: string;
  path: string;
  side: 'head' | 'base';
  repo: string | null;
  sha: string | null;
  from: number;
  to: number;
  label: string;
  note?: string;
  story?: string;
  createdAt: string;
}

export interface BmFile {
  path: string;
  side: string;
  repo: string | null;
  sha: string | null;
}

export const MAX_LABEL = 200;
export const MAX_NOTE = 2000;
export const MAX_BOOKMARKS = 200;

const str = (v: unknown, max: number): string | null => (typeof v === 'string' && v.length <= max ? v : null);
const int = (v: unknown): number | null => (typeof v === 'number' && Number.isSafeInteger(v) && v >= 1 ? v : null);

/** One bookmark from the server; anything unreadable is null. */
export function parseBookmark(v: unknown): Bookmark | null {
  if (!v || typeof v !== 'object') return null;
  const o = v as Record<string, unknown>;
  const id = str(o['id'], 200);
  const path = str(o['path'], 1000);
  const label = str(o['label'], 2000);
  const from = int(o['from']);
  const to = int(o['to']);
  const side = o['side'];
  if (!id || !path || label === null || from === null || to === null || to < from || (side !== 'head' && side !== 'base')) return null;
  const repo = o['repo'] === null || o['repo'] === undefined ? null : str(o['repo'], 200);
  const sha = o['sha'] === null || o['sha'] === undefined ? null : str(o['sha'], 80);
  if ((repo === null) !== (sha === null)) return null;
  const b: Bookmark = { id, path, side, repo, sha, from, to, label, createdAt: str(o['createdAt'], 100) ?? '' };
  const note = str(o['note'], 5000);
  if (note) b.note = note;
  const story = str(o['story'], 200);
  if (story) b.story = story;
  return b;
}

export function parseBookmarks(v: unknown): Bookmark[] {
  return Array.isArray(v) ? v.flatMap((x) => parseBookmark(x) ?? []) : [];
}

export const clip = (s: string, max: number): string => (s.length <= max ? s : `${s.slice(0, max - 1)}…`);

/** "path:from-to", or "path:n" for one line. */
export const rangeText = (path: string, from: number, to: number): string => `${path}:${from === to ? from : `${from}-${to}`}`;
export const defaultLabel = (path: string, from: number, to: number): string => clip(rangeText(path, from, to), MAX_LABEL);
export const linesLabel = (from: number, to: number): string => (from === to ? `line ${from}` : `lines ${from}-${to}`);

export const sameFile = (b: BmFile, f: BmFile): boolean => b.path === f.path && b.side === f.side && b.repo === f.repo && b.sha === f.sha;

/** The bookmark of exactly these lines, if any. */
export const findExact = (list: readonly Bookmark[], f: BmFile, from: number, to: number): Bookmark | undefined => list.find((b) => sameFile(b, f) && b.from === from && b.to === to);

/** Bookmarks of a file that start at a line (where the gutter shows the glyph). */
export const startingAt = (list: readonly Bookmark[], f: BmFile, n: number): Bookmark[] => list.filter((b) => b.from === n && sameFile(b, f));

/** An index for the gutter: the lookup is one map access per line. */
export function indexBookmarks(list: readonly Bookmark[]): (f: BmFile, n: number) => readonly Bookmark[] | undefined {
  const m = new Map<string, Bookmark[]>();
  for (const b of list) {
    const k = `${b.path}\u0000${b.side}\u0000${b.repo ?? ''}\u0000${b.sha ?? ''}\u0000${b.from}`;
    (m.get(k) ?? m.set(k, []).get(k)!).push(b);
  }
  return (f, n) => m.get(`${f.path}\u0000${f.side}\u0000${f.repo ?? ''}\u0000${f.sha ?? ''}\u0000${n}`);
}

export function fileTargetOf(b: Bookmark): FileTarget {
  const t: FileTarget = { path: b.path, side: b.side, from: b.from, to: b.to };
  if (b.repo !== null && b.sha !== null) {
    t.repo = b.repo;
    t.sha = b.sha;
  }
  return t;
}

/** The file view at the bookmarked lines, under the story file it was made in (or the one given). */
export function hrefOf(b: Bookmark, ref: StoryRef): string {
  return filePath({ ...ref, file: b.story ?? ref.file }, fileTargetOf(b));
}

/** The story page that jumps to the bookmark (?bm=<id>): the lines in the normal diff or file view. */
export function storyLinkOf(b: Bookmark, ref: StoryRef): string {
  return `${storyPath({ ...ref, file: b.story ?? ref.file })}?bm=${encodeURIComponent(b.id)}`;
}

/** The first non-empty line of a note, cut, for a list. */
export function noteSnippet(note: string | undefined, max = 80): string {
  const first = (note ?? '').split('\n').find((l) => l.trim()) ?? '';
  return clip(first.trim(), max);
}

/* ---------- requests, and the optimistic list ---------- */

export function addBody(f: BmFile & { side: 'head' | 'base' }, from: number, to: number, label: string, story: string): unknown {
  return { op: 'add', bookmark: { path: f.path, side: f.side, repo: f.repo, sha: f.sha, from, to, label, story } };
}

export const withAdded = (list: readonly Bookmark[], b: Bookmark): Bookmark[] => [...list, b];
export const withReplaced = (list: readonly Bookmark[], id: string, b: Bookmark): Bookmark[] => list.map((x) => (x.id === id ? b : x));
export const withoutId = (list: readonly Bookmark[], id: string): Bookmark[] => list.filter((x) => x.id !== id);
export function withPatched(list: readonly Bookmark[], id: string, patch: { label?: string; note?: string }): Bookmark[] {
  return list.map((x) => {
    if (x.id !== id) return x;
    const next: Bookmark = { ...x, ...(patch.label !== undefined ? { label: patch.label } : {}) };
    if (patch.note !== undefined) {
      if (patch.note) next.note = patch.note;
      else delete next.note;
    }
    return next;
  });
}

/** The bookmark inside a server answer ({bookmark, total}). */
export const bookmarkOf = (data: unknown): Bookmark | null => parseBookmark(data && typeof data === 'object' ? (data as Record<string, unknown>)['bookmark'] : null);

export interface PrBookmarks {
  id: string;
  owner: string;
  repo: string;
  number: number;
  title: string;
  bookmarks: Bookmark[];
}

/** GET /api/bookmarks, read defensively; PRs with nothing readable are dropped. */
export function parseAll(data: unknown): PrBookmarks[] {
  const prs = data && typeof data === 'object' ? (data as Record<string, unknown>)['prs'] : null;
  if (!Array.isArray(prs)) return [];
  const out: PrBookmarks[] = [];
  for (const p of prs) {
    if (!p || typeof p !== 'object') continue;
    const o = p as Record<string, unknown>;
    const owner = o['owner'];
    const repo = o['repo'];
    const number = o['number'];
    if (typeof owner !== 'string' || typeof repo !== 'string' || typeof number !== 'number' || !Array.isArray(o['bookmarks'])) continue;
    const bookmarks = parseBookmarks(o['bookmarks']);
    if (bookmarks.length === 0) continue;
    out.push({ id: `${owner}/${repo}#${number}`, owner, repo, number, title: typeof o['title'] === 'string' ? o['title'] : '', bookmarks });
  }
  return out;
}
