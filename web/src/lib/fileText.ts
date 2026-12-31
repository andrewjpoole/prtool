import { fetchFile, type FileData } from './api';
import type { StoryRef } from './types';

export type FileText = { ok: true; lines: readonly string[]; total: number } | { ok: false; message: string };

const cache = new Map<string, Promise<FileText>>();
const PAGE = 5000;
const MAX_PAGES = 20;

/** The head (new) version of a file of the PR, line by line; read once and kept for the session. */
export function loadFileText(ref: StoryRef, path: string): Promise<FileText> {
  const key = `${ref.owner}/${ref.repo}/${ref.number}/${ref.file}|${path}`;
  let p = cache.get(key);
  if (!p) {
    p = (async (): Promise<FileText> => {
      let merged = null as FileData | null;
      for (let page = 0; page < MAX_PAGES; page++) {
        const from = merged ? merged.to + 1 : 1;
        const r = await fetchFile(ref, { path, side: 'head' }, page === 0 ? null : { from, to: from + PAGE - 1 });
        if (r.kind === 'not-fetched') return { ok: false, message: 'This file has not been fetched, so there are no more lines to show.' };
        if (r.kind !== 'ok') return { ok: false, message: r.message };
        merged = merged ? { ...merged, to: r.file.to, truncated: r.file.truncated, lines: merged.lines.concat(r.file.lines) } : r.file;
        if (!r.file.truncated) break;
      }
      if (!merged) return { ok: false, message: 'The file could not be read.' };
      const lines: string[] = [];
      for (const l of merged.lines) lines[l.n - 1] = l.text;
      return { ok: true, lines, total: merged.totalLines };
    })().then((r) => {
      if (!r.ok) cache.delete(key);
      return r;
    });
    cache.set(key, p);
  }
  return p;
}
