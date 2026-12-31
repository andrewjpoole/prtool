import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

// A bookmark opens in the normal story view (diff card or whole file in the card), not on the file page. Server mocked.
test.use({ tolerateResourceErrors: true });

const REPO = 'example-org/example-repo';
interface Unit {
  id: string;
  path: string;
  unit: string;
  kind: string;
  old: { start: number; count: number } | null;
  new: { start: number; count: number } | null;
}
interface Wire {
  id: string;
  path: string;
  side: 'head' | 'base';
  repo: string | null;
  sha: string | null;
  from: number;
  to: number;
  label: string;
  story: string;
  createdAt: string;
}
const wire = (over: Partial<Wire>): Wire => ({ id: 'b-1', path: '', side: 'head', repo: null, sha: null, from: 1, to: 1, label: 'Jump me', story: 'story.json', createdAt: '2026-12-01T10:00:00Z', ...over });
const storyUrl = (n: number) => `/s/example-org/example-repo/${n}/story.json`;

async function unitsOf(page: Page, n: number): Promise<Unit[]> {
  const res = await page.request.get(`/api/story/example-org/example-repo/${n}/story.json`);
  return ((await res.json()) as { units: Unit[] }).units;
}

async function seed(page: Page, n: number, list: Wire[], reviewed: string[] = []): Promise<void> {
  await page.route(`**/api/story/example-org/example-repo/${n}/*.json`, async (route) => {
    const res = await route.fetch();
    const body = (await res.json()) as Record<string, unknown>;
    body['bookmarks'] = list;
    if (reviewed.length) body['reviewed'] = reviewed;
    await route.fulfill({ response: res, json: body });
  });
  await page.route('**/api/bookmarks', (route) => route.fulfill({ json: { prs: [{ id: `${REPO}#${n}`, owner: 'example-org', repo: 'example-repo', number: n, title: 'PR', bookmarks: list }] } }));
}

const hunkOf = async (page: Page, n: number, pick: (u: Unit) => boolean = (u) => u.unit === 'hunk' && u.kind === 'modify' && !!u.new): Promise<Unit> => {
  const u = (await unitsOf(page, n)).find(pick);
  if (!u) throw new Error('fixture has no matching hunk');
  return u;
};
const cardOf = (page: Page, u: Unit) => page.locator(`[data-card][data-unit="${u.id}"]`).first();
const status = (page: Page) => page.locator('p.sr-only[role="status"]');

/** Waits until the page has stopped scrolling (code loads and cards settle after a jump). */
async function scrollSettled(page: Page): Promise<void> {
  let last = -1;
  let same = 0;
  await expect
    .poll(async () => {
      const y = await page.evaluate(() => scrollY);
      same = y === last ? same + 1 : 0;
      last = y;
      return same;
    }, { intervals: [100] })
    .toBeGreaterThanOrEqual(5);
}

