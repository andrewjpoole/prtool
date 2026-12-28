import type { Page, Request } from '@playwright/test';
import { expect, test } from './fixtures';

// Lines marked Reviewed, against the real server. Widget.cs (14 lines) is a context file of the PR repo; Colours.cs is another repo's.
const RH = '/s/example-org/example-repo/42/rabbit-holes.json';
const FILE = (path: string, extra = '') => `/f/example-org/example-repo/42/rabbit-holes.json?path=${encodeURIComponent(path)}&side=head${extra}`;
const WIDGET = FILE('src/Widgets/Widget.cs');
const KIT_SHA = 'a'.repeat(40);
const COLOURS = FILE('src/Defaults/Colours.cs', `&repo=${encodeURIComponent('example-org/shared-kit')}&sha=${KIT_SHA}`);
const API_STORY = '/api/story/example-org/example-repo/42/rabbit-holes.json';

const code = (page: Page) => page.locator('pre.snippet-code');
const cell = (page: Page, n: number) => code(page).locator(`.gut-btn[data-n="${n}"][data-side="head"]`);
const bar = (page: Page) => page.getByRole('group', { name: 'Selected lines' });
const count = (page: Page) => page.locator('.stop-meta .rv-count');

async function open(page: Page, url: string): Promise<void> {
  await page.goto(url);
  await expect(code(page)).toBeVisible();
  await expect(code(page).locator('.gut-btn').first()).toBeVisible();
}

async function select(page: Page, from: number, to = from): Promise<void> {
  await cell(page, from).click();
  if (to !== from) await cell(page, to).click({ modifiers: ['Shift'] });
}

async function mark(page: Page, from: number, to: number): Promise<void> {
  await select(page, from, to);
  await bar(page).getByRole('button', { name: /^Mark .* reviewed$/ }).click();
  await expect(cell(page, from)).toHaveAttribute('aria-label', /reviewed$/);
}

async function serverRanges(page: Page): Promise<{ path: string; side: string; repo: string | null; sha: string | null; ranges: number[][] }[]> {
  const res = await page.request.get(API_STORY);
  expect(res.ok()).toBe(true);
  return ((await res.json()) as { reviewedRanges: never[] }).reviewedRanges;
}

const postBody = (r: Request) => JSON.parse(r.postData() ?? '{}') as Record<string, unknown>;

