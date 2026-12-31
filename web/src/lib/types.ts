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

export interface AnchorSource {
  owner: string;
  repo: string;
  sha: string;
}

export interface StoryAnchor {
  path: string;
  side: string;
  startLine?: number;
  endLine?: number;
  symbol?: string;
  source?: AnchorSource;
}

/** A tour step has exactly one of commentId, groupId or anchor; depth and note can sit on any of them. */
export interface TourStep {
  commentId?: string;
  groupId?: string;
  anchor?: StoryAnchor;
  depth?: number;
  note?: string;
}

/** A tour is a rabbit hole in the UI. */
export interface Tour {
  id: string;
  title: string;
  summary?: string;
  groupId?: string;
  origin?: StoryAnchor;
  steps: TourStep[];
}

/** The part of a story comment the viewer can show (the server may leave comments out of the payload). */
export interface StoryComment {
  id: string;
  author?: { kind?: string; name?: string };
  bodyMarkdown?: string;
  anchor?: StoryAnchor;
}

export interface StoryPayload {
  pr: { owner: string; repo: string; number: number; title: string; body: string | null; commits: Commit[] };
  producer: { kind: string; model: string; promptVersion: string };
  fingerprint: string;
  units: Unit[];
  groups: Group[];
  changes: Change[];
  /** Schema 1.2 trails. Absent from older servers. */
  tours?: Tour[];
  /** Only used to show a comment step; not every server sends it. */
  comments?: StoryComment[];
  reviewed: string[];
  /** This reader's bookmarks on the PR (personal, kept by the server). Absent from older servers. */
  bookmarks?: unknown;
  /** Lines marked Reviewed, per file (independent of the hunk marks). Absent from older servers. */
  reviewedRanges?: unknown;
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