async function expectBelowHeader(page: Page, line: ReturnType<Page['locator']>): Promise<void> {
  await expect(line).toBeVisible();
  const header = await page.evaluate(() => parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--header-h')) || 0);
  await expect
    .poll(async () => {
      const box = await line.boundingBox();
      const vh = page.viewportSize()!.height;
      return !!box && box.y >= header - 1 && box.y + box.height <= vh;
    })
    .toBe(true);
}

test.describe('bookmark jumps stay in the story view', () => {
  test('lines inside a hunk: scrolls to them, highlights, announces, keeps the story URL', async ({ app: page }) => {
    const u = await hunkOf(page, 42);
    const line = u.new!.start;
    await seed(page, 42, [wire({ path: u.path, from: line, to: line })]);
    await page.goto(storyUrl(42));
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Jump me/ }).click();
    await expect(page).toHaveURL(new RegExp(`${storyUrl(42)}$`));
    const cell = cardOf(page, u).locator(`.gut-btn[data-n="${line}"][data-side="head"]`);
    await expectBelowHeader(page, cell);
    await expect(cardOf(page, u).locator('.l-hl').first()).toBeVisible();
    await expect(status(page)).toHaveText(`Jumped to ${u.path}:${line}`);
    await expect(cell).toBeFocused();
  });

  test('a collapsed card opens; the hide-reviewed filter is cleared for a reviewed card', async ({ app: page }) => {
    const u = await hunkOf(page, 42);
    const line = u.new!.start;
    await seed(page, 42, [wire({ path: u.path, from: line, to: line })], [u.id]);
    await page.goto(`${storyUrl(42)}?hide=1`);
    await expect(cardOf(page, u)).toHaveCount(0);
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Jump me/ }).click();
    await expect(page).not.toHaveURL(/hide=1/);
    await expectBelowHeader(page, cardOf(page, u).locator(`.gut-btn[data-n="${line}"][data-side="head"]`));
    // Without the filter: a reviewed card starts collapsed, and a collapsed one opens too.
    await page.goto(storyUrl(42));
    const toggle = cardOf(page, u).getByRole('button', { name: /Collapse|Expand/ }).first();
    if ((await toggle.getAttribute('aria-expanded')) === 'true') await toggle.click();
    await expect(cardOf(page, u).locator('.gut-btn').first()).toHaveCount(0);
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Jump me/ }).click();
    await expectBelowHeader(page, cardOf(page, u).locator(`.gut-btn[data-n="${line}"][data-side="head"]`));
  });

  test('the old side of a hunk', async ({ app: page }) => {
    const u = await hunkOf(page, 42, (x) => x.unit === 'hunk' && !!x.old && !!x.new && x.kind === 'modify');
    const line = u.old!.start;
    await seed(page, 42, [wire({ path: u.path, side: 'base', from: line, to: line })]);
    await page.goto(storyUrl(42));
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Jump me/ }).click();
    await expectBelowHeader(page, cardOf(page, u).locator(`.gut-btn[data-n="${line}"][data-side="base"]`));
  });

  test('a changed file, lines outside every hunk: the whole file opens inside its card', async ({ app: page }) => {
    const u = await hunkOf(page, 42, (x) => x.unit === 'hunk' && x.kind === 'modify' && !!x.new && x.new.start > 3);
    await seed(page, 42, [wire({ path: u.path, from: 1, to: 2 })]);
    // The synthetic snapshot holds no full text of this file, so the file API is stubbed.
    await page.route('**/api/file/**', (r) => r.fulfill({ json: { path: u.path, side: 'head', repo: null, sha: null, totalLines: 60, from: 1, to: 60, truncated: false, lines: Array.from({ length: 60 }, (_, i) => ({ n: i + 1, text: `line ${i + 1}` })) } }));
    await page.goto(storyUrl(42));
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Jump me/ }).click();
    await expect(page).toHaveURL(new RegExp(`${storyUrl(42)}$`));
    const whole = cardOf(page, u).locator('.inline-file');
    await expect(whole).toBeVisible();
    await expect(page.locator('.inline-file')).toHaveCount(1);
    await expect(whole.locator('.l-hl').first()).toBeVisible();
    await expect(status(page)).toHaveText(`Jumped to ${u.path}:1-2`);
    await scrollSettled(page);
    await whole.getByRole('button', { name: 'Close whole file' }).click();
    await expect(whole).toHaveCount(0);
  });

  test('a context file the PR did not change falls back to the file page, with a note', async ({ app: page }) => {
    await seed(page, 42, [wire({ path: 'src/Widgets/Widget.cs', repo: REPO, sha: '2'.repeat(40), from: 6, to: 8 })]);
    await page.goto(storyUrl(42));
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Jump me/ }).click();
    await expect(page).toHaveURL(/\/f\/example-org\/example-repo\/42\/story\.json\?path=src%2FWidgets%2FWidget\.cs/);
    await expect(page.getByRole('status').filter({ hasText: 'This file is not part of the diff.' })).toBeVisible();
    await expect(page.locator('pre.snippet-code .l-hl').first()).toBeVisible();
  });

  test('a markdown file shown rendered switches to raw for the jump, and the saved choice is left alone', async ({ app: page }) => {
    const u = await hunkOf(page, 43, (x) => x.path === 'docs/guide.md' && x.unit === 'hunk' && !!x.new);
    const line = u.new!.start + 1;
    await seed(page, 43, [wire({ path: u.path, from: line, to: line })]);
    await page.goto(storyUrl(43));
    await expect(cardOf(page, u).locator('.md-rendered, .md-view').first()).toBeVisible();
    const before = await page.evaluate(() => localStorage.getItem('prtool.md.view'));
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Jump me/ }).click();
    await expectBelowHeader(page, cardOf(page, u).locator(`.gut-btn[data-n="${line}"][data-side="head"]`));
    expect(await page.evaluate(() => localStorage.getItem('prtool.md.view'))).toBe(before);
  });

  test('from the landing page: opens the story and scrolls to the lines (clean URL)', async ({ app: page }) => {
    const u = await hunkOf(page, 42);
    const line = u.new!.start;
    await seed(page, 42, [wire({ path: u.path, from: line, to: line })]);
    await page.goto('/');
    const link = page.getByRole('region', { name: 'Bookmarks' }).getByRole('link', { name: /Jump me/ });
    await expect(link).toHaveAttribute('href', /\/s\/example-org\/example-repo\/42\/story\.json\?bm=b-1$/);
    await link.click();
    await expect(page).toHaveURL(new RegExp(`${storyUrl(42)}$`));
    await expectBelowHeader(page, cardOf(page, u).locator(`.gut-btn[data-n="${line}"][data-side="head"]`));
    await expect(status(page)).toHaveText(`Jumped to ${u.path}:${line}`);
  });
});