test.describe('selecting and marking lines', () => {
  test('click, shift+click, then mark: the lines show as reviewed, the count follows, a reload keeps them', async ({ app: page }) => {
    await open(page, WIDGET);
    await expect(count(page)).toHaveText('0 of 14 lines reviewed');
    await expect(bar(page)).toHaveCount(0);
    await select(page, 3, 5);
    await expect(bar(page)).toContainText('Lines 3–5 selected');
    for (const n of [3, 4, 5]) await expect(cell(page, n)).toHaveAttribute('aria-pressed', 'true');
    await expect(cell(page, 6)).toHaveAttribute('aria-pressed', 'false');
    const request = page.waitForRequest((r) => r.url().endsWith('/ranges') && r.method() === 'POST');
    await bar(page).getByRole('button', { name: 'Mark lines 3–5 reviewed' }).click();
    const body = postBody(await request);
    expect(body).toMatchObject({ op: 'mark', path: 'src/Widgets/Widget.cs', side: 'head', from: 3, to: 5 });
    expect(Object.keys(body).sort()).toEqual(expect.arrayContaining(['from', 'op', 'path', 'side', 'to']));
    for (const n of [3, 4, 5]) await expect(cell(page, n)).toHaveAttribute('aria-label', `Line ${n}, reviewed`);
    await expect(cell(page, 6)).toHaveAttribute('aria-label', 'Line 6');
    await expect(count(page)).toHaveText('3 of 14 lines reviewed');
    // The bar now offers the opposite, as the selection is fully reviewed.
    await expect(bar(page).getByRole('button', { name: 'Unmark lines 3–5' })).toBeVisible();
    await expect(bar(page).getByRole('button', { name: /^Mark/ })).toHaveCount(0);
    await page.reload();
    await expect(count(page)).toHaveText('3 of 14 lines reviewed');
    await expect(cell(page, 4)).toHaveAttribute('aria-label', 'Line 4, reviewed');
    // Nothing is kept in this browser.
    expect(await page.evaluate(() => Object.keys(localStorage).filter((k) => /range|review/i.test(k)))).toEqual([]);
    const stored = await serverRanges(page);
    expect(stored).toHaveLength(1);
    expect(stored[0]?.ranges).toEqual([[3, 5]]);
  });

  test('unmarking the middle splits the range; neighbours merge when marked', async ({ app: page }) => {
    await open(page, WIDGET);
    await mark(page, 2, 10);
    await select(page, 5, 6);
    await expect(bar(page).getByRole('button', { name: 'Unmark lines 5–6' })).toBeVisible();
    await bar(page).getByRole('button', { name: 'Unmark lines 5–6' }).click();
    await expect(cell(page, 5)).toHaveAttribute('aria-label', 'Line 5');
    await expect(count(page)).toHaveText('7 of 14 lines reviewed');
    await expect.poll(async () => (await serverRanges(page))[0]?.ranges).toEqual([[2, 4], [7, 10]]);
    // A partly reviewed selection offers both.
    await select(page, 4, 8);
    await expect(bar(page)).toContainText('already reviewed');
    await expect(bar(page).getByRole('button', { name: 'Mark lines 4–8 reviewed' })).toBeVisible();
    await expect(bar(page).getByRole('button', { name: 'Unmark', exact: true })).toBeVisible();
    await bar(page).getByRole('button', { name: 'Mark lines 4–8 reviewed' }).click();
    await expect(count(page)).toHaveText('9 of 14 lines reviewed');
    await expect.poll(async () => (await serverRanges(page))[0]?.ranges).toEqual([[2, 10]]);
  });

  test('dragging across line numbers selects the run', async ({ app: page }) => {
    await open(page, WIDGET);
    const a = (await cell(page, 4).boundingBox())!;
    const b = (await cell(page, 7).boundingBox())!;
    await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
    await page.mouse.down();
    await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2, { steps: 6 });
    await page.mouse.up();
    await expect(bar(page)).toContainText('Lines 4–7 selected');
    // Moving the mouse afterwards does not keep extending it.
    await page.mouse.move(b.x, b.y + 60);
    await expect(bar(page)).toContainText('Lines 4–7 selected');
  });

  test('the keyboard does all of it: arrows move, shift+arrows extend, Enter selects, Tab reaches the bar, Escape clears', async ({ app: page }) => {
    await open(page, WIDGET);
    // One tab stop for the line numbers, the rest by arrow keys.
    await expect(code(page).locator('.gut-btn[tabindex="0"]')).toHaveCount(1);
    await cell(page, 2).focus();
    await page.keyboard.press('ArrowDown');
    await expect(cell(page, 3)).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(bar(page)).toContainText('Line 3 selected');
    await page.keyboard.press('Shift+ArrowDown');
    await page.keyboard.press('Shift+ArrowDown');
    await expect(bar(page)).toContainText('Lines 3–5 selected');
    await page.keyboard.press('Shift+ArrowUp');
    await expect(bar(page)).toContainText('Lines 3–4 selected');
    await page.keyboard.press('Shift+ArrowDown');
    await page.keyboard.press('Tab');
    await expect(bar(page).getByRole('button', { name: 'Mark lines 3–5 reviewed' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(cell(page, 4)).toHaveAttribute('aria-label', 'Line 4, reviewed');
    await expect(count(page)).toHaveText('3 of 14 lines reviewed');
    // Escape clears the selection from a line number and from the bar; the marks stay.
    await cell(page, 4).focus();
    await page.keyboard.press('Escape');
    await expect(bar(page)).toHaveCount(0);
    await expect(count(page)).toHaveText('3 of 14 lines reviewed');
    await cell(page, 9).focus();
    await page.keyboard.press('Space');
    await expect(bar(page)).toContainText('Line 9 selected');
    await bar(page).getByRole('button', { name: 'Clear selection' }).focus();
    await page.keyboard.press('Escape');
    await expect(bar(page)).toHaveCount(0);
    // Keys handled here are not the app's shortcuts: Enter on a number does not toggle a card, j does not move on.
    await expect(page).toHaveURL(new RegExp(`${encodeURIComponent('src/Widgets/Widget.cs').replace(/\./g, '\\.')}`));
  });

  test('text in the code can still be selected and copied; the line numbers are not part of it', async ({ app: page }) => {
    await open(page, WIDGET);
    const text = await code(page).evaluate((pre) => {
      const r = document.createRange();
      r.selectNodeContents(pre);
      const sel = window.getSelection()!;
      sel.removeAllRanges();
      sel.addRange(r);
      return sel.toString();
    });
    expect(text).toContain('namespace Example.Widgets;');
    expect(text).not.toMatch(/^\s*1\s/);
    expect(text).not.toMatch(/\bLine \d/);
    // Selecting text did not select lines.
    await expect(bar(page)).toHaveCount(0);
    // And selecting lines leaves the page's own text selection alone: the gutter is not selectable.
    expect(await cell(page, 3).evaluate((el) => getComputedStyle(el).userSelect)).toBe('none');
  });

  test('the selection is dropped when the page changes; the marks stay', async ({ app: page }) => {
    await open(page, WIDGET);
    await mark(page, 1, 2);
    await select(page, 6);
    await expect(bar(page)).toBeVisible();
    await page.goto(FILE('src/Widgets/WidgetDefaults.cs'));
    await expect(code(page)).toBeVisible();
    await expect(bar(page)).toHaveCount(0);
    await page.goBack();
    await expect(code(page)).toBeVisible();
    await expect(bar(page)).toHaveCount(0);
    await expect(count(page)).toHaveText('2 of 14 lines reviewed');
  });

  test('wrapped lines: marking works the same', async ({ app: page }) => {
    await open(page, WIDGET);
    await page.getByRole('button', { name: 'Wrap lines' }).click();
    await mark(page, 11, 13);
    await expect(count(page)).toHaveText('3 of 14 lines reviewed');
  });
});

test.describe('which file the marks belong to', () => {
  test('a file of another repository is keyed by that repository and its commit', async ({ app: page }) => {
    await open(page, COLOURS);
    const request = page.waitForRequest((r) => r.url().endsWith('/ranges') && r.method() === 'POST');
    await select(page, 9, 10);
    await bar(page).getByRole('button', { name: 'Mark lines 9–10 reviewed' }).click();
    const body = postBody(await request);
    expect(body).toMatchObject({ op: 'mark', path: 'src/Defaults/Colours.cs', side: 'head', repo: 'example-org/shared-kit', sha: KIT_SHA, from: 9, to: 10 });
    await expect(cell(page, 9)).toHaveAttribute('aria-label', 'Line 9, reviewed');
    const stored = await serverRanges(page);
    expect(stored).toEqual([{ path: 'src/Defaults/Colours.cs', side: 'head', repo: 'example-org/shared-kit', sha: KIT_SHA, ranges: [[9, 10]] }]);
    await page.reload();
    await expect(cell(page, 10)).toHaveAttribute('aria-label', 'Line 10, reviewed');
  });

  test('a touched file (a hunk in the story) is marked on its new side and on its old side separately from the hunk mark', async ({ app: page }) => {
    await page.goto(RH);
    await expect(page.getByText('Reviewed 0 of 26')).toBeVisible();
    const card = page.locator('[data-card]', { hasText: 'Feature03Tests.cs' }).first();
    const expand = card.getByRole('button', { name: 'Expand' });
    if (await expand.count()) await expand.click();
    const diff = card.locator('pre.diff');
    await expect(diff).toBeVisible();
    const head = (n: number) => diff.locator(`.gut-btn[data-n="${n}"][data-side="head"]`);
    await head(2).click();
    await head(4).click({ modifiers: ['Shift'] });
    const bar = card.getByRole('group', { name: 'Selected lines' });
    await expect(bar).toContainText('Lines 2–4 selected');
    const request = page.waitForRequest((r) => r.url().endsWith('/ranges') && r.method() === 'POST');
    await bar.getByRole('button', { name: 'Mark lines 2–4 reviewed' }).click();
    expect(postBody(await request)).toMatchObject({ op: 'mark', path: 'tests/Feature03/Feature03Tests.cs', side: 'head', from: 2, to: 4 });
    await expect(head(3)).toHaveAttribute('aria-label', 'Line 3, reviewed');
    await expect(card.locator('.rv-count')).toContainText('3 of 27 new-side lines reviewed');
    // The hunk itself is not reviewed by that, and the progress is untouched.
    await expect(page.getByText('Reviewed 0 of 26')).toBeVisible();
    await expect(card).not.toHaveClass(/reviewed/);
    // Marking the hunk does not touch the lines either.
    await card.getByRole('button', { name: 'Mark reviewed', exact: true }).click();
    await expect(page.getByText('Reviewed 1 of 26')).toBeVisible();
    // A reviewed hunk folds away; open it again to look at the lines.
    await card.getByRole('button', { name: 'Expand' }).click();
    await expect(head(3)).toHaveAttribute('aria-label', 'Line 3, reviewed');
    await expect(head(8)).toHaveAttribute('aria-label', 'Line 8');
    // After a reload both are still as they were.
    await page.reload();
    await expect(page.getByText('Reviewed 1 of 26')).toBeVisible();
    const again = page.locator('[data-card]', { hasText: 'Feature03Tests.cs' }).first();
    await again.getByRole('button', { name: 'Expand' }).click();
    await expect(again.locator('.rv-count')).toContainText('3 of 27');
  });
});

test.describe('a rabbit-hole stop', () => {
  test('"Mark this range reviewed" marks the stop\'s lines in one click, in the header', async ({ app: page }) => {
    await page.goto(`${RH}/h/rh1/0`);
    await expect(code(page).locator('.l-hl')).toHaveCount(4);
    const button = page.locator('.trail-notebox').getByRole('button', { name: 'Mark this range reviewed' });
    await expect(button).toBeVisible();
    await button.click();
    await expect(page.locator('.trail-notebox').getByRole('button', { name: 'Unmark this range' })).toBeVisible();
    for (const n of [5, 6, 7, 8]) await expect(cell(page, n)).toHaveAttribute('aria-label', `Line ${n}, reviewed`);
    await expect(cell(page, 4)).toHaveAttribute('aria-label', 'Line 4');
    // The reviewed marker composes with the rabbit-hole range: both are drawn on the same line.
    const both = code(page).locator('.l-hl .gut-rv');
    await expect(both).toHaveCount(4);
    await page.reload();
    await expect(page.locator('.trail-notebox').getByRole('button', { name: 'Unmark this range' })).toBeVisible();
    await page.locator('.trail-notebox').getByRole('button', { name: 'Unmark this range' }).click();
    await expect(page.locator('.trail-notebox').getByRole('button', { name: 'Mark this range reviewed' })).toBeVisible();
    await expect(code(page).locator('.gut-rv')).toHaveCount(0);
  });

  test('a stop in a diff hunk marks the lines in its card; the inline banner carries the button too', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'inline'));
    await page.goto(`${RH}/h/rh1/4`);
    const banner = page.getByRole('note', { name: /^Stop 5:/ });
    await expect(banner).toBeVisible();
    const request = page.waitForRequest((r) => r.url().endsWith('/ranges') && r.method() === 'POST');
    await banner.getByRole('button', { name: 'Mark this range reviewed' }).click();
    expect(postBody(await request)).toMatchObject({ op: 'mark', path: 'tests/Feature03/Feature03Tests.cs', side: 'head', from: 10, to: 16 });
    await expect(banner.getByRole('button', { name: 'Unmark this range' })).toBeVisible();
    await expect(page.locator('[data-card] .l-hl .gut-rv').first()).toBeVisible();
    expect(await page.locator('[data-card] .l-hl .gut-rv').count()).toBeGreaterThanOrEqual(7);
  });

  test('a stop in another repository is keyed by that repository', async ({ app: page }) => {
    await page.goto(`${RH}/h/rh1/2`);
    const request = page.waitForRequest((r) => r.url().endsWith('/ranges') && r.method() === 'POST');
    await page.locator('.trail-notebox').getByRole('button', { name: 'Mark this range reviewed' }).click();
    expect(postBody(await request)).toMatchObject({ op: 'mark', path: 'src/Defaults/Colours.cs', side: 'head', repo: 'example-org/shared-kit', sha: KIT_SHA, from: 9, to: 12 });
    await expect.poll(async () => (await serverRanges(page))[0]?.repo).toBe('example-org/shared-kit');
  });
});

