import type { Page, Route } from '@playwright/test';
import { expect, test } from './fixtures';

// Bookmarks of lines, with the server mocked (the real server is in bookmarks-real.spec.ts).
const FILE = '/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FWidgets%2FWidget.cs&side=head';
const STORY = '/s/example-org/example-repo/42/rabbit-holes.json';
const PATH = 'src/Widgets/Widget.cs';
// A context file of the PR repo carries the repository and commit it was read at.
const REPO = 'example-org/example-repo';
const SHA = '2'.repeat(40);

interface Wire {
  id: string;
  path: string;
  side: 'head' | 'base';
  repo: string | null;
  sha: string | null;
  from: number;
  to: number;
  label: string;
  note?: string;
  story?: string;
  createdAt: string;
}
const wire = (over: Partial<Wire> = {}): Wire => ({ id: 'b-seed', path: PATH, side: 'head', repo: REPO, sha: SHA, from: 6, to: 8, label: 'Seeded bookmark', note: 'Check the null case\nsecond line', story: 'rabbit-holes.json', createdAt: '2026-12-01T10:00:00Z', ...over });

interface Mock {
  list: Wire[];
  posts: Record<string, unknown>[];
  failNext: { status: number } | 'abort' | null;
}

async function mock(page: Page, seed: Wire[] = []): Promise<Mock> {
  const m: Mock = { list: [...seed], posts: [], failNext: null };
  let n = 0;
  await page.route('**/api/story/example-org/example-repo/42/*.json', async (route) => {
    const res = await route.fetch();
    const body = (await res.json()) as Record<string, unknown>;
    body['bookmarks'] = m.list;
    await route.fulfill({ response: res, json: body });
  });
  await page.route('**/api/bookmarks', (route) => route.fulfill({ json: { prs: m.list.length ? [{ id: 'example-org/example-repo#42', owner: 'example-org', repo: 'example-repo', number: 42, title: 'Harden widget creation (synthetic)', bookmarks: m.list }] : [] } }));
  await page.route('**/api/bookmarks/example-org/example-repo/42', async (route: Route) => {
    const body = route.request().postDataJSON() as Record<string, unknown>;
    m.posts.push(body);
    if (m.failNext) {
      const f = m.failNext;
      m.failNext = null;
      return f === 'abort' ? route.abort('failed') : route.fulfill({ status: f.status, json: { error: 'x' } });
    }
    if (body['op'] === 'add') {
      const b = body['bookmark'] as Omit<Wire, 'id' | 'createdAt'>;
      const created = { ...b, id: `b${++n}`, createdAt: `2026-12-02T10:00:0${n}Z` };
      m.list.push(created);
      return route.fulfill({ json: { bookmark: created, total: m.list.length } });
    }
    const i = m.list.findIndex((x) => x.id === body['id']);
    if (i < 0) return route.fulfill({ status: 404, json: { status: 'not-found' } });
    if (body['op'] === 'update') {
      const cur = m.list[i]!;
      if (typeof body['label'] === 'string') cur.label = body['label'];
      if (typeof body['note'] === 'string') {
        if (body['note']) cur.note = body['note'];
        else delete cur.note;
      }
      return route.fulfill({ json: { bookmark: cur } });
    }
    m.list.splice(i, 1);
    return route.fulfill({ json: { removed: true, total: m.list.length } });
  });
  return m;
}

const code = (page: Page) => page.locator('pre.snippet-code');
const cell = (page: Page, n: number) => code(page).locator(`.gut-btn[data-n="${n}"][data-side="head"]`);
const editor = (page: Page) => page.getByRole('dialog', { name: 'Edit bookmark' });
const bar = (page: Page) => page.getByRole('group', { name: 'Selected lines' });
const glyph = (page: Page, n: number) => code(page).locator(`.l[data-line="${n}"] .bm-glyph`);

