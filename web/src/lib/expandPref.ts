import { useSyncExternalStore } from 'react';
import { readPref, writePref } from './prefs';

/** Files shown whole (not only the changed areas), remembered in this browser: a JSON array of paths. */
export const KEY_EXPAND = 'prtool.expand';
const MAX = 500;

export function parseExpanded(raw: string | null | undefined): string[] {
  if (typeof raw !== 'string' || raw.length > 200_000) return [];
  try {
    const v: unknown = JSON.parse(raw);
    return Array.isArray(v) ? v.filter((p): p is string => typeof p === 'string' && p.length > 0 && p.length <= 400).slice(-MAX) : [];
  } catch {
    return [];
  }
}

let current: ReadonlySet<string> | null = null;
const listeners = new Set<() => void>();

const load = (): ReadonlySet<string> => (current ??= new Set(parseExpanded(readPref(KEY_EXPAND))));

export function setExpandedFile(path: string, on: boolean): void {
  const next = new Set(load());
  if (on) {
    next.delete(path);
    next.add(path);
  } else next.delete(path);
  current = next;
  writePref(KEY_EXPAND, JSON.stringify([...next].slice(-MAX)));
  listeners.forEach((l) => l());
}

/** Test hook: forget the cached copy so the next read comes from storage. */
export const resetExpandedCache = (): void => {
  current = null;
};

export function useExpandedFile(path: string): boolean {
  return useSyncExternalStore(
    (cb) => {
      listeners.add(cb);
      return () => listeners.delete(cb);
    },
    () => load().has(path),
  );
}
