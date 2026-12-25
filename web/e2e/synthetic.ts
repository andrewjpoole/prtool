import type { Page } from '@playwright/test';

/** A generated story payload (same shape as GET /api/story/...), for big-story and layout tests. Not real data. */
export function makeStory(n: number, opts: { longPaths?: boolean; groups?: number; title?: string } = {}) {
  const classes = ['trivial', 'supporting', 'significant'] as const;
  const units: object[] = [];
  const changes: object[] = [];
  const groupCount = opts.groups ?? 8;
  for (let i = 0; i < n; i++) {
    const file = Math.floor(i / 3);
    const dir = opts.longPaths
      ? `src/Some.Very.Long.Namespace.Name${file % 5}/Another.Quite.Long.Folder.Name/Deeply/Nested/Area${file % 7}`
      : `src/area${file % 7}/mod${file % 11}`;
    const path = `${dir}/Service${file}.cs`;
    const start = 10 + (i % 3) * 40;
    units.push({
      id: `u${i}`,
      unit: 'hunk',
      fileId: `f${file}`,
      path,
      oldPath: path,
      newPath: path,
      kind: 'modify',
      old: { start, count: 4 },
      new: { start, count: 5 },
      added: 2,
      removed: 1,
      text: [
        `@@ -${start},4 +${start},5 @@ class Service${file}`,
        '     /// <summary>',
        '     /// Finds an executable on PATH.',
        '     /// </summary>',
        '     public async Task<List<Widget>> RunAsync(string name)',
        '-        var x = "old";',
        '+        var x = "new";',
        '+        if (name == null) throw new ArgumentNullException(nameof(name)); // guard',
        '         return await Task.FromResult(new List<Widget>());',
      ].join('\n') + '\n',
    });
    changes.push({ id: `c${i}`, hunkRef: `u${i}`, kind: 'modify', class: classes[i % 3], tags: [], reason: `Reason for change ${i}.` });
  }
  const groups: object[] = [];
  for (let g = 0; g < groupCount; g++) {
    groups.push({
      id: `g${g}`,
      title: `Group ${g} with a reasonably long title that may wrap in the rail`,
      rationale: 'Why this group exists.',
      order: g,
      ...(g % 4 === 3 ? { parentId: `g${g - 1}` } : {}),
      changeIds: changes.filter((_, i) => i % groupCount === g).map((c) => (c as { id: string }).id),
    });
  }
  return {
    pr: { owner: 'o', repo: 'r', number: 1, title: opts.title ?? 'Generated story', body: 'Body text.\n\n- a\n- b', commits: [{ sha: 'abcdef1234', message: 'msg', date: '2026-01-01' }] },
    producer: { kind: 'retroAuthor', model: 'm', promptVersion: 'p/1' },
    fingerprint: 'dfp1-x',
    units,
    groups,
    changes,
    reviewed: [] as string[],
    stale: false,
  };
}

type Story = ReturnType<typeof makeStory>;

/** The unit ids a review POST touches, resolved like the server does (group scope includes child groups). */
function unitsFor(story: Story, scope: string, key: string): string[] {
  const units = story.units as { id: string; fileId: string }[];
  const changes = story.changes as { id: string; hunkRef: string; class?: string }[];
  const groups = story.groups as { id: string; parentId?: string; changeIds: string[] }[];
  const rank = (c?: string) => (c === 'trivial' ? 0 : c === 'supporting' ? 1 : 2);
  switch (scope) {
    case 'hunk':
      return [key];
    case 'all':
      return units.map((u) => u.id);
    case 'file':
      return units.filter((u) => u.fileId === key).map((u) => u.id);
    case 'class': {
      const want = ['trivial', 'supporting', 'significant'].indexOf(key);
      return units.filter((u) => Math.max(...changes.filter((c) => c.hunkRef === u.id).map((c) => rank(c.class))) === want).map((u) => u.id);
    }
    case 'group': {
      const ids = new Set<string>();
      const walk = (id: string) => {
        const g = groups.find((x) => x.id === id);
        if (!g) return;
        for (const cid of g.changeIds) ids.add(changes.find((c) => c.id === cid)!.hunkRef);
        groups.filter((x) => x.parentId === id).forEach((x) => walk(x.id));
      };
      walk(key);
      return [...ids];
    }
    default:
      return [];
  }
}

/** Serve a generated story for the story API; review POSTs are answered locally and nothing is saved. */
export async function routeStory(page: Page, story: Story): Promise<void> {
  const reviewed = new Set<string>();
  await page.route('**/api/story/**', (r) => r.fulfill({ json: { ...story, reviewed: [...reviewed] } }));
  await page.route('**/api/review/**', async (r) => {
    const body = r.request().postDataJSON() as { scope: string; key: string; to: boolean };
    for (const id of unitsFor(story, body.scope, body.key)) body.to ? reviewed.add(id) : reviewed.delete(id);
    await r.fulfill({ json: { reviewed: [...reviewed], total: story.units.length } });
  });
}