async function openFile(page: Page): Promise<void> {
  await page.goto(FILE);
  await expect(code(page)).toBeVisible();
  await expect(code(page).locator('.gut-btn').first()).toBeVisible();
}
async function select(page: Page, from: number, to = from): Promise<void> {
  await cell(page, from).click();
  if (to !== from) await cell(page, to).click({ modifiers: ['Shift'] });
}

// The app fixture opens the landing page before a test can mock anything, so its first GET /api/bookmarks reaches the real server.
// Resource errors from that are tolerated here; bookmarks-real.spec.ts is strict.
test.use({ tolerateResourceErrors: true });

test.describe('bookmarks of lines', () => {
  test('add from the selection bar: default label, request, editor, then edit with Enter', async ({ app: page }) => {
    const m = await mock(page);
    await openFile(page);
    await select(page, 3, 5);
    const btn = bar(page).getByRole('button', { name: 'Bookmark lines 3-5' });
    await expect(btn).toHaveAttribute('aria-pressed', 'false');
    await btn.click();
    await expect(editor(page)).toBeVisible();
    await expect(editor(page).getByLabel('Label')).toHaveValue(`${PATH}:3-5`);
    await expect(editor(page).getByLabel('Label')).toBeFocused();
    expect(m.posts[0]).toEqual({ op: 'add', bookmark: { path: PATH, side: 'head', repo: REPO, sha: SHA, from: 3, to: 5, label: `${PATH}:3-5`, story: 'rabbit-holes.json' } });
    await expect(glyph(page, 3)).toBeVisible();
    await expect(glyph(page, 4)).toHaveCount(0);
    // Edit: Enter in the label saves, and closes.
    await editor(page).getByLabel('Label').fill('Widget guard');
    await editor(page).getByLabel('Text (shown in the list, optional)').fill('Why is this null?');
    await editor(page).getByLabel('Label').press('Enter');
    await expect(editor(page)).toHaveCount(0);
    expect(m.posts.at(-1)).toEqual({ op: 'update', id: 'b1', label: 'Widget guard', note: 'Why is this null?' });
    await expect(glyph(page, 3)).toHaveAttribute('aria-label', /Bookmark: Widget guard, lines 3-5\. Edit/);
    await expect(bar(page).getByRole('button', { name: 'Bookmarked lines 3-5' })).toHaveAttribute('aria-pressed', 'true');
    // One line reads "line n", and gets path:n.
    await select(page, 10);
    await bar(page).getByRole('button', { name: 'Bookmark line 10' }).click();
    await expect(editor(page).getByLabel('Label')).toHaveValue(`${PATH}:10`);
  });

  test('Escape closes the editor without saving and returns focus; Remove removes', async ({ app: page }) => {
    const m = await mock(page, [wire()]);
    await openFile(page);
    await expect(glyph(page, 6)).toBeVisible();
    await glyph(page, 6).focus();
    await glyph(page, 6).press('Enter');
    await expect(editor(page)).toBeVisible();
    await expect(editor(page).getByLabel('Label')).toHaveValue('Seeded bookmark');
    await expect(editor(page).getByLabel('Text (shown in the list, optional)')).toHaveValue('Check the null case\nsecond line');
    await editor(page).getByLabel('Label').fill('changed but not saved');
    await page.keyboard.press('Escape');
    await expect(editor(page)).toHaveCount(0);
    await expect(glyph(page, 6)).toBeFocused();
    expect(m.posts).toEqual([]);
    await glyph(page, 6).click();
    await editor(page).getByRole('button', { name: 'Remove' }).click();
    await expect(glyph(page, 6)).toHaveCount(0);
    expect(m.posts).toEqual([{ op: 'remove', id: 'b-seed' }]);
  });

  test('persists after a reload (the list comes from the server)', async ({ app: page }) => {
    await mock(page);
    await openFile(page);
    await select(page, 2, 3);
    await bar(page).getByRole('button', { name: 'Bookmark lines 2-3' }).click();
    await page.keyboard.press('Escape');
    await page.reload();
    await expect(glyph(page, 2)).toBeVisible();
  });

  test('the gutter keeps its layout: no line moves when a bookmark appears', async ({ app: page }) => {
    await mock(page);
    await openFile(page);
    const before = await cell(page, 7).boundingBox();
    await select(page, 4);
    await bar(page).getByRole('button', { name: 'Bookmark line 4' }).click();
    await page.keyboard.press('Escape');
    await expect(glyph(page, 4)).toBeVisible();
    const after = await cell(page, 7).boundingBox();
    expect(after!.x).toBe(before!.x);
  });

  test('diff cards: bookmark lines of either side', async ({ app: page }) => {
    const m = await mock(page);
    await page.goto(STORY);
    const card = page.getByRole('article').first();
    await expect(card.locator('pre.diff')).toBeVisible();
    const head = card.locator('.gut-btn[data-side="head"]').first();
    await head.click();
    await card.getByRole('group', { name: 'Selected lines' }).getByRole('button', { name: /^Bookmark line/ }).click();
    await expect(editor(page)).toBeVisible();
    expect((m.posts[0]!['bookmark'] as Record<string, unknown>)['side']).toBe('head');
    await page.keyboard.press('Escape');
    await expect(card.locator('.bm-glyph').first()).toBeVisible();
    const base = card.locator('.gut-btn[data-side="base"]').first();
    await base.click();
    await card.getByRole('group', { name: 'Selected lines' }).getByRole('button', { name: /^Bookmark line/ }).click();
    expect((m.posts.at(-1)!['bookmark'] as Record<string, unknown>)['side']).toBe('base');
    await page.keyboard.press('Escape');
    // The first lines of the hunk are context: both sides are one row, one gutter cell, which names both.
    await expect(card.locator('.bm-glyph').first()).toHaveAttribute('aria-label', /2 bookmarks start here/);
  });
});

