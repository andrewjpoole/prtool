import { effectiveAnchor } from './trail';
import type { StoryComment, Tour } from './types';

/** One rabbit-hole stop that starts at a line of some file. */
export interface MarkerStop {
  tourId: string;
  tourTitle: string;
  /** 0-based index of the stop in its trail. */
  step: number;
}

export interface MarkerIndex {
  /** view key -> first line of the anchor -> the stops that start there. */
  lines: ReadonlyMap<string, ReadonlyMap<number, readonly MarkerStop[]>>;
  /** file (repo and path) -> the trails that visit that file (on any side), in story order. */
  files: ReadonlyMap<string, readonly { id: string; title: string }[]>;
}

/**
 * The key a code view and an anchor share. A file of the PR repo (touched, or cached at the head commit) has an empty repo and sha;
 * a file of another repository carries its lower-case `owner/repo` and its commit.
 */
export function viewKey(side: 'head' | 'base', repo: string | null, sha: string | null, path: string): string {
  return JSON.stringify([side, repo ? repo.toLowerCase() : '', repo && sha ? sha.toLowerCase() : '', path]);
}

/** The view key for a file the server reports (repo/sha as in /api/file): the PR repo's own files fold to the empty repo. */
export function viewKeyOfFile(f: { path: string; side: 'head' | 'base'; repo: string | null; sha: string | null }, prRepo: string): string {
  return f.repo && f.repo.toLowerCase() !== prRepo.toLowerCase() ? viewKey(f.side, f.repo, f.sha, f.path) : viewKey(f.side, null, null, f.path);
}

/** Files are told apart by repository (empty for the PR repo) and path, whatever the side. */
export function fileId(repo: string | null | undefined, path: string): string {
  return JSON.stringify([repo ? repo.toLowerCase() : '', path]);
}

export function buildMarkers(tours: readonly Tour[], comments: ReadonlyMap<string, StoryComment>): MarkerIndex {
  const lines = new Map<string, Map<number, MarkerStop[]>>();
  const files = new Map<string, { id: string; title: string }[]>();
  for (const tour of tours) {
    tour.steps.forEach((step, i) => {
      const a = effectiveAnchor(step, comments);
      if (!a) return;
      const id = fileId(a.source ? `${a.source.owner}/${a.source.repo}` : null, a.path);
      const inFile = files.get(id) ?? [];
      if (!inFile.some((t) => t.id === tour.id)) inFile.push({ id: tour.id, title: tour.title });
      files.set(id, inFile);
      if (!a.startLine) return;
      const key = a.source ? viewKey('head', `${a.source.owner}/${a.source.repo}`, a.source.sha, a.path) : viewKey(a.side === 'base' ? 'base' : 'head', null, null, a.path);
      const byLine = lines.get(key) ?? new Map<number, MarkerStop[]>();
      const here = byLine.get(a.startLine) ?? [];
      here.push({ tourId: tour.id, tourTitle: tour.title, step: i });
      byLine.set(a.startLine, here);
      lines.set(key, byLine);
    });
  }
  return { lines, files };
}

export function markersAt(index: MarkerIndex, key: string, line: number | null): readonly MarkerStop[] | undefined {
  return line === null ? undefined : index.lines.get(key)?.get(line);
}

export function toursInFile(index: MarkerIndex, path: string | null | undefined, repo?: string | null): readonly { id: string; title: string }[] {
  return (path ? index.files.get(fileId(repo, path)) : undefined) ?? [];
}

/** "2 rabbit holes" / "1 rabbit hole". */
export function holesLabel(n: number): string {
  return `${n} ${n === 1 ? 'rabbit hole' : 'rabbit holes'}`;
}
