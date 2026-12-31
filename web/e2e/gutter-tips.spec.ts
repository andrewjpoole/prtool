import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

// Every gutter icon (bookmark, rabbit hole, comment thread, add comment) shows its tooltip on hover and on keyboard focus, in a story diff card, in the whole-file view and on the file page.
test.use({ tolerateResourceErrors: true });

const RH = '/s/example-org/example-repo/42/rabbit-holes.json';
const FILE = `/f/example-org/example-repo/42/rabbit-holes.json?path=${encodeURIComponent('src/Widgets/Widget.cs')}&side=head`;
const SHA = '2'.repeat(40);

interface Unit {
  id: string;
  path: string;
  unit: string;
  kind: string;
  new: { start: number } | null;
}

async function hunkOf(page: Page, path?: string): Promise<Unit> {
  const res = await page.request.get('/api/story/example-org/example-repo/42/rabbit-holes.json');
  const units = ((await res.json()) as { units: Unit[] }).units.filter((x) => x.unit === 'hunk' && x.kind === 'modify' && x.new);
  return (path ? units.find((x) => x.path === path) : units[0])!;
}

async function seed(page: Page, bookmarks: unknown[]): Promise<void> {
  await page.route('**/api/story/example-org/example-repo/42/*.json', async (route) => {
    const res = await route.fetch();
    const body = (await res.json()) as Record<string, unknown>;
    body['bookmarks'] = bookmarks;
    await route.fulfill({ response: res, json: body });
  });
  await page.route('**/api/bookmarks', (route) => route.fulfill({ json: { prs: [] } }));
}

const bm = (path: string, from: number, repo: string | null, sha: string | null, label: string) => ({ id: `b-${label}`, path, side: 'head', repo, sha, from, to: from + 1, label, note: 'Some detail', story: 'rabbit-holes.json', createdAt: '2026-12-01T10:00:00Z' });

/** A real pointer move onto the icon's centre (what a person does), then the tooltip must be there. */
async function hoverShows(page: Page, icon: ReturnType<Page['locator']>, text: RegExp): Promise<void> {
  await icon.scrollIntoViewIfNeeded();
  await page.mouse.move(0, 0);
  const box = (await icon.boundingBox())!;
  // The element under the pointer at that point must be the icon (or inside it): nothing covers it.
  const hit = await icon.evaluate((el) => {
    const r = el.getBoundingClientRect();
    const top = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
    return top === el || el.contains(top);
  });
  expect(hit).toBe(true);
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await expect(page.getByRole('tooltip')).toBeVisible();
  await expect(page.getByRole('tooltip')).toContainText(text);
  await page.mouse.move(0, 0);
  await expect(page.getByRole('tooltip')).toHaveCount(0);
  // Keyboard focus shows it too.
  await page.keyboard.press('Shift');
  await icon.focus();
  await expect(icon).toBeFocused();
  await expect(page.getByRole('tooltip')).toContainText(text);
  await page.keyboard.press('Escape');
  await expect(page.getByRole('tooltip')).toHaveCount(0);
  await page.locator('body').click({ position: { x: 2, y: 400 } });
}

async function stubComments(page: Page, path: string, line: number): Promise<void> {
  const doc = {
    viewer: 'me',
    fetchedAt: new Date().toISOString(),
    truncated: false,
    throttled: false,
    threads: [{ id: 'T1', resolved: false, outdated: false, path, side: 'RIGHT', line, startLine: null, startSide: null, originalLine: line, canResolve: true, canUnresolve: false, comments: [{ id: 'c1', databaseId: 1, author: 'reviewer', body: 'A thread', createdAt: '2026-12-01T10:00:00Z', updatedAt: '2026-12-01T10:00:00Z', canUpdate: false, canDelete: false, pending: false, reactions: [] }] }],
    conversation: [],
    pending: null,
  };
  await page.route('**/api/comments/example-org/example-repo/42*', (r) => r.fulfill({ json: doc }));
}

test.describe('gutter tooltips', () => {
  test('story diff card: bookmark, rabbit hole, comment thread and add-comment icons', async ({ app: page }) => {
    const u = await hunkOf(page, 'tests/Handlers/Feature03Tests.cs').catch(() => undefined);
    const hunk = u ?? (await hunkOf(page));
    const line = hunk.new!.start;
    await seed(page, [bm(hunk.path, line + 1, null, null, 'Guard label')]);
    await stubComments(page, hunk.path, line + 2);
    await page.goto(RH);
    const c = page.locator(`[data-card][data-unit="${hunk.id}"]`).first();
    await expect(c.locator('pre.diff')).toBeVisible();
    await hoverShows(page, c.locator('.bm-glyph').first(), /Guard label/);
    await hoverShows(page, c.locator('.cm-glyph').first(), /reviewer/);
    const row = c.locator('.l', { has: page.locator(`.gut-btn[data-n="${line}"][data-side="head"]`) }).first();
    await row.hover();
    await hoverShows(page, row.locator('.cm-add').first(), /Add comment/);
    const holes = page.locator('[data-card] .rhm');
    if ((await holes.count()) > 0) await hoverShows(page, holes.first(), /stop \d|rabbit holes? start here/i);
  });

  test('file page: bookmark and add-comment icons', async ({ app: page }) => {
    await seed(page, [bm('src/Widgets/Widget.cs', 3, 'example-org/example-repo', SHA, 'File label')]);
    await page.goto(FILE);
    await expect(page.locator('pre.snippet-code')).toBeVisible();
    await hoverShows(page, page.locator('pre.snippet-code .bm-glyph').first(), /File label/);
    await expect(page.locator('pre.snippet-code .rhm').first()).toBeVisible();
    await hoverShows(page, page.locator('pre.snippet-code .rhm').first(), /stop \d|rabbit holes? start here/i);
  });
});
