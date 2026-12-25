import type { Change, ChangeClass, Group, Unit } from './types';

export function unit(id: string, path: string, over: Partial<Unit> = {}): Unit {
  return {
    id,
    unit: 'hunk',
    fileId: over.fileId ?? `file-${path}`,
    path,
    oldPath: path,
    newPath: path,
    kind: 'modify',
    old: { start: 1, count: 2 },
    new: { start: 1, count: 3 },
    added: 1,
    removed: 0,
    text: '@@ -1,2 +1,3 @@\n a\n+b\n c\n',
    ...over,
  };
}

export function change(id: string, hunkRef: string, cls?: ChangeClass): Change {
  return { id, hunkRef, kind: 'modify', tags: [], ...(cls ? { class: cls } : {}) };
}

export function group(id: string, order: number, changeIds: string[], parentId?: string): Group {
  return { id, title: id, order, changeIds, ...(parentId ? { parentId } : {}) };
}

/** A synthetic story of n units over files of 4 units each, in 5 groups. */
export function bigStory(n: number) {
  const units: Unit[] = [];
  const changes: Change[] = [];
  const classes: ChangeClass[] = ['trivial', 'supporting', 'significant'];
  for (let i = 0; i < n; i++) {
    const file = Math.floor(i / 4);
    units.push(unit(`u${i}`, `src/area${file % 7}/mod${file}/File${file}.cs`, { fileId: `f${file}` }));
    changes.push(change(`c${i}`, `u${i}`, classes[i % 3]));
  }
  const groups: Group[] = [];
  for (let g = 0; g < 5; g++) {
    groups.push(group(`g${g}`, g, changes.filter((_, i) => i % 5 === g).map((c) => c.id), g > 2 ? 'g0' : undefined));
  }
  return { units, changes, groups };
}