test.describe('bookmark list in the tree', () => {
  test('lists this PR, opens a context file at the lines (with a note), removes, and remembers collapsed', async ({ app: page }) => {
    const m = await mock(page, [wire(), wire({ id: 'b-2', label: 'Old side', side: 'base', from: 2, to: 2, note: undefined as never })]);
    await page.goto(STORY);
    const section = page.locator('.rail-bookmarks');
    await expect(section.locator('summary')).toContainText('Bookmarks');
    await expect(section.locator('summary .n')).toHaveText('2');
    const items = section.getByRole('list', { name: 'Bookmarks' }).getByRole('listitem');
    await expect(items).toHaveCount(2);
    await expect(items.first()).toContainText('Seeded bookmark');
    await expect(items.first()).toContainText(`${PATH}:6-8`);
    await expect(items.first()).toContainText('Check the null case');
    await expect(items.nth(1)).toContainText('(old)');
    await items.first().getByRole('link').click();
    await expect(page).toHaveURL(new RegExp(`/f/example-org/example-repo/42/rabbit-holes\\.json\\?path=src%2FWidgets%2FWidget\\.cs&side=head&lines=6-8&repo=example-org%2Fexample-repo&sha=${SHA}$`));
    await expect(code(page)).toBeVisible();
    await expect(code(page).locator('.l-hl').first()).toBeVisible();
    await expect(page.getByRole('status').filter({ hasText: 'This file is not part of the diff.' })).toBeVisible();
    await expect(glyph(page, 6)).toBeVisible();
    // Remove from the list, no confirmation.
    await page.goto(STORY);
    await section.getByRole('button', { name: 'Remove bookmark: Seeded bookmark' }).click();
    await expect(items).toHaveCount(1);
    expect(m.posts.at(-1)).toEqual({ op: 'remove', id: 'b-seed' });
    // Collapsed state is remembered.
    await section.locator('summary').click();
    await expect(section.getByRole('list', { name: 'Bookmarks' })).toBeHidden();
    await expect.poll(() => page.evaluate(() => localStorage.getItem('prtool.rail.open'))).toContain('"bookmarks":false');
    await page.reload();
    await expect(section.getByRole('list', { name: 'Bookmarks' })).toBeHidden();
  });

  test('empty list explains how to add one', async ({ app: page }) => {
    await mock(page);
    await page.goto(STORY);
    await expect(page.locator('.rail-bookmarks')).toContainText('Select lines in a file, then Bookmark.');
    await expect(page.locator('.rail-bookmarks summary .n')).toHaveText('0');
  });
});

