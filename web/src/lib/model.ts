import type { Change, ChangeClass, Group, Scope, StoryPayload, Unit } from './types';

export const CLASS_ORDER: readonly ChangeClass[] = ['trivial', 'supporting', 'significant'];
export const CLASS_TITLES: Record<ChangeClass, string> = { trivial: 'Trivial', supporting: 'Supporting', significant: 'Significant' };

/** A change with no class counts as significant (schema consumer rule). */
export function changeRank(change: Pick<Change, 'class'>): number {
  const i = change.class ? CLASS_ORDER.indexOf(change.class) : -1;
  return i < 0 ? CLASS_ORDER.length - 1 : i;
}

export interface FileInfo {
  fileId: string;
  index: number;
  path: string;
  shownPath: string;
  kind: Unit['kind'];
  unitIds: string[];
}

export interface GroupNode {
  group: Group;
  index: number;
  depth: number;
  /** Units of this group's changes and of its child groups, de-duplicated. */
  unitIds: string[];
  children: GroupNode[];
}

export interface Model {
  units: Unit[];
  unitById: Map<string, Unit>;
  unitIndex: Map<string, number>;
  changeById: Map<string, Change>;
  changesByUnit: Map<string, Change[]>;
  /** Most significant class over the unit's changes; null when no change references it. */
  unitRank: Map<string, number | null>;
  files: FileInfo[];
  fileOfUnit: Map<string, FileInfo>;
  roots: GroupNode[];
  /** Group nodes in tree (render) order. */
  groupsInOrder: GroupNode[];
  groupById: Map<string, GroupNode>;
  classUnits: string[][];
  ungrouped: Change[];
  allIds: string[];
}

export function shownPath(u: Unit): string {
  return u.kind === 'rename' && u.oldPath && u.newPath && u.oldPath !== u.newPath ? `${u.oldPath} → ${u.newPath}` : u.path;
}

export function buildModel(story: Pick<StoryPayload, 'units' | 'groups' | 'changes'>): Model {
  const units = story.units ?? [];
  const unitById = new Map<string, Unit>();
  const unitIndex = new Map<string, number>();
  units.forEach((u, i) => {
    unitById.set(u.id, u);
    unitIndex.set(u.id, i);
  });

  const changeById = new Map<string, Change>();
  const changesByUnit = new Map<string, Change[]>();
  for (const c of story.changes ?? []) {
    changeById.set(c.id, c);
    if (!unitById.has(c.hunkRef)) continue;
    const list = changesByUnit.get(c.hunkRef) ?? [];
    list.push(c);
    changesByUnit.set(c.hunkRef, list);
  }

  const unitRank = new Map<string, number | null>();
  const classUnits: string[][] = CLASS_ORDER.map(() => []);
  for (const u of units) {
    const cs = changesByUnit.get(u.id);
    if (!cs || cs.length === 0) {
      unitRank.set(u.id, null);
      continue;
    }
    const rank = Math.max(...cs.map(changeRank));
    unitRank.set(u.id, rank);
    classUnits[rank]?.push(u.id);
  }

  const files: FileInfo[] = [];
  const fileById = new Map<string, FileInfo>();
  const fileOfUnit = new Map<string, FileInfo>();
  for (const u of units) {
    let f = fileById.get(u.fileId);
    if (!f) {
      f = { fileId: u.fileId, index: files.length, path: u.path, shownPath: shownPath(u), kind: u.kind, unitIds: [] };
      files.push(f);
      fileById.set(u.fileId, f);
    }
    f.unitIds.push(u.id);
    fileOfUnit.set(u.id, f);
  }

  // Group tree: parents that do not exist make a root; cycles are cut.
  const byId = new Map<string, Group>();
  for (const g of story.groups ?? []) byId.set(g.id, g);
  const parentOf = new Map<string, string | null>();
  for (const g of story.groups ?? []) parentOf.set(g.id, g.parentId && byId.has(g.parentId) && g.parentId !== g.id ? g.parentId : null);
  // A parent cycle would make every group in it unreachable from a root: the first group of the cycle becomes a root instead.
  for (const g of story.groups ?? []) {
    const walked = new Set<string>([g.id]);
    for (let p = parentOf.get(g.id) ?? null; p !== null; p = parentOf.get(p) ?? null) {
      if (p === g.id) {
        parentOf.set(g.id, null);
        break;
      }
      if (walked.has(p)) break;
      walked.add(p);
    }
  }
  const kids = new Map<string | null, Group[]>();
  for (const g of story.groups ?? []) {
    const parent = parentOf.get(g.id) ?? null;
    const list = kids.get(parent) ?? [];
    list.push(g);
    kids.set(parent, list);
  }
  const groupsInOrder: GroupNode[] = [];
  const groupById = new Map<string, GroupNode>();
  const seen = new Set<string>();
  const grouped = new Set<string>();
  const build = (parent: string | null, depth: number): GroupNode[] => {
    const list = [...(kids.get(parent) ?? [])].sort((a, b) => a.order - b.order);
    const nodes: GroupNode[] = [];
    for (const g of list) {
      if (seen.has(g.id)) continue;
      seen.add(g.id);
      const node: GroupNode = { group: g, index: groupsInOrder.length, depth, unitIds: [], children: [] };
      groupsInOrder.push(node);
      groupById.set(g.id, node);
      node.children = build(g.id, depth + 1);
      const own: string[] = [];
      for (const cid of g.changeIds ?? []) {
        grouped.add(cid);
        const c = changeById.get(cid);
        if (c && unitById.has(c.hunkRef)) own.push(c.hunkRef);
      }
      node.unitIds = [...new Set([...own, ...node.children.flatMap((c) => c.unitIds)])];
      nodes.push(node);
    }
    return nodes;
  };
  const roots = build(null, 0);

  const ungrouped = (story.changes ?? []).filter((c) => !grouped.has(c.id) && unitById.has(c.hunkRef));

  return {
    units,
    unitById,
    unitIndex,
    changeById,
    changesByUnit,
    unitRank,
    files,
    fileOfUnit,
    roots,
    groupsInOrder,
    groupById,
    classUnits,
    ungrouped,
    allIds: units.map((u) => u.id),
  };
}

