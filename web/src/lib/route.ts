import type { StoryRef } from './types';

export type Side = 'head' | 'base';

/** A code view target: one file, optionally in another repository at a pinned commit, with an optional highlighted line range. */
export interface FileTarget {
  path: string;
  side: Side;
  from?: number;
  to?: number;
  /** "owner/name" of another repository; always together with sha. */
  repo?: string;
  sha?: string;
}

export type Route =
  | { kind: 'index' }
  | { kind: 'story'; ref: StoryRef }
  | { kind: 'trail'; ref: StoryRef; tourId: string; step: number }
  | { kind: 'file'; ref: StoryRef; target: FileTarget }
  | { kind: 'unknown'; reason: string };

const NAME = '[A-Za-z0-9][A-Za-z0-9._-]{0,99}';
const FILE = '[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\.json';
const BASE = `(${NAME})/(${NAME})/([0-9]{1,9})/(${FILE})`;
const STORY = new RegExp(`^/s/${BASE}$`);
// Schema id: ^[A-Za-z][A-Za-z0-9_-]{0,63}$. A step index is a canonical number (no sign, no leading zero, at most 4 digits).
const TRAIL = new RegExp(`^/s/${BASE}/h/([A-Za-z][A-Za-z0-9_-]{0,63})/(0|[1-9][0-9]{0,3})$`);
const FILE_ROUTE = new RegExp(`^/f/${BASE}$`);

const REPO = /^[A-Za-z0-9][A-Za-z0-9._-]{0,99}\/[A-Za-z0-9._-]{1,100}$/;
const SHA = /^(?:[0-9a-f]{40}|[0-9a-f]{64})$/;
const LINES = /^([1-9][0-9]{0,8})(?:-([1-9][0-9]{0,8}))?$/;
// eslint-disable-next-line no-control-regex
const CONTROL = /[\u0000-\u001f\u007f-\u009f\u2028\u2029\u202a-\u202e\u2066-\u2069]/;

export const MAX_PATH_LENGTH = 400;

/** A repository path as the server accepts it: no leading or trailing slash, no empty, "." or ".." segment, no backslash, "?" or "#", no control or bidi character. */
export function isSafePath(path: string): boolean {
  if (path.length === 0 || path.length > MAX_PATH_LENGTH) return false;
  if (path.startsWith('/') || path.endsWith('/') || path.includes('\\') || path.includes('?') || path.includes('#')) return false;
  if (CONTROL.test(path)) return false;
  return path.split('/').every((s) => s !== '' && s !== '.' && s !== '..');
}

function refOf(m: RegExpExecArray): StoryRef | null {
  const [, owner, repo, number, file] = m;
  return owner && repo && number && file ? { owner, repo, number: Number(number), file } : null;
}

type Parsed<T> = { ok: true; value: T } | { ok: false; reason: string };