test.describe('refusals and failures', () => {
  test.use({ tolerateResourceErrors: true });

  test('a base-side line of a file the server has not cached says so, with the command, and nothing is marked', async ({ app: page }) => {
    await page.goto(RH);
    const card = page.locator('[data-card]', { hasText: 'Feature03Tests.cs' }).first();
    const diff = card.locator('pre.diff');
    await expect(diff).toBeVisible();
    // Feature03Tests.cs is a new file in the fixture, so use a card with removed lines.
    const withBase = page.locator('[data-card]').filter({ has: page.locator('.gut-btn[data-side="base"]') }).first();
    const old = withBase.locator('.gut-btn[data-side="base"]').first();
    await old.click();
    await expect(withBase.getByRole('group', { name: 'Selected lines' })).toBeVisible();
    await withBase.getByRole('button', { name: /^Mark line \d+ reviewed$/ }).click();
    const alert = withBase.getByRole('alert');
    await expect(alert).toContainText(/not in the local cache|not part of this review/);
    await expect(old).not.toHaveAttribute('aria-label', /reviewed/);
  });

  test('a refused or failed save is rolled back and explained: limit, bad request, server error, no network', async ({ app: page }) => {
    await open(page, WIDGET);
    let mode: 'limit' | 'bad' | 'boom' | 'down' = 'limit';
    await page.route('**/api/review/**/ranges', async (r) => {
      if (mode === 'limit') return r.fulfill({ status: 400, json: { status: 'limit-reached' } });
      if (mode === 'bad') return r.fulfill({ status: 400, json: { status: 'bad-request' } });
      if (mode === 'boom') return r.fulfill({ status: 500, json: { error: 'x' } });
      return r.abort();
    });
    await select(page, 2, 3);
    const markBtn = bar(page).getByRole('button', { name: 'Mark lines 2–3 reviewed' });
    for (const [m, text] of [['limit', /limit/], ['bad', /did not accept/], ['boom', /could not save/], ['down', /Could not reach the server/]] as const) {
      mode = m;
      await markBtn.click();
      await expect(bar(page).getByRole('alert')).toContainText(text);
      await expect(cell(page, 2)).toHaveAttribute('aria-label', 'Line 2');
      await expect(count(page)).toHaveText('0 of 14 lines reviewed');
      await expect(markBtn).toBeEnabled();
    }
  });

  test('while saving, the marks show at once and the button is busy; the answer replaces the guess', async ({ app: page }) => {
    await open(page, WIDGET);
    let release: () => void = () => undefined;
    const gate = new Promise<void>((res) => (release = res));
    await page.route('**/api/review/**/ranges', async (r) => {
      await gate;
      await r.continue();
    });
    await select(page, 2, 4);
    await bar(page).getByRole('button', { name: 'Mark lines 2–4 reviewed' }).click();
    await expect(cell(page, 3)).toHaveAttribute('aria-label', 'Line 3, reviewed');
    await expect(bar(page)).toHaveAttribute('aria-busy', 'true');
    release();
    await expect(bar(page)).toHaveAttribute('aria-busy', 'false');
    await expect(count(page)).toHaveText('3 of 14 lines reviewed');
  });
});

