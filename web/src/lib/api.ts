import { parseSpans, type CodeFile, type Span } from './ranges';
import { apiFileUrl, apiRangesPath, apiReviewPath, apiStoryPath, type FileTarget } from './route';
import { removePath } from './remove';
import type { ReviewResponse, Scope, StoryPayload, StoryRef } from './types';

export type ApiError =
  | { kind: 'not-found' }
  | { kind: 'forbidden' }
  | { kind: 'invalid'; violations: string[] }
  | { kind: 'server'; status: number; message: string }
  | { kind: 'network'; message: string };

export type ApiResult<T> = { ok: true; data: T } | { ok: false; error: ApiError };

async function readJson(response: Response): Promise<unknown> {
  try {
    return await response.json();
  } catch {
    return undefined;
  }
}

function field(body: unknown, name: string): unknown {
  return body && typeof body === 'object' ? (body as Record<string, unknown>)[name] : undefined;
}

export function classify(status: number, body: unknown): ApiError {
  if (status === 404) return { kind: 'not-found' };
  if (status === 403) return { kind: 'forbidden' };
  if (status === 422 && field(body, 'error') === 'invalid') {
    const v = field(body, 'violations');
    const violations = Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : [];
    const message = field(body, 'message');
    if (violations.length === 0 && typeof message === 'string') violations.push(message);
    return { kind: 'invalid', violations };
  }
  const message = field(body, 'message');
  const error = field(body, 'error');
  return {
    kind: 'server',
    status,
    message: typeof message === 'string' ? message : typeof error === 'string' ? error : `HTTP ${status}`,
  };
}

async function request<T>(url: string, init?: RequestInit): Promise<ApiResult<T>> {
  let response: Response;
  try {
    response = await fetch(url, { credentials: 'same-origin', cache: 'no-store', ...init });
  } catch (e) {
    return { ok: false, error: { kind: 'network', message: e instanceof Error ? e.message : 'request failed' } };
  }
  const body = await readJson(response);
  if (!response.ok) return { ok: false, error: classify(response.status, body) };
  if (body === undefined) return { ok: false, error: { kind: 'server', status: response.status, message: 'the response was not JSON' } };
  return { ok: true, data: body as T };
}

export function fetchStories(): Promise<ApiResult<{ stories: StoryRef[] }>> {
  return request('/api/stories');
}

export function fetchStory(ref: StoryRef): Promise<ApiResult<StoryPayload>> {
  return request(apiStoryPath(ref));
}

export function postReview(ref: StoryRef, scope: Scope, key: string, to: boolean): Promise<ApiResult<ReviewResponse>> {
  return request(apiReviewPath(ref), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ scope, key, to }),
  });
}

export function describeError(error: ApiError): string {
  switch (error.kind) {
    case 'not-found':
      return 'Not found.';
    case 'forbidden':
      return 'Access refused. Open the login URL that `prtool serve` printed in this browser, then reload.';
    case 'invalid':
      return 'The story does not validate.';
    case 'server':
      return `The server reported an error (${error.status}): ${error.message}`;
    case 'network':
      return `Could not reach the server: ${error.message}`;
  }
}

/* ---------- files (code at a stop) ---------- */

export interface FileLine {
  n: number;
  text: string;
}

export interface FileData {
  path: string;
  side: string;
  repo: string | null;
  sha: string | null;
  totalLines: number;
  from: number;
  to: number;
  truncated: boolean;
  lines: FileLine[];
}

export type FileResult =
  | { kind: 'ok'; file: FileData }
  | { kind: 'not-fetched'; command: string }
  | { kind: 'error'; message: string };

const MAX_RESPONSE_LINES = 20_000;
const MAX_COMMAND_LENGTH = 2000;