/** The query of a /f/ route. Strict: repeated keys, a bad side, bad lines or a half-given repository are errors. */
export function parseFileQuery(search: string): Parsed<FileTarget> {
  const params = new URLSearchParams(search);
  const one = (name: string): string | null | 'dup' => {
    const all = params.getAll(name);
    return all.length > 1 ? 'dup' : (all[0] ?? null);
  };
  for (const name of ['path', 'side', 'lines', 'repo', 'sha']) if (one(name) === 'dup') return { ok: false, reason: `The "${name}" parameter is given more than once.` };
  const path = one('path') as string | null;
  if (path === null) return { ok: false, reason: 'The address names no file (the "path" parameter is missing).' };
  if (!isSafePath(path)) return { ok: false, reason: 'The file path in the address is not valid.' };
  const sideRaw = one('side') as string | null;
  if (sideRaw !== null && sideRaw !== 'head' && sideRaw !== 'base') return { ok: false, reason: 'The side must be "head" or "base".' };
  const target: FileTarget = { path, side: sideRaw === 'base' ? 'base' : 'head' };
  const linesRaw = one('lines') as string | null;
  if (linesRaw !== null) {
    const m = LINES.exec(linesRaw);
    const a = m?.[1] ? Number(m[1]) : NaN;
    const b = m?.[2] ? Number(m[2]) : a;
    if (!m || !(a <= b)) return { ok: false, reason: 'The line range must look like "10-24" or "10".' };
    target.from = a;
    target.to = b;
  }
  const repo = one('repo') as string | null;
  const sha = one('sha') as string | null;
  if (repo !== null || sha !== null) {
    if (repo === null || sha === null) return { ok: false, reason: 'A file in another repository needs both "repo" and "sha".' };
    if (!REPO.test(repo)) return { ok: false, reason: 'The repository must look like "owner/name".' };
    if (!SHA.test(sha)) return { ok: false, reason: 'The commit must be a full lower-case hex sha.' };
    if (target.side === 'base') return { ok: false, reason: 'A file in another repository has no base side.' };
    target.repo = repo;
    target.sha = sha;
  }
  return { ok: true, value: target };
}

export function parseRoute(pathname: string, search = ''): Route {
  if (pathname === '/' || pathname === '') return { kind: 'index' };
  let m = STORY.exec(pathname);
  if (m) {
    const ref = refOf(m);
    if (ref) return { kind: 'story', ref };
  }
  m = TRAIL.exec(pathname);
  if (m) {
    const ref = refOf(m);
    const tourId = m[5];
    const step = m[6];
    if (ref && tourId && step) return { kind: 'trail', ref, tourId, step: Number(step) };
  }
  m = FILE_ROUTE.exec(pathname);
  if (m) {
    const ref = refOf(m);
    if (ref) {
      const q = parseFileQuery(search);
      return q.ok ? { kind: 'file', ref, target: q.value } : { kind: 'unknown', reason: q.reason };
    }
  }
  return { kind: 'unknown', reason: 'There is no page at this address.' };
}

export function storyPath(ref: StoryRef): string {
  return `/s/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}

export function trailPath(ref: StoryRef, tourId: string, step: number): string {
  return `${storyPath(ref)}/h/${tourId}/${step}`;
}

export function filePath(ref: StoryRef, target: FileTarget): string {
  const p = new URLSearchParams();
  p.set('path', target.path);
  p.set('side', target.side);
  if (target.from !== undefined) p.set('lines', target.to !== undefined && target.to !== target.from ? `${target.from}-${target.to}` : String(target.from));
  if (target.repo !== undefined && target.sha !== undefined) {
    p.set('repo', target.repo);
    p.set('sha', target.sha);
  }
  return `/f/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}?${p.toString()}`;
}

export function apiStoryPath(ref: StoryRef): string {
  return `/api/story/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}

export function apiReviewPath(ref: StoryRef): string {
  return `/api/review/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}

/** POST /api/review/<o>/<r>/<n>/ranges: the reviewed line ranges of the whole PR (not per story file). */
export function apiRangesPath(ref: StoryRef): string {
  return `/api/review/${ref.owner}/${ref.repo}/${ref.number}/ranges`;
}

/** GET /api/file/<o>/<r>/<n>; a window (from/to) is optional, the whole file otherwise. */
export function apiFileUrl(ref: StoryRef, target: Pick<FileTarget, 'path' | 'side' | 'repo' | 'sha'>, window?: { from: number; to: number } | null): string {
  const p = new URLSearchParams();
  p.set('path', target.path);
  p.set('side', target.side);
  if (target.repo !== undefined && target.sha !== undefined) {
    p.set('repo', target.repo);
    p.set('sha', target.sha);
  }
  if (window) {
    p.set('from', String(window.from));
    p.set('to', String(window.to));
  }
  return `/api/file/${ref.owner}/${ref.repo}/${ref.number}?${p.toString()}`;
}
