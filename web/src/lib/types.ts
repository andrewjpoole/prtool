export type UnitKind = 'add' | 'delete' | 'modify' | 'rename' | 'move';
export type ChangeClass = 'trivial' | 'supporting' | 'significant';
export type Scope = 'hunk' | 'file' | 'group' | 'class' | 'all';

export interface Range {
  start: number;
  count: number;
}

export interface Unit {
  id: string;
  unit: 'hunk' | 'file';
  fileId: string;
  path: string;
  oldPath: string | null;
  newPath: string | null;
  kind: UnitKind;
  old: Range | null;
  new: Range | null;
  added: number;
  removed: number;
  text: string;
}

export interface Group {
  id: string;
  title: string;
  rationale?: string;
  summary?: string;
  order: number;
  parentId?: string | null;
  changeIds: string[];
}

export interface SelectionRange {
  side: string;
  startLine: number;
  endLine: number;
}

export interface Change {
  id: string;
  hunkRef: string;
  kind: string;
  class?: ChangeClass;
  tags: string[];
  reason?: string;
  selection?: SelectionRange[];
  anchor?: unknown;
}

export interface Commit {
  sha: string;
  message: string;
  date?: string;
}

export interface StoryPayload {
  pr: { owner: string; repo: string; number: number; title: string; body: string | null; commits: Commit[] };
  producer: { kind: string; model: string; promptVersion: string };
  fingerprint: string;
  units: Unit[];
  groups: Group[];
  changes: Change[];
  reviewed: string[];
  stale: boolean;
}

export interface StoryRef {
  owner: string;
  repo: string;
  number: number;
  file: string;
}

export interface ReviewResponse {
  reviewed: string[];
  total: number;
}
