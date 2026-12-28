/**
 * "Seen" marks for rabbit-hole stops: step indexes only (never code or text), local to this browser.
 * The key names the PR, the diff fingerprint and the trail, so a changed PR or a rewritten trail starts clean.
 */

export interface StorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export const MAX_STEPS = 10_000;

export function seenKey(pr: { owner: string; repo: string; number: number }, fingerprint: string, tourId: string): string {
  return `prtool.seen.${pr.owner}/${pr.repo}#${pr.number}.${fingerprint}.${tourId}`;
}

/** A stored value: comma-separated non-negative integers below the step count. Anything else is ignored. */
export function parseSeen(raw: string | null | undefined, stepCount: number): Set<number> {
  const out = new Set<number>();
  if (typeof raw !== 'string' || raw.length > 100_000) return out;
  for (const part of raw.split(',')) {
    if (!/^(0|[1-9][0-9]{0,8})$/.test(part)) continue;
    const n = Number(part);
    if (n < Math.min(stepCount, MAX_STEPS)) out.add(n);
  }
  return out;
}

export function serializeSeen(seen: ReadonlySet<number>): string {
  return [...seen].sort((a, b) => a - b).join(',');
}

function defaultStorage(): StorageLike | null {
  try {
    return typeof window === 'undefined' ? null : window.localStorage;
  } catch {
    return null;
  }
}

export function readSeen(key: string, stepCount: number, storage: StorageLike | null = defaultStorage()): Set<number> {
  try {
    return parseSeen(storage?.getItem(key), stepCount);
  } catch {
    return new Set();
  }
}

/** Returns false when the mark could not be stored (it then lasts for this page only). */
export function writeSeen(key: string, seen: ReadonlySet<number>, storage: StorageLike | null = defaultStorage()): boolean {
  try {
    if (!storage) return false;
    storage.setItem(key, serializeSeen(seen));
    return true;
  } catch {
    return false;
  }
}

export function withSeen(seen: ReadonlySet<number>, index: number, to: boolean): Set<number> {
  const next = new Set(seen);
  if (to) next.add(index);
  else next.delete(index);
  return next;
}
