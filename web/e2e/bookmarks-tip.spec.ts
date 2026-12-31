import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

// The optional text in the lists (clamped, full text kept) and the tooltip of a bookmark. Server mocked.
test.use({ tolerateResourceErrors: true });

const STORY = '/s/example-org/example-repo/42/story.json';
const LONG = Array.from({ length: 40 }, (_, i) => `word${i}`).join(' ');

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
  story: string;
  createdAt: string;
}
const wire = (over: Partial<Wire>): Wire => ({ id: 'b-1', path: 'src/Widgets/Widget.cs', side: 'head', repo: 'example-org/example-repo', sha: '2'.repeat(40), from: 6, to: 8, label: 'Guard', story: 'story.json', createdAt: '2026-12-01T10:00:00Z', ...over });

async function seed(page: Page, list: Wire[]): Promise<void> {
  await page.route('**/api/story/example-org/example-repo/42/*.json', async (route) => {
    const res = await route.fetch();
    const body = (await res.json()) as Record<string, unknown>;
    body['bookmarks'] = list;
    await route.fulfill({ response: res, json: body });
  });
  await page.route('**/api/bookmarks', (route) => route.fulfill({ json: { prs: [{ id: 'example-org/example-repo#42', owner: 'example-org', repo: 'example-repo', number: 42, title: 'PR', bookmarks: list }] } }));
}

/** A bookmark inside the first modified hunk, so the gutter shows its glyph on the story page. */
async function inHunk(page: Page, over: Partial<Wire>): Promise<Wire> {
  const res = await page.request.get('/api/story/example-org/example-repo/42/story.json');
  const units = ((await res.json()) as { units: { path: string; unit: string; kind: string; new: { start: number } | null }[] }).units;
  const u = units.find((x) => x.unit === 'hunk' && x.kind === 'modify' && x.new)!;
  return wire({ path: u.path, repo: null, sha: null, from: u.new!.start, to: u.new!.start + 1, ...over });
}

test.describe('optional text', () => {
  test('long text clamps to two lines in the tree and landing lists; the full text stays in the page; empty text shows nothing', async ({ app: page }) => {
    await seed(page, [wire({ id: 'b-1', note: LONG }), wire({ id: 'b-2', label: 'Plain', from: 1, to: 1 })]);
    await page.goto(STORY);
    const rail = page.locator('.rail-bookmarks');
    const note = rail.locator('.bm-note');
    await expect(note).toHaveCount(1);
    await expect(note).toHaveText(LONG);
    const m = await note.evaluate((e) => ({ clamp: getComputedStyle(e).webkitLineClamp, over: e.scrollHeight > e.clientHeight, h: e.clientHeight, lh: parseFloat(getComputedStyle(e).lineHeight) }));
    expect(m.clamp).toBe('2');
    expect(m.over).toBe(true);
    expect(m.h).toBeLessThanOrEqual(m.lh * 2 + 2);
    // Screen readers get the whole text through the link's name.
    await expect(rail.getByRole('link', { name: /word39/ })).toBeVisible();
    await expect(rail.getByRole('link', { name: /Plain/ }).locator('.bm-note')).toHaveCount(0);
    await page.goto('/');
    const panel = page.getByRole('region', { name: 'Bookmarks' });
    await expect(panel.locator('.bm-note')).toHaveCount(1);
    await expect(panel.locator('.bm-note')).toHaveText(LONG);
    expect(await panel.locator('.bm-note').evaluate((e) => getComputedStyle(e).webkitLineClamp)).toBe('2');
  });

  test('the editor names the fields: Label (short title), Text (shown in the list, optional)', async ({ app: page }) => {
    const b = await inHunk(page, { note: 'hello' });
    await seed(page, [b]);
    await page.goto(STORY);
    await page.locator('.bm-glyph').first().click();
    const ed = page.getByRole('dialog', { name: 'Edit bookmark' });
    await expect(ed.getByLabel('Label (short title)')).toHaveValue('Guard');
    await expect(ed.getByLabel('Text (shown in the list, optional)')).toHaveValue('hello');
  });
});

test.describe('tooltip', () => {
  test('gutter glyph: hover and keyboard focus show label, clamped text, lines and the hint; Escape dismisses; describedby', async ({ app: page }) => {
    const b = await inHunk(page, { note: LONG, label: 'Tip label' });
    await seed(page, [b]);
    await page.goto(STORY);
    const glyph = page.locator('.bm-glyph').first();
    await expect(glyph).toBeVisible();
    const tip = page.getByRole('tooltip');
    await expect(tip).toHaveCount(0);
    await glyph.hover();
    await expect(tip).toBeVisible();
    await expect(tip).toContainText('Tip label');
    await expect(tip).toContainText(`lines ${b.from}-${b.to}`);
    await expect(tip).toContainText('Click to edit');
    await expect(tip.locator('.bm-tip-text')).toHaveText(LONG);
    const m = await tip.locator('.bm-tip-text').evaluate((e) => ({ clamp: getComputedStyle(e).webkitLineClamp, over: e.scrollHeight > e.clientHeight }));
    expect(m).toEqual({ clamp: '5', over: true });
    await expect(glyph).toHaveAttribute('aria-describedby', (await tip.getAttribute('id'))!);
    await page.keyboard.press('Escape');
    await expect(tip).toHaveCount(0);
    await page.mouse.move(0, 0);
    // Keyboard focus shows it too.
    await glyph.focus();
    await page.keyboard.press('Shift+Tab');
    await page.keyboard.press('Tab');
    await expect(glyph).toBeFocused();
    await expect(tip).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(tip).toHaveCount(0);
    await expect(glyph).toBeFocused();
  });

  test('no layout shift, and no text line when the text is empty', async ({ app: page }) => {
    const b = await inHunk(page, {});
    await seed(page, [b]);
    await page.goto(STORY);
    const glyph = page.locator('.bm-glyph').first();
    await expect(glyph).toBeVisible();
    const h = () => page.evaluate(() => document.documentElement.scrollHeight);
    const before = await h();
    await glyph.hover();
    const tip = page.getByRole('tooltip');
    await expect(tip).toBeVisible();
    expect(await h()).toBe(before);
    await expect(tip.locator('.bm-tip-text')).toHaveCount(0);
    await expect(tip).toContainText('Guard');
  });

  test('list items have no tooltip (only the gutter icons do), and no native title', async ({ app: page }) => {
    await seed(page, [wire({ note: 'Short text', label: 'Listed' })]);
    await page.goto(STORY);
    const link = page.locator('.rail-bookmarks').getByRole('link', { name: /Listed/ });
    await link.hover();
    await expect(page.getByRole('tooltip')).toHaveCount(0);
    expect(await link.getAttribute('title')).toBeNull();
    await link.focus();
    await expect(page.getByRole('tooltip')).toHaveCount(0);
    await page.goto('/');
    const l2 = page.getByRole('region', { name: 'Bookmarks' }).getByRole('link', { name: /Listed/ });
    await l2.hover();
    await expect(page.getByRole('tooltip')).toHaveCount(0);
    expect(await l2.getAttribute('title')).toBeNull();
  });
});
