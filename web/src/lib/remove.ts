import type { ApiResult } from './api';
import type { StoryRef } from './types';

export type PrRef = Pick<StoryRef, 'owner' | 'repo' | 'number'>;

/** What the reader types to confirm a removal: exactly owner/repo#n. */
export const confirmString = (r: PrRef): string => `${r.owner}/${r.repo}#${r.number}`;

/** Exact match, apart from spaces at either end (a paste often brings them). Case matters. */
export const confirmMatches = (input: string, r: PrRef): boolean => input.trim() === confirmString(r);

export const removePath = (r: PrRef): string => `/api/pr/${encodeURIComponent(r.owner)}/${encodeURIComponent(r.repo)}/${r.number}/remove`;

export interface RemoveResult {
  snapshot: boolean;
  stories: number;
  reviews: boolean;
}

/** One row per PR; each PR has one or more story files. */
export interface PrGroup {
  key: string;
  ref: PrRef;
  files: StoryRef[];
}

export function groupByPr(stories: readonly StoryRef[]): PrGroup[] {
  const map = new Map<string, PrGroup>();
  for (const s of stories) {
    const key = confirmString(s);
    const g = map.get(key) ?? { key, ref: { owner: s.owner, repo: s.repo, number: s.number }, files: [] };
    g.files.push(s);
    map.set(key, g);
  }
  return [...map.values()];
}

/** Reads a 200 body defensively. */
export function parseRemoved(body: unknown): RemoveResult {
  const r = body && typeof body === 'object' ? ((body as Record<string, unknown>)['removed'] as Record<string, unknown> | undefined) : undefined;
  return {
    snapshot: r?.['snapshot'] === true,
    stories: typeof r?.['stories'] === 'number' ? r['stories'] : 0,
    reviews: r?.['reviews'] === true,
  };
}

export type RemoveOutcome =
  | { kind: 'removed'; result: RemoveResult }
  | { kind: 'gone' }
  | { kind: 'mismatch' }
  | { kind: 'error'; message: string };

export function outcomeOf(res: ApiResult<unknown>): RemoveOutcome {
  if (res.ok) return { kind: 'removed', result: parseRemoved(res.data) };
  const e = res.error;
  if (e.kind === 'not-found') return { kind: 'gone' };
  if (e.kind === 'server' && e.status === 409) return { kind: 'mismatch' };
  if (e.kind === 'forbidden') return { kind: 'error', message: 'Access refused. Open the login URL that `prtool serve` printed in this browser, then try again.' };
  if (e.kind === 'network') return { kind: 'error', message: `Could not reach the server: ${e.message}` };
  if (e.kind === 'server') return { kind: 'error', message: e.status === 400 ? 'The server refused the request as invalid.' : `The server reported an error (${e.status}). Nothing was confirmed as removed; reload to see what is left.` };
  return { kind: 'error', message: 'The request failed.' };
}