/** Checks a 200 body from /api/file; anything unexpected is null (shown as an error, never half-rendered). */
export function parseFileBody(body: unknown): FileData | null {
  if (!body || typeof body !== 'object') return null;
  const b = body as Record<string, unknown>;
  const lines = b['lines'];
  if (typeof b['path'] !== 'string' || !Array.isArray(lines) || lines.length > MAX_RESPONSE_LINES) return null;
  const int = (v: unknown): v is number => typeof v === 'number' && Number.isInteger(v) && v >= 0;
  if (!int(b['totalLines']) || !int(b['from']) || !int(b['to'])) return null;
  const out: FileLine[] = [];
  for (const l of lines) {
    if (!l || typeof l !== 'object') return null;
    const n = (l as Record<string, unknown>)['n'];
    const text = (l as Record<string, unknown>)['text'];
    if (typeof n !== 'number' || !Number.isInteger(n) || n < 1 || typeof text !== 'string') return null;
    out.push({ n, text });
  }
  const str = (v: unknown) => (typeof v === 'string' ? v : null);
  return {
    path: b['path'],
    side: str(b['side']) ?? 'head',
    repo: str(b['repo']),
    sha: str(b['sha']),
    totalLines: b['totalLines'],
    from: b['from'],
    to: b['to'],
    truncated: b['truncated'] === true,
    lines: out,
  };
}

/** Makes a command from the server safe to show: one string, bounded, control and bidi characters replaced (it is only ever rendered as text). */
export function cleanCommand(v: unknown): string | null {
  if (typeof v !== 'string' || v.length === 0 || v.length > MAX_COMMAND_LENGTH) return null;
  // eslint-disable-next-line no-control-regex
  return v.replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029\u202a-\u202e\u2066-\u2069]/g, '\uFFFD');
}

/** Maps a /api/file response to a result. Pure, so the status handling is testable. */
export function classifyFile(status: number, body: unknown): FileResult {
  if (status >= 200 && status < 300) {
    const file = parseFileBody(body);
    return file ? { kind: 'ok', file } : { kind: 'error', message: 'The server sent a file the viewer could not read.' };
  }
  const st = field(body, 'status');
  if (status === 404 && st === 'not-fetched') {
    const command = cleanCommand(field(body, 'command'));
    return command ? { kind: 'not-fetched', command } : { kind: 'error', message: 'This file has not been fetched, and the server named no command.' };
  }
  if (status === 404) return { kind: 'error', message: 'There is no such file or snapshot on this machine.' };
  if (status === 400) return { kind: 'error', message: 'The server refused this file reference as not valid.' };
  if (status === 403) return { kind: 'error', message: describeError({ kind: 'forbidden' }) };
  if (status === 500 && st === 'cache-error') return { kind: 'error', message: 'The local file cache could not be read (it may be damaged). Fetch the file again.' };
  return { kind: 'error', message: `The server reported an error (${status}).` };
}

export async function fetchFile(
  ref: StoryRef,
  target: Pick<FileTarget, 'path' | 'side' | 'repo' | 'sha'>,
  window: { from: number; to: number } | null,
  signal?: AbortSignal,
): Promise<FileResult> {
  let response: Response;
  try {
    response = await fetch(apiFileUrl(ref, target, window), { credentials: 'same-origin', cache: 'no-store', ...(signal ? { signal } : {}) });
  } catch (e) {
    if (signal?.aborted) throw e;
    return { kind: 'error', message: `Could not reach the server: ${e instanceof Error ? e.message : 'request failed'}` };
  }
  return classifyFile(response.status, await readJson(response));
}

/* ---------- reviewed line ranges ---------- */

export interface RangesRequest extends CodeFile {
  op: 'mark' | 'unmark';
  from: number;
  to: number;
}

export interface RangesResponse extends CodeFile {
  totalLines: number;
  ranges: Span[];
  reviewedLines: number;
}

export type RangesFailure =
  | { kind: 'bad-request' }
  | { kind: 'limit-reached' }
  | { kind: 'not-fetched'; command: string | null }
  | { kind: 'not-found' }
  | { kind: 'forbidden' }
  | { kind: 'server'; status: number }
  | { kind: 'network'; message: string };