/** The unit ids a mark at this scope touches (mirrors the server's resolution). */
export function resolveScope(model: Model, scope: Scope, key: string): string[] {
  switch (scope) {
    case 'hunk':
      return model.unitById.has(key) ? [key] : [];
    case 'file':
      return model.files.find((f) => f.fileId === key)?.unitIds ?? [];
    case 'group':
      return model.groupById.get(key)?.unitIds ?? [];
    case 'class': {
      const i = CLASS_ORDER.indexOf(key as ChangeClass);
      return i < 0 ? [] : (model.classUnits[i] ?? []);
    }
    case 'all':
      return model.allIds;
  }
}

export interface Progress {
  done: number;
  total: number;
  complete: boolean;
}

export function progressOf(ids: readonly string[], reviewed: ReadonlySet<string>): Progress {
  let done = 0;
  for (const id of ids) if (reviewed.has(id)) done++;
  return { done, total: ids.length, complete: ids.length > 0 && done === ids.length };
}

export function percent(done: number, total: number): number {
  return total === 0 ? 0 : Math.round((done * 100) / total);
}

/** Returns a new set with ids marked (to=true) or unmarked. */
export function applyMark(reviewed: ReadonlySet<string>, ids: readonly string[], to: boolean): Set<string> {
  const next = new Set(reviewed);
  for (const id of ids) {
    if (to) next.add(id);
    else next.delete(id);
  }
  return next;
}

/** Undo an optimistic mark for the ids it changed only, leaving later marks intact. */
export function rollback(current: ReadonlySet<string>, before: ReadonlySet<string>, ids: readonly string[]): Set<string> {
  const next = new Set(current);
  for (const id of ids) {
    if (before.has(id)) next.add(id);
    else next.delete(id);
  }
  return next;
}

export interface FileTreeDir {
  label: string;
  dirs: FileTreeDir[];
  files: { name: string; file: FileInfo }[];
  unitIds: string[];
  fileCount: number;
}

/** Directory tree from file paths; a directory with no files and a single child directory merges (a/b/c). */
export function buildFileTree(files: readonly FileInfo[]): FileTreeDir {
  interface Raw {
    name: string;
    dirs: Map<string, Raw>;
    files: { name: string; file: FileInfo }[];
  }
  const root: Raw = { name: '', dirs: new Map(), files: [] };
  for (const f of files) {
    const parts = f.path.split('/');
    let node = root;
    for (const part of parts.slice(0, -1)) {
      let next = node.dirs.get(part);
      if (!next) {
        next = { name: part, dirs: new Map(), files: [] };
        node.dirs.set(part, next);
      }
      node = next;
    }
    node.files.push({ name: parts[parts.length - 1] ?? f.path, file: f });
  }
  const convert = (raw: Raw, label: string, merge: boolean): FileTreeDir => {
    let node = raw;
    let name = label;
    while (merge && node.files.length === 0 && node.dirs.size === 1) {
      const only = [...node.dirs.values()][0]!;
      name = name ? `${name}/${only.name}` : only.name;
      node = only;
    }
    const dirs = [...node.dirs.values()].sort((a, b) => cmp(a.name, b.name)).map((d) => convert(d, d.name, true));
    const fs = [...node.files].sort((a, b) => cmp(a.name, b.name));
    return {
      label: name,
      dirs,
      files: fs,
      unitIds: [...dirs.flatMap((d) => d.unitIds), ...fs.flatMap((f) => f.file.unitIds)],
      fileCount: dirs.reduce((n, d) => n + d.fileCount, 0) + fs.length,
    };
  };
  return convert(root, '', false);
}

function cmp(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** Ids in the order the cards are shown, for a view: used to pick the next unreviewed card. */
export function nextUnreviewed(order: readonly { key: string; unitId: string }[], fromKey: string, reviewed: ReadonlySet<string>): string | null {
  const at = order.findIndex((c) => c.key === fromKey);
  if (at < 0) return null;
  const from = order[at]!;
  for (let i = at + 1; i < order.length; i++) {
    const c = order[i]!;
    if (c.unitId !== from.unitId && !reviewed.has(c.unitId)) return c.key;
  }
  return null;
}

/** The files a group's own changes touch (not its child groups'), with the group's units only, and the first change of each file. */
export function groupOwnFiles(model: Model, node: GroupNode): { files: FileInfo[]; firstChange: Map<string, string> } {
  const byFile = new Map<string, FileInfo>();
  const firstChange = new Map<string, string>();
  for (const cid of node.group.changeIds ?? []) {
    const c = model.changeById.get(cid);
    const u = c ? model.unitById.get(c.hunkRef) : undefined;
    const f = u ? model.fileOfUnit.get(u.id) : undefined;
    if (!c || !u || !f) continue;
    let own = byFile.get(f.fileId);
    if (!own) {
      own = { ...f, unitIds: [] };
      byFile.set(f.fileId, own);
      firstChange.set(f.fileId, c.id);
    }
    if (!own.unitIds.includes(u.id)) own.unitIds.push(u.id);
  }
  return { files: [...byFile.values()], firstChange };
}