test.describe('landing page panel', () => {
  test('lists bookmarks of every PR as links into the story view; hidden when there are none', async ({ app: page }) => {
    await mock(page);
    await page.goto('/');
    await expect(page.getByRole('heading', { name: 'Stories' })).toBeVisible();
    await expect(page.locator('.bm-panel')).toHaveCount(0);
    const m = await mock(page, [wire()]);
    await page.reload();
    const panel = page.getByRole('region', { name: 'Bookmarks' });
    await expect(panel).toBeVisible();
    await expect(panel.getByRole('heading', { name: /example-org\/example-repo#42/ })).toBeVisible();
    const link = panel.getByRole('link', { name: /Seeded bookmark/ });
    await expect(link).toHaveAttribute('href', '/s/example-org/example-repo/42/rabbit-holes.json?bm=b-seed');
    await expect(panel).toContainText(`${PATH}:6-8`);
    await link.click();
    await expect(page).toHaveURL(/\/f\/example-org\/example-repo\/42\/rabbit-holes\.json\?path=src%2FWidgets%2FWidget\.cs/);
    await expect(code(page)).toBeVisible();
    expect(m.list).toHaveLength(1);
  });
});

test.describe('failures', () => {

  test('the 200 limit shows a clear message and nothing is added', async ({ app: page }) => {
    const m = await mock(page);
    await openFile(page);
    m.failNext = { status: 409 };
    await select(page, 3);
    await bar(page).getByRole('button', { name: 'Bookmark line 3' }).click();
    await expect(page.getByRole('alert').filter({ hasText: 'Bookmark limit reached (200)' })).toBeVisible();
    await expect(glyph(page, 3)).toHaveCount(0);
    await expect(editor(page)).toHaveCount(0);
    await page.getByRole('button', { name: 'Dismiss' }).click();
    await expect(page.getByRole('alert')).toHaveCount(0);
  });

  test('a failed edit is put back; a failed remove brings the bookmark back; offline is explained', async ({ app: page }) => {
    const m = await mock(page, [wire()]);
    await openFile(page);
    await glyph(page, 6).click();
    await editor(page).getByLabel('Label').fill('Will not stick');
    m.failNext = { status: 500 };
    await editor(page).getByLabel('Label').press('Enter');
    await expect(page.getByRole('alert')).toContainText('could not be saved');
    await expect(glyph(page, 6)).toHaveAttribute('aria-label', /Bookmark: Seeded bookmark/);
    await page.getByRole('button', { name: 'Dismiss' }).click();
    await glyph(page, 6).click();
    m.failNext = 'abort';
    await editor(page).getByRole('button', { name: 'Remove' }).click();
    await expect(page.getByRole('alert')).toContainText('Could not reach the server');
    await expect(glyph(page, 6)).toBeVisible();
  });

  test('removing a bookmark that is already gone on the server is fine', async ({ app: page }) => {
    const m = await mock(page, [wire()]);
    await openFile(page);
    m.list.length = 0;
    await glyph(page, 6).click();
    await editor(page).getByRole('button', { name: 'Remove' }).click();
    await expect(glyph(page, 6)).toHaveCount(0);
    await expect(page.getByRole('alert')).toHaveCount(0);
  });
});

test.describe('accessibility and looks', () => {
  test('the glyph is a named button with a shape, the editor is a dialog', async ({ app: page }) => {
    await mock(page, [wire()]);
    await openFile(page);
    const g = glyph(page, 6);
    await expect(g).toHaveJSProperty('tagName', 'BUTTON');
    await expect(g).toHaveAttribute('aria-label', /Bookmark: Seeded bookmark, lines 6-8\. Edit/);
    await expect(g.locator('svg.icn-bm[aria-hidden="true"]')).toHaveCount(1);
    await g.click();
    await expect(editor(page)).toBeVisible();
    await expect(editor(page).getByLabel('Label')).toHaveAttribute('maxlength', '200');
    await expect(editor(page).getByLabel('Text (shown in the list, optional)')).toHaveAttribute('maxlength', '2000');
  });

  test('a line with a bookmark and a rabbit hole shows both, same size, same centre, same cell width on every line', async ({ app: page }) => {
    await mock(page, [wire({ id: 'b-both', path: 'src/Widgets/WidgetService.cs', repo: null, sha: null, from: 12, to: 12, label: 'On the marker line', note: undefined as never })]);
    await page.goto(STORY);
    const card = page.getByRole('article').first();
    const row = card.locator('.l', { has: page.locator('.bm-glyph') });
    await expect(row.locator('.rhm')).toBeVisible();
    await expect(row.locator('.bm-glyph')).toBeVisible();
    const sizes = await row.locator('svg.icn-hole, svg.icn-bm').evaluateAll((els) => els.map((e) => [e.getBoundingClientRect().width, e.getBoundingClientRect().height]));
    expect(sizes).toEqual([[16, 16], [16, 16]]);
    const [hole, bm] = await Promise.all([row.locator('.rhm').boundingBox(), row.locator('.bm-glyph').boundingBox()]);
    expect(hole!.width).toBe(24);
    expect(bm!.width).toBe(24);
    expect(Math.abs(hole!.y + hole!.height / 2 - (bm!.y + bm!.height / 2))).toBeLessThan(1);
    expect(hole!.x + hole!.width).toBeLessThanOrEqual(bm!.x + 0.5);
    // Every line has the same two cells, so the line numbers are in one column.
    const xs = await card.locator('.gut-btn').evaluateAll((els) => [...new Set(els.map((e) => Math.round(e.getBoundingClientRect().x)))]);
    expect(xs.length).toBeLessThanOrEqual(2);
    // Different shapes, and both keep their names.
    await expect(row.locator('svg.icn-hole')).toHaveCount(1);
    await expect(row.locator('svg.icn-bm')).toHaveCount(1);
    await expect(row.locator('.rhm')).toHaveAttribute('aria-label', /Rabbit hole/);
    await expect(row.locator('.bm-glyph')).toHaveAttribute('aria-label', /Bookmark: On the marker line/);
  });

  for (const scheme of ['light', 'dark'] as const) {
    test(`both markers on one line (${scheme})`, async ({ app: page }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await mock(page, [wire({ id: 'b-both', path: 'src/Widgets/WidgetService.cs', repo: null, sha: null, from: 12, to: 12, label: 'On the marker line', note: undefined as never })]);
      await page.goto(STORY);
      const card = page.getByRole('article').first();
      await expect(card.locator('.bm-glyph')).toBeVisible();
      await card.locator('pre.diff').screenshot({ path: `test-results/bookmarks-both-${scheme}.png` });
    });
  }

  for (const scheme of ['light', 'dark'] as const) {
    test(`screenshots (${scheme})`, async ({ app: page }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await mock(page, [wire()]);
      await page.goto(STORY);
      await expect(page.locator('.rail-bookmarks')).toBeVisible();
      await page.screenshot({ path: `test-results/bookmarks-rail-${scheme}.png` });
      await openFile(page);
      await select(page, 6, 8);
      await page.locator('.bm-glyph').first().click();
      await expect(editor(page)).toBeVisible();
      await page.screenshot({ path: `test-results/bookmarks-editor-${scheme}.png` });
      await page.keyboard.press('Escape');
      await page.goto('/');
      await expect(page.locator('.bm-panel')).toBeVisible();
      await page.screenshot({ path: `test-results/bookmarks-landing-${scheme}.png` });
    });
  }
});