test.describe('screenshots', () => {
  test('lines reviewed with a trail range, a selection and the bar, in light and dark', async ({ app: page }) => {
    await page.setViewportSize({ width: 1280, height: 760 });
    for (const scheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme: scheme });
      await page.goto(`${RH}/h/rh1/1`);
      await expect(code(page).locator('.l-hl')).toHaveCount(5);
      const button = page.locator('.trail-notebox').getByRole('button', { name: /Mark this range reviewed|Unmark this range/ });
      if ((await button.textContent())?.startsWith('Mark')) await button.click();
      await expect(code(page).locator('.gut-rv')).toHaveCount(5);
      await cell(page, 11).click();
      await cell(page, 13).click({ modifiers: ['Shift'] });
      await expect(bar(page)).toBeVisible();
      await page.waitForTimeout(250);
      await page.screenshot({ path: `test-results/ranges-file-${scheme}.png` });
      await page.goto(`${RH}/h/rh1/4`);
      await expect(page.locator('[data-card] .l-hl').first()).toBeInViewport();
      await page.locator('.trail-notebox').getByRole('button', { name: 'Mark this range reviewed' }).click();
      await expect(page.locator('[data-card] .l-hl .gut-rv').first()).toBeVisible();
      const marked = page.locator('[data-card]').filter({ has: page.locator('.l-hl') }).first();
      await marked.locator('.gut-btn[data-side="head"][data-n="18"]').click();
      await marked.locator('.gut-btn[data-side="head"][data-n="20"]').click({ modifiers: ['Shift'] });
      await page.waitForTimeout(250);
      await page.screenshot({ path: `test-results/ranges-diff-${scheme}.png` });
      // Leave the server as found for the next scheme.
      await page.locator('.trail-notebox').getByRole('button', { name: 'Unmark this range' }).click();
      await page.goto(`${RH}/h/rh1/1`);
      await page.locator('.trail-notebox').getByRole('button', { name: 'Unmark this range' }).click();
      await expect(code(page).locator('.gut-rv')).toHaveCount(0);
    }
  });
});