export type RangesResult = { ok: true; data: RangesResponse } | { ok: false; error: RangesFailure };

/** Maps a /ranges response to a result. Pure, so the status handling is testable. */
export function classifyRanges(status: number, body: unknown): RangesResult {
  if (status >= 200 && status < 300) {
    const path = field(body, 'path');
    const side = field(body, 'side');
    const repo = field(body, 'repo');
    const sha = field(body, 'sha');
    const total = field(body, 'totalLines');
    const ranges = field(body, 'ranges');
    if (typeof path !== 'string' || (side !== 'head' && side !== 'base') || !Array.isArray(ranges) || typeof total !== 'number') {
      return { ok: false, error: { kind: 'server', status } };
    }
    const reviewed = field(body, 'reviewedLines');
    return {
      ok: true,
      data: { path, side, repo: typeof repo === 'string' ? repo : null, sha: typeof sha === 'string' ? sha : null, totalLines: total, ranges: parseSpans(ranges), reviewedLines: typeof reviewed === 'number' ? reviewed : 0 },
    };
  }
  const st = field(body, 'status');
  if (status === 400 && st === 'limit-reached') return { ok: false, error: { kind: 'limit-reached' } };
  if (status === 400) return { ok: false, error: { kind: 'bad-request' } };
  if (status === 404 && st === 'not-fetched') return { ok: false, error: { kind: 'not-fetched', command: cleanCommand(field(body, 'command')) } };
  if (status === 404) return { ok: false, error: { kind: 'not-found' } };
  if (status === 403) return { ok: false, error: { kind: 'forbidden' } };
  return { ok: false, error: { kind: 'server', status } };
}

/** POST /api/review/<o>/<r>/<n>/ranges. The key (path, side, repo, sha) is exactly the one /api/file and the story report. */
export async function postRanges(ref: StoryRef, r: RangesRequest, signal?: AbortSignal): Promise<RangesResult> {
  const body: Record<string, unknown> = { op: r.op, path: r.path, side: r.side, from: r.from, to: r.to };
  if (r.repo !== null && r.sha !== null) {
    body['repo'] = r.repo;
    body['sha'] = r.sha;
  }
  let response: Response;
  try {
    response = await fetch(apiRangesPath(ref), {
      method: 'POST',
      credentials: 'same-origin',
      cache: 'no-store',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
      ...(signal ? { signal } : {}),
    });
  } catch (e) {
    return { ok: false, error: { kind: 'network', message: e instanceof Error ? e.message : 'request failed' } };
  }
  return classifyRanges(response.status, await readJson(response));
}

/* ---------- removing a PR ---------- */

export function removePr(ref: { owner: string; repo: string; number: number }, confirm: string): Promise<ApiResult<unknown>> {
  return request(removePath(ref), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ confirm }),
  });
}

/* ---------- bookmarks ---------- */

export const bookmarksPath = (ref: { owner: string; repo: string; number: number }): string => `/api/bookmarks/${ref.owner}/${ref.repo}/${ref.number}`;

export function postBookmarks(ref: { owner: string; repo: string; number: number }, body: unknown): Promise<ApiResult<unknown>> {
  return request(bookmarksPath(ref), { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
}

export function fetchAllBookmarks(): Promise<ApiResult<unknown>> {
  return request('/api/bookmarks');
}

/** A short, safe sentence for a failed bookmark request. */
export function describeBookmarkError(error: ApiError): string {
  if (error.kind === 'server' && error.status === 409) return 'Bookmark limit reached (200). Remove some bookmarks to add more.';
  if (error.kind === 'not-found') return 'That bookmark or PR no longer exists.';
  if (error.kind === 'forbidden') return 'Access refused. Open the login URL that `prtool serve` printed in this browser, then try again.';
  if (error.kind === 'network') return `Could not reach the server: ${error.message}`;
  if (error.kind === 'server' && error.status === 400) return 'The server refused that bookmark as invalid.';
  return 'The bookmark could not be saved. Try again.';
}