test.describe('one colour per icon everywhere', () => {
  const colour = (page: Page, sel: string) => page.locator(sel).evaluateAll((els) => els.map((e) => getComputedStyle(e).color));

  test('bookmark icon: gutter, button, tree list, landing list all use --bookmark-mark; hole icon uses --trail-mark', async ({ app: page }) => {
    const u = await hunkOf(page, 42);
    const line = u.new!.start;
    await seed(page, 42, [wire({ path: u.path, from: line, to: line })]);
    const token = (name: string) => page.evaluate((n) => {
      const probe = document.createElement('span');
      probe.style.color = `var(${n})`;
      document.body.appendChild(probe);
      const c = getComputedStyle(probe).color;
      probe.remove();
      return c;
    }, name);

    await page.goto(storyUrl(42));
    await expect(page.locator('.rail-bookmarks .icn-bm').first()).toBeVisible();
    const bm = await token('--bookmark-mark');
    const trail = await token('--trail-mark');
    expect(new Set(await colour(page, '.icn-bm'))).toEqual(new Set([bm]));
    // gutter and tree list are both present on the story page
    await expect(cardOf(page, u).locator('.bm-glyph .icn-bm').first()).toBeVisible();
    expect((await colour(page, '.icn-bm')).length).toBeGreaterThanOrEqual(2);
    await expect(page.locator('.icn-hole').first()).toBeVisible();
    expect(new Set(await colour(page, '.icn-hole'))).toEqual(new Set([trail]));

    // file view: gutter glyph and the selection bar button
    await page.goto(`/f/example-org/example-repo/42/story.json?path=${encodeURIComponent('src/Widgets/Widget.cs')}&side=head&repo=${encodeURIComponent(REPO)}&sha=${'2'.repeat(40)}`);
    await page.locator('pre.snippet-code .gut-btn').nth(5).click();
    await expect(page.getByRole('group', { name: 'Selected lines' }).locator('.icn-bm')).toBeVisible();
    expect(new Set(await colour(page, '.icn-bm'))).toEqual(new Set([bm]));

    // landing list
    await page.goto('/');
    await expect(page.getByRole('region', { name: 'Bookmarks' }).locator('.icn-bm').first()).toBeVisible();
    expect(new Set(await colour(page, '.icn-bm'))).toEqual(new Set([bm]));
  });
});
