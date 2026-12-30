import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

// The fixture story with schema 1.2 trails (same PR snapshot as story.json, plus a context cache).
const RH = '/s/example-org/example-repo/42/rabbit-holes.json';
const stop = (tour: string, n: number) => `${RH}/h/${tour}/${n}`;
const KIT_SHA = 'a'.repeat(40);

async function openStops(page: Page): Promise<void> {
  await page.locator('.stops-menu summary').click();
  await expect(page.getByRole('navigation', { name: 'Stops' })).toBeVisible();
}

async function openStop(page: Page, tour: string, n: number): Promise<void> {
  await page.goto(stop(tour, n));
  await expect(page.locator('#stop-h')).toContainText(`Stop ${n + 1} of`);
}

test.describe('rabbit-hole tree', () => {
  test('lists trails under their group and at the top, with stop counts', async ({ app: page }) => {
    await page.goto(RH);
    const rail = page.getByRole('navigation', { name: 'Groups' });
    const holes = rail.getByRole('list', { name: 'Rabbit holes', exact: true });
    await expect(holes).toHaveCount(3);
    const first = holes.getByRole('link', { name: 'Where the default colour comes from' });
    await expect(first).toHaveAttribute('href', stop('rh1', 0));
    // Under group g0 (its parent item), with its stop count (there is no seen progress).
    const g0 = rail.locator('li', { has: page.getByRole('button', { name: 'Harden widget creation' }) }).first();
    await expect(g0.getByRole('list', { name: 'Rabbit holes', exact: true }).first().getByRole('link', { name: 'Where the default colour comes from' })).toBeVisible();
    await expect(first.locator('xpath=..').getByText('8 stops')).toBeVisible();
    await expect(first.locator('xpath=..').getByText(/\d+\/8/)).toHaveCount(0);
    // Top-level section for a trail with no group.
    const top = rail.locator('ul > li.rail-holes').last();
    await expect(top.getByRole('link', { name: 'Palette shades in the shared kit' })).toBeVisible();
    await expect(top.getByRole('link', { name: 'Where the default colour comes from' })).toHaveCount(0);
  });

  test('tree entries are keyboard operable and open the first stop', async ({ app: page }) => {
    await page.goto(RH);
    const link = page.getByRole('navigation', { name: 'Groups' }).getByRole('link', { name: 'Palette shades in the shared kit' });
    await link.focus();
    await expect(link).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(new RegExp(`${stop('rh2', 0)}$`));
    await expect(page.getByRole('heading', { level: 2, name: 'Palette shades in the shared kit' })).toBeVisible();
    // The rail marks the open trail.
    await expect(page.getByRole('navigation', { name: 'Groups' }).getByRole('link', { name: 'Palette shades in the shared kit' })).toHaveAttribute('href', stop('rh2', 0));
  });

  test('an older tour (no group, no depth) shows as a one-trail section and opens', async ({ app: page }) => {
    await page.goto('/s/example-org/example-repo/42/story.json');
    await expect(page.getByText(/Reviewed \d+ of 26/)).toBeVisible();
    const holes = page.getByRole('list', { name: 'Rabbit holes', exact: true });
    await expect(holes).toHaveCount(1);
    await holes.getByRole('link', { name: 'Why widget creation changed' }).click();
    await expect(page).toHaveURL(/\/story\.json\/h\/t1\/0$/);
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of');
    // A linear tour: every stop is at depth 0, so Up is never possible.
    await expect(page.getByRole('button', { name: 'Up', exact: true })).toBeDisabled();
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.getByRole('button', { name: 'Up', exact: true })).toBeDisabled();
  });
});

test.describe('files under groups in the tree', () => {
  const group = (page: Page, title: string) => page.getByRole('navigation', { name: 'Groups' }).locator('li', { has: page.getByRole('button', { name: title, exact: true }) }).last();

  test('a group lists its files as a folded path tree with review counts', async ({ app: page }) => {
    await page.goto(RH);
    const g = group(page, 'Reject blank widget names');
    const files = g.locator('.rail-files').first();
    await expect(files.getByText('Files', { exact: true })).toBeVisible();
    // Directory chains with a single child are folded.
    await expect(files.getByText('src/Widgets', { exact: true })).toBeVisible();
    await expect(files.getByRole('button', { name: 'WidgetService.cs' })).toBeVisible();
    await expect(files.getByText('0/2').first()).toBeVisible();
    // Review state follows the marks.
    await page.getByRole('button', { name: 'Mark reviewed', exact: true }).first().click();
    await expect(files.getByText(/^[1-9]\/\d$/).first()).toBeVisible();
  });

  test('a file leaf scrolls to its change in the story', async ({ app: page }) => {
    await page.goto(RH);
    const leaf = group(page, 'Handlers').getByRole('button', { name: 'Handler11.cs' });
    await leaf.click();
    const card = page.locator('[data-card]:focus');
    await expect(card).toContainText('Handler11.cs');
    await expect(card).toBeInViewport();
  });

  test('a file shows the trails that visit it, linking to the first matching stop', async ({ app: page }) => {
    await page.goto(RH);
    const trails = page.getByRole('list', { name: 'Rabbit holes through Feature03Tests.cs' });
    await expect(trails).toHaveCount(1);
    await expect(trails.getByRole('link', { name: /Where the default colour comes from/ })).toHaveAttribute('href', stop('rh1', 4));
    await expect(trails.getByRole('link', { name: /How the handler tests are shaped/ })).toHaveAttribute('href', stop('rh3', 0));
  });

  test('folders open and close from the keyboard, and the choice is remembered', async ({ app: page }) => {
    await page.goto(RH);
    const summary = page.locator('.rail-files > details > summary').first(); // the first group with files is g1
    const details = summary.locator('xpath=..');
    await expect(details).toHaveJSProperty('open', true);
    await summary.focus();
    await page.keyboard.press('Enter');
    await expect(details).toHaveJSProperty('open', false);
    // The browser's toggle event is asynchronous, so the choice is stored a moment after the folder closes: wait for that, then reload.
    await expect.poll(() => page.evaluate(() => localStorage.getItem('prtool.rail.open'))).toMatch(/"gf:g1":false/);
    await page.reload();
    await expect(page.locator('.rail-files > details').first()).toHaveJSProperty('open', false);
    await expect(page.locator('.rail-files > details').nth(1)).toHaveJSProperty('open', true);
    expect(await page.evaluate(() => localStorage.getItem('prtool.rail.open'))).toMatch(/"gf:g1":false/);
  });
});

test.describe('a trail', () => {
  test('opens from a URL: header, code, highlighted anchor lines, path and range', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await expect(page.getByRole('heading', { level: 2, name: 'Where the default colour comes from' })).toBeVisible();
    await expect(page.locator('.trail-bar #trail-summary')).toContainText('Follow the default colour');
    await expect(page.locator('.crumbs')).toContainText('WidgetDefaults.cs L5-8');
    await expect(page.getByText('Stop 1 of 8')).toBeVisible();
    const snippet = page.locator('pre.snippet-code');
    await expect(snippet).toContainText('DefaultColour');
    await expect(snippet.locator('.l-hl')).toHaveCount(4);
    await expect(snippet.locator('.l-hl').first()).toContainText('DefaultColour');
    await expect(page.locator('.stop-meta .path')).toHaveText('src/Widgets/WidgetDefaults.cs');
    await expect(page.locator('.stop-meta .rng')).toHaveText('L5-8');
    await expect(page.getByText('is the new option')).toBeVisible();
    // First stop: nothing is above, nothing before.
    await expect(page.getByRole('button', { name: 'Up', exact: true })).toBeDisabled();
    await expect(page.getByRole('button', { name: 'Previous stop' })).toBeDisabled();
    await expect(page.getByRole('button', { name: 'Next stop' })).toBeEnabled();
  });

  test('syntax highlighting arrives', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await expect(page.locator('pre.snippet-code[data-highlighted="true"]')).toBeVisible();
    expect(await page.locator('pre.snippet-code .tok').count()).toBeGreaterThan(3);
  });

  test('Next, Up and the breadcrumb follow the depth stack', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await expect(page.locator('pre.snippet-code')).toContainText('Colour = colour');
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 2)}$`));
    // Depth 2, in another repository: badge with repo@sha and the other repo's code.
    await expect(page.locator('.stop-meta').getByText('shared-kit@aaaaaaa')).toBeVisible();
    await expect(page.locator('.stop-meta').getByText('shared-kit@aaaaaaa')).toHaveAttribute('title', `example-org/shared-kit at ${KIT_SHA}`);
    await expect(page.locator('pre.snippet-code')).toContainText('Fallback');
    const crumbs = page.getByRole('navigation', { name: /Path from the start/ }).getByRole('listitem');
    await expect(crumbs).toHaveCount(3);
    await expect(crumbs.last().locator('[aria-current="step"]')).toBeVisible();
    // Up goes to the nearest shallower stop (stop 2, index 1), and again to index 0.
    await page.getByRole('button', { name: 'Up', exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await page.getByRole('button', { name: 'Up', exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 0)}$`));
    await expect(page.getByRole('button', { name: 'Up', exact: true })).toBeDisabled();
    // A crumb is a link up the chain.
    await openStop(page, 'rh1', 2);
    await page.getByRole('navigation', { name: /Path from the start/ }).getByRole('link').first().click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 0)}$`));
  });

  test('a stop shows depth as indentation in the stop list', async ({ app: page }) => {
    await openStop(page, 'rh1', 2);
    await openStops(page);
    const items = page.getByRole('navigation', { name: 'Stops' }).getByRole('listitem');
    await expect(items).toHaveCount(8);
    const pad = (i: number) => items.nth(i).evaluate((el) => parseFloat(getComputedStyle(el).paddingLeft));
    expect(await pad(0)).toBe(0);
    expect(await pad(1)).toBeGreaterThan(await pad(0));
    expect(await pad(2)).toBeGreaterThan(await pad(1));
    expect(await pad(3)).toBe(await pad(1));
    await expect(items.nth(2).getByRole('link')).toHaveAttribute('aria-current', 'step');
  });

  test('browser Back steps back through stops, Forward returns, refresh restores', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await page.getByRole('button', { name: 'Next stop' }).click();
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.locator('#stop-h')).toContainText('Stop 3 of');
    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 2 of');
    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 0)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of');
    await page.goForward();
    await expect(page.locator('#stop-h')).toContainText('Stop 2 of');
    await page.reload();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 2 of');
    await expect(page.locator('pre.snippet-code')).toContainText('Colour = colour');
  });

  test('the stop list and the Up button also push history entries', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await openStops(page);
    await page.getByRole('navigation', { name: 'Stops' }).getByRole('link', { name: /IWidgetFactory/ }).click();
    await expect(page.locator('#stop-h')).toContainText('Stop 4 of');
    await page.getByRole('button', { name: 'Up', exact: true }).click();
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of');
    await page.goBack();
    await expect(page.locator('#stop-h')).toContainText('Stop 4 of');
    await page.goBack();
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of');
  });

  test('a deep link opens in a fresh tab', async ({ app: page }) => {
    const tab = await page.context().newPage();
    const problems: string[] = [];
    tab.on('console', (m) => m.type() === 'error' && problems.push(m.text()));
    await tab.goto(stop('rh1', 3));
    await expect(tab.locator('#stop-h')).toContainText('Stop 4 of');
    await expect(tab.locator('pre.snippet-code')).toContainText('CreateWithColour');
    await expect(tab.getByRole('navigation', { name: 'Groups' })).toBeVisible();
    expect(problems).toEqual([]);
    await tab.close();
  });

  test('Back to start returns to the origin in the diff', async ({ app: page }) => {
    await openStop(page, 'rh1', 2);
    await page.getByRole('button', { name: 'Back to start' }).click();
    await expect(page).toHaveURL(new RegExp(`${RH}(\\?.*)?$`));
    await expect(page.getByText(/Reviewed \d+ of 26/)).toBeVisible();
    // The origin is src/Widgets/WidgetService.cs line 12: its card is on screen and has focus.
    const card = page.locator('[data-card]:focus');
    await expect(card).toHaveCount(1);
    await expect(card).toContainText('src/Widgets/WidgetService.cs');
    await expect(card).toBeInViewport();
    // And Back returns to the stop we left.
    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 2)}$`));
  });

  test('Back to start without an origin goes to the trail group', async ({ app: page }) => {
    await openStop(page, 'rh3', 1);
    await page.getByRole('button', { name: 'Back to start' }).click();
    await expect(page.getByRole('heading', { name: 'Tests for the handlers' })).toBeInViewport();
  });

  test('a file stop always shows the whole file, scrolled so the range is in view below the headers', async ({ app: page }) => {
    await openStop(page, 'rh2', 0);
    const snippet = page.locator('pre.snippet-code');
    // All 35 lines of Palette.cs: the first and the last, no cut-off markers, no toggle.
    await expect(snippet).toContainText('namespace Example.Kit.Defaults');
    await expect(snippet).toContainText('Shade30');
    await expect(snippet).not.toContainText('lines above');
    await expect(page.getByRole('button', { name: 'Show whole file' })).toHaveCount(0);
    await expect(snippet.locator('.l-hl')).toHaveCount(3);
    await expect(snippet.locator('.l-hl').first()).toBeInViewport();
    const gap = await page.evaluate(() => {
      const bar = document.querySelector('.trail-sticky')!.getBoundingClientRect();
      const hl = document.querySelector('.l-hl')!.getBoundingClientRect();
      return hl.top - bar.bottom;
    });
    expect(gap).toBeGreaterThanOrEqual(0);
    expect(gap).toBeLessThan(200);
  });

  test('a large file is fetched in pages and shown whole', async ({ app: page }) => {
    const calls: string[] = [];
    const line = (n: number) => ({ n, text: `line ${n}` });
    await page.route('**/api/file/**', async (r) => {
      const u = new URL(r.request().url());
      calls.push(u.search);
      const from = Number(u.searchParams.get('from') ?? 1);
      const to = Math.min(from + 4999, 12000);
      await r.fulfill({ json: { path: 'src/Widgets/Widget.cs', side: 'head', repo: null, sha: null, totalLines: 12000, from, to, truncated: to < 12000, lines: Array.from({ length: to - from + 1 }, (_, i) => line(from + i)) } });
    });
    await page.goto(stop('rh1', 1));
    await expect(page.locator('pre.snippet-code')).toContainText('line 12000');
    await expect(page.locator('pre.snippet-code')).toContainText('line 1\n');
    expect(calls).toHaveLength(3);
    expect(calls[1]).toContain('from=5001');
    expect(calls[2]).toContain('from=10001');
    await expect(page.locator('.l-hl')).toHaveCount(5);
  });

  test('a stop inside a hunk can switch to the whole file and back, remembered for the session', async ({ app: page }) => {
    await openStop(page, 'rh1', 4);
    const toggle = page.getByRole('button', { name: 'View whole file' });
    await expect(toggle).toHaveAttribute('aria-pressed', 'false');
    await toggle.click();
    await expect(page.locator('pre.snippet-code')).toBeVisible();
    await expect(page.locator('[data-card]')).toHaveCount(0);
    await expect(page.locator('.l-hl')).toHaveCount(7);
    await page.reload();
    await expect(page.locator('pre.snippet-code')).toBeVisible();
    // Other diff stops are not affected, and the button only exists on diff stops.
    await openStop(page, 'rh1', 7);
    await expect(page.locator('[data-card]').first()).toBeVisible();
    await openStop(page, 'rh1', 0);
    await expect(page.getByRole('button', { name: 'View whole file' })).toHaveCount(0);
    await openStop(page, 'rh1', 4);
    await page.getByRole('button', { name: 'View whole file' }).click();
    await expect(page.locator('[data-card]').first()).toBeVisible();
    await expect(page.locator('pre.snippet-code')).toHaveCount(0);
  });

  test('a group stop shows the story scrolled to that group; a comment stop with no anchor shows the story', async ({ app: page }) => {
    await openStop(page, 'rh1', 5);
    await expect(page.locator('[data-card]').first()).toBeVisible();
    await expect(page.locator('pre.snippet-code')).toHaveCount(0);
    await openStop(page, 'rh1', 6);
    await expect(page.getByRole('heading', { name: 'Reject blank widget names', exact: true })).toBeInViewport();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 6)}$`));
  });

  test('a stop inside a diff hunk uses the normal story view with the lines marked', async ({ app: page }) => {
    await openStop(page, 'rh1', 7);
    await expect(page.locator('pre.snippet-code')).toHaveCount(0);
    const marked = page.locator('[data-card] .l-hl');
    await expect.poll(() => marked.count()).toBeGreaterThanOrEqual(3);
    await expect(marked.first()).toBeInViewport();
    // The same card is the one the story shows without a trail; the rest of the story is still there.
    expect(await page.locator('[data-card]').count()).toBeGreaterThan(5);
    await expect(page.locator('[data-card].open', { has: page.locator('.l-hl') }).first()).toContainText('src/Widgets/WidgetService.cs');
  });

  test('the header does not move or resize between stops, and closing leaves the trail', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    const box = () => page.locator('.trail-sticky').evaluate((el) => {
      const r = el.getBoundingClientRect();
      return [Math.round(r.top), Math.round(r.height), Math.round(r.width)];
    });
    const first = await box();
    for (let i = 1; i < 8; i++) {
      await page.getByRole('button', { name: 'Next stop' }).click();
      await expect(page.locator('#stop-h')).toContainText(`Stop ${i + 1} of`);
      expect(await box(), `stop ${i + 1}`).toEqual(first);
    }
    await page.getByRole('button', { name: 'Close rabbit hole' }).click();
    await expect(page).toHaveURL(new RegExp(`${RH}(\\?.*)?$`));
    await expect(page.locator('.trail-bar')).toHaveCount(0);
    await expect(page.getByText(/Reviewed \d+ of 26/)).toBeVisible();
    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 7)}$`));
    await expect(page.locator('.trail-bar')).toBeVisible();
  });

  test('the summary is always in the header; the stop note is its own block, collapsible and remembered', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await expect(page.locator('.trail-bar #trail-summary')).toContainText('Follow the default colour');
    await expect(page.getByRole('button', { name: 'About this rabbit hole' })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Note', exact: true })).toHaveCount(0);
    const note = page.locator('.trail-notebox #trail-note');
    await expect(note).toContainText('is the new option');
    await expect(page.locator('.trail-notebox')).toContainText('Note for stop 1: WidgetDefaults.cs L5-8');
    // The summary stays on every stop; the note changes.
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.locator('#trail-summary')).toContainText('Follow the default colour');
    await expect(note).toContainText('takes a colour');
    const toggle = page.getByRole('button', { name: 'Hide note' });
    await expect(toggle).toHaveAttribute('aria-expanded', 'true');
    await toggle.click();
    await expect(page.locator('#trail-note')).toHaveCount(0);
    await expect(page.locator('#trail-summary')).toBeVisible();
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.locator('#trail-note')).toHaveCount(0);
    await page.reload();
    await expect(page.getByRole('button', { name: 'Show note' })).toHaveAttribute('aria-expanded', 'false');
    await page.getByRole('button', { name: 'Show note' }).click();
    await expect(page.locator('#trail-note')).toBeVisible();
  });

  test('a long summary is clamped with a more toggle and stays reachable in full', async ({ app: page }) => {
    const long = Array.from({ length: 40 }, (_, i) => `Sentence number ${i} explains this rabbit hole.`).join(' ');
    await page.route('**/api/story/**', async (route) => {
      const res = await route.fetch();
      const j = await res.json();
      j.tours.find((t: { id: string }) => t.id === 'rh1').summary = long;
      await route.fulfill({ response: res, json: j });
    });
    await openStop(page, 'rh1', 0);
    const more = page.getByRole('button', { name: 'more', exact: true });
    await expect(more).toBeVisible();
    const clamped = await page.locator('#trail-summary').evaluate((el) => el.clientHeight);
    expect(clamped).toBeLessThanOrEqual(56);
    await more.click();
    await expect(page.getByRole('button', { name: 'less', exact: true })).toHaveAttribute('aria-expanded', 'true');
    expect(await page.locator('#trail-summary').evaluate((el) => el.clientHeight)).toBeGreaterThan(clamped);
    await expect(page.locator('#trail-summary')).toContainText('Sentence number 39');
  });
});

test.describe('code states', () => {
  test.use({ tolerateResourceErrors: true });

  test('a file that is not fetched shows the exact command, copyable, and nothing is fetched', async ({ app: page }) => {
    const command = 'prtool files fetch --snapshot fixtures/raw/example-org/example-repo/42 --repo example-org/shared-kit --ref ' + KIT_SHA + ' src/Defaults/Colours.cs';
    const calls: string[] = [];
    await page.context().grantPermissions(['clipboard-read', 'clipboard-write']);
    await page.route('**/api/file/**', async (r) => {
      calls.push(r.request().url());
      await r.fulfill({ status: 404, json: { status: 'not-fetched', command } });
    });
    await openStop(page, 'rh1', 2);
    await expect(page.getByRole('heading', { name: 'This file has not been fetched' })).toBeVisible();
    await expect(page.getByLabel('Fetch command')).toHaveText(command);
    await page.getByRole('button', { name: 'Copy command' }).click();
    await expect(page.getByText('Copied.')).toBeVisible();
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(command);
    // Only the one GET for this stop; the viewer starts no fetch of its own.
    expect(calls).toHaveLength(1);
    // The stop's note and navigation still work.
    await expect(page.getByText('The shared kit decides the fallback')).toBeVisible();
    await page.getByRole('button', { name: 'Up', exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
  });

  test('shows loading, then an error with Retry', async ({ app: page }) => {
    let n = 0;
    await page.route('**/api/file/**', async (r) => {
      n++;
      await new Promise((res) => setTimeout(res, 400));
      if (n === 1) return r.fulfill({ status: 500, json: { status: 'cache-error' } });
      return r.continue();
    });
    await page.goto(stop('rh1', 0));
    await expect(page.getByText('Loading code…')).toBeVisible();
    await expect(page.getByRole('alert')).toContainText('cache');
    await page.getByRole('button', { name: 'Retry' }).click();
    await expect(page.locator('pre.snippet-code')).toContainText('DefaultColour');
  });

  test('network failure and malformed bodies are errors, never a blank box', async ({ app: page }) => {
    await page.route('**/api/file/**', (r) => r.fulfill({ status: 200, json: { lines: 'nope' } }));
    await page.goto(stop('rh1', 0));
    await expect(page.getByRole('alert')).toContainText('could not read');
    await page.unroute('**/api/file/**');
    await page.route('**/api/file/**', (r) => r.abort());
    await page.getByRole('button', { name: 'Retry' }).click();
    await expect(page.getByRole('alert')).toContainText('Could not reach the server');
  });

  test('file text is shown as text, never as markup', async ({ app: page }) => {
    const evil = '<img src=x onerror=window.__pwned=1><script>window.__pwned=2</script>';
    await page.route('**/api/file/**', (r) =>
      r.fulfill({ json: { path: 'src/Widgets/WidgetOptions.cs', side: 'head', repo: null, sha: null, totalLines: 1, from: 1, to: 1, truncated: false, lines: [{ n: 1, text: evil }] } }),
    );
    await page.goto(stop('rh1', 0));
    await expect(page.locator('pre.snippet-code')).toContainText(evil);
    expect(await page.evaluate(() => (window as unknown as { __pwned?: number }).__pwned)).toBeUndefined();
    expect(await page.locator('pre.snippet-code img, pre.snippet-code script').count()).toBe(0);
  });
});

test.describe('routes', () => {
  test('an unknown trail id and an out-of-range stop are clear errors with the tree still usable', async ({ app: page }) => {
    await page.goto(stop('nope', 0));
    await expect(page.getByRole('alert')).toContainText('Rabbit hole not found');
    await expect(page.getByRole('link', { name: 'Back to the story' })).toBeVisible();
    await expect(page.getByRole('navigation', { name: 'Groups' })).toBeVisible();
    await page.goto(stop('rh1', 99));
    await expect(page.getByRole('alert')).toContainText('No such stop');
    await page.getByRole('link', { name: 'Go to the first stop' }).click();
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of');
  });

  test.describe('invalid addresses', () => {
    test.use({ tolerateResourceErrors: true });

    for (const [name, url] of [
      ['a step with a leading zero', `${RH}/h/rh1/01`],
      ['a file view with no path', '/f/example-org/example-repo/42/rabbit-holes.json'],
      ['a file view with a traversal path', '/f/example-org/example-repo/42/rabbit-holes.json?path=../../etc/passwd'],
      ['a file view with inverted lines', '/f/example-org/example-repo/42/rabbit-holes.json?path=a.cs&lines=9-3'],
    ] as const) {
      test(`${name} shows an error, not a blank page`, async ({ app: page }) => {
        const res = await page.goto(url);
        expect(res).not.toBeNull();
        await expect(page.locator('body')).not.toBeEmpty();
        await expect(page.getByRole('main')).toBeVisible();
        await expect(page.getByRole('main')).toContainText(/not found|not valid|no such|Rabbit hole|Page not found|names no file|must/i);
      });
    }
  });

  test('addresses the server does not serve are refused by the server (404), not by a blank app', async ({ app: page }) => {
    for (const url of [`${RH}/h/rh1/-1`, `${RH}/h/%2e%2e/0`, '/nowhere', `${RH}/h/rh1/0/extra`]) {
      const res = await page.request.get(url);
      expect(res.status(), url).toBe(404);
    }
  });

  test('a file view of a touched file and of a context file', async ({ app: page }) => {
    await page.goto('/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FWidgets%2FWidgetOptions.cs&side=head&lines=3-5');
    await expect(page.locator('pre.snippet-code .l-hl')).toHaveCount(3);
    await page.goto(`/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FDefaults%2FColours.cs&side=head&lines=9&repo=example-org%2Fshared-kit&sha=${KIT_SHA}`);
    await expect(page.locator('.stop-meta .badge:not(.rhm-badge):not(.rv-count)')).toHaveText('shared-kit@aaaaaaa');
    await expect(page.locator('pre.snippet-code .l-hl')).toHaveCount(1);
    await expect(page.locator('pre.snippet-code .l-hl')).toContainText('Fallback');
  });

  test.describe('missing files', () => {
    test.use({ tolerateResourceErrors: true });

    test('a file that does not exist shows not fetched or not found, not a blank page', async ({ app: page }) => {
      await page.goto('/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FNope.cs&side=head');
      await expect(page.getByRole('heading', { name: 'This file has not been fetched' }).or(page.getByRole('alert'))).toBeVisible();
    });
  });
});

test.describe('accessibility basics', () => {
  test('landmarks, names, keyboard use and focus after a move', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await expect(page.getByRole('main', { name: 'Rabbit hole' })).toBeVisible();
    await expect(page.getByRole('navigation', { name: /Path from the start/ })).toBeVisible();
    await expect(page.getByRole('group', { name: 'Move through the rabbit hole' })).toBeVisible();
    await expect(page.getByRole('region', { name: 'Rabbit hole: Where the default colour comes from' })).toBeVisible();
    await expect(page.getByLabel('Code from src/Widgets/WidgetDefaults.cs')).toBeVisible();
    // The heading of the stop is focused on arrival, and after every move.
    await expect(page.locator('#stop-h')).toBeFocused();
    const next = page.getByRole('button', { name: 'Next stop' });
    await next.focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await expect(page.locator('#stop-h')).toBeFocused();
    await page.getByRole('button', { name: 'Previous stop' }).focus();
    await page.keyboard.press('Space');
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of');
    await expect(page.locator('#stop-h')).toBeFocused();
    // The snippet is reachable by keyboard for scrolling.
    await expect(page.locator('pre.snippet-code')).toHaveAttribute('tabindex', '0');
    // The stop list is a disclosure button.
    await expect(page.getByText('Stops', { exact: true })).toBeVisible();
  });

  test('every control has an accessible name', async ({ app: page }) => {
    await openStop(page, 'rh1', 2);
    const unnamed = await page.locator('main button, main a, nav a').evaluateAll((els) =>
      els.filter((e) => !((e.getAttribute('aria-label') ?? e.textContent ?? '').trim())).map((e) => e.outerHTML.slice(0, 80)),
    );
    expect(unnamed).toEqual([]);
  });
});

test.describe('safety', () => {
  test('the trail page keeps the CSP: no inline script, no foreign requests, no violations', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await expect(page.locator('pre.snippet-code[data-highlighted="true"]')).toBeVisible();
    expect(await page.locator('script:not([src])').count()).toBe(0);
    expect(await page.locator('[onclick], [onerror], [onload]').count()).toBe(0);
    // The fixture enforces: no securitypolicyviolation events, no console errors, same-origin requests only.
  });
});

test.describe('highlight styles and the accent', () => {
  test('four styles, switchable, persisted, used for diff and file stops, with wrap on', async ({ app: page }) => {
    await openStop(page, 'rh1', 1);
    const select = page.getByLabel('Highlight');
    const main = page.locator('main.main');
    const initial = await main.getAttribute('data-hl');
    expect(['A', 'B', 'C', 'D']).toContain(initial);
    await page.getByRole('button', { name: 'Wrap lines' }).click();
    for (const style of ['A', 'B', 'C', 'D']) {
      await select.selectOption(style);
      await expect(main).toHaveAttribute('data-hl', style);
      const shadow = await page.locator('.l-hl').first().evaluate((el) => getComputedStyle(el).boxShadow);
      expect(shadow, style).not.toBe('none');
      // Not colour alone: the marked lines carry a bar, a number in bold, a filled number or an outline.
      if (style === 'D') {
        const marker = await page.locator('.l-hl-s').first().evaluate((el) => getComputedStyle(el, '::before').content);
        expect(marker).toContain('▼');
      } else {
        const weight = await page.locator('.l-hl .gut').first().evaluate((el) => getComputedStyle(el).fontWeight);
        expect(Number(weight), style).toBeGreaterThanOrEqual(700);
      }
    }
    await select.selectOption('C');
    await page.reload();
    await expect(page.getByLabel('Highlight')).toHaveValue('C');
    // The diff case uses the same style.
    await openStop(page, 'rh1', 7);
    await expect(page.locator('[data-card] .l-hl').first()).toBeVisible();
    await expect(page.locator('main.main')).toHaveAttribute('data-hl', 'C');
    // The standalone file view offers it too.
    await page.goto('/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FWidgets%2FWidget.cs&side=head&lines=5-9');
    await expect(page.getByLabel('Highlight')).toHaveValue('C');
    await page.goto('/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FWidgets%2FWidget.cs&side=head');
    await expect(page.getByLabel('Highlight')).toHaveCount(0);
  });

  test('the accent band is contrasty in light and dark, and everything it paints goes when the trail is closed', async ({ app: page }) => {
    const ratio = async () =>
      page.evaluate(() => {
        const lum = (css: string) => {
          const c = document.createElement('canvas').getContext('2d')!;
          c.fillStyle = css;
          c.fillRect(0, 0, 1, 1);
          const [r, g, b] = Array.from(c.getImageData(0, 0, 1, 1).data).map((v) => {
            const x = v / 255;
            return x <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4;
          });
          return 0.2126 * r! + 0.7152 * g! + 0.0722 * b!;
        };
        const cr = (a: string, b: string) => {
          const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
          return (hi! + 0.05) / (lo! + 0.05);
        };
        const bar = getComputedStyle(document.querySelector('.trail-bar')!);
        const title = getComputedStyle(document.querySelector('.trail-title')!);
        const page = getComputedStyle(document.body).backgroundColor;
        const mark = getComputedStyle(document.documentElement).getPropertyValue('--trail-mark').trim();
        const btn = getComputedStyle(document.querySelector('.trail-nav button')!);
        return { text: cr(title.color, bar.backgroundColor), band: cr(bar.backgroundColor, page), mark: cr(mark, page), button: cr(btn.color, btn.backgroundColor) };
      });
    await openStop(page, 'rh1', 1);
    for (const scheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme: scheme });
      const r = await ratio();
      expect(r.text, `${scheme} text on band`).toBeGreaterThanOrEqual(4.5);
      expect(r.button, `${scheme} button text`).toBeGreaterThanOrEqual(4.5);
      expect(r.mark, `${scheme} mark on page`).toBeGreaterThanOrEqual(3);
      expect(r.band, `${scheme} band vs page`).toBeGreaterThanOrEqual(3);
    }
    // The tree marks what the open trail visits and the open trail itself.
    await expect(page.locator('.trail-pip').first()).toBeVisible();
    await expect(page.locator('.rail-holes a[aria-current="page"]')).toHaveCount(1);
    await expect(page.locator('main.trailing')).toHaveCount(1);
    await page.getByRole('button', { name: 'Close rabbit hole' }).click();
    await expect(page.locator('main.trailing')).toHaveCount(0);
    await expect(page.locator('.trail-pip')).toHaveCount(0);
    await expect(page.locator('a[aria-current="page"]')).toHaveCount(0);
    await expect(page.locator('.trail-bar')).toHaveCount(0);
  });
});

test.describe('visual check', () => {
  test('screenshots: all four highlight styles in light and dark, the header, the tree', async ({ app: page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    for (const scheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme: scheme });
      await openStop(page, 'rh1', 2);
      await expect(page.locator('pre.snippet-code[data-highlighted="true"]')).toBeVisible();
      for (const style of ['A', 'B', 'C', 'D']) {
        await page.getByLabel('Highlight').selectOption(style);
        await page.waitForTimeout(150);
        await page.screenshot({ path: `test-results/highlight-${style}-${scheme}.png` });
      }
      await page.getByLabel('Highlight').selectOption('B');
      await openStop(page, 'rh1', 7);
      await expect.poll(() => page.locator('[data-card] .l-hl').count()).toBeGreaterThan(0);
      await expect(page.locator('[data-card] .l-hl').first()).toBeInViewport();
      await page.waitForTimeout(300);
      await page.screenshot({ path: `test-results/trail-diff-stop-${scheme}.png` });
      await page.goto(RH);
      await expect(page.getByRole('list', { name: 'Rabbit holes', exact: true }).first()).toBeVisible();
      await page.screenshot({ path: `test-results/trail-tree-${scheme}.png` });
    }
    await page.emulateMedia({ colorScheme: 'dark' });
    await openStop(page, 'rh1', 4);
    await page.getByRole('button', { name: 'Hide tree' }).click();
    await expect(page.locator('[data-card] .l-hl').first()).toBeInViewport();
    await page.waitForTimeout(300);
    await page.screenshot({ path: 'test-results/trail-dark-collapsed.png' });
  });
});

test.describe('header modes', () => {
  const header = (page: Page) => page.locator('label.hl-select', { hasText: 'Header' }).locator('select');
  const sticky = (page: Page) => page.locator('.trail-sticky');
  const chevron = (page: Page) => page.getByRole('button', { name: 'Rabbit hole details' });
  async function setMode(page: Page, mode: 'full' | 'slim' | 'inline'): Promise<void> {
    if ((await chevron(page).count()) > 0 && (await chevron(page).getAttribute('aria-expanded')) !== 'true') await chevron(page).click();
    await header(page).selectOption(mode);
    await expect(sticky(page)).toHaveClass(new RegExp(`mode-${mode}`));
  }
  const rect = (page: Page) =>
    sticky(page).evaluate((el) => {
      const r = el.getBoundingClientRect();
      return [Math.round(r.top), Math.round(r.height), Math.round(r.width)];
    });

  test('Full is the default; Slim and Inline are chosen live and remembered', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await expect(sticky(page)).toHaveClass(/mode-full/);
    await expect(header(page)).toHaveValue('full');
    await expect(header(page).locator('option')).toHaveText(['Full', 'Slim', 'Inline']);
    await setMode(page, 'slim');
    expect(await page.evaluate(() => localStorage.getItem('prtool.trail.header'))).toBe('slim');
    await page.reload();
    await expect(sticky(page)).toHaveClass(/mode-slim/);
    await setMode(page, 'inline');
    await page.reload();
    await expect(sticky(page)).toHaveClass(/mode-inline/);
    await setMode(page, 'full');
    await expect(page.locator('.trail-bar #trail-summary')).toBeVisible();
    // Anything else stored is the default.
    await page.evaluate(() => localStorage.setItem('prtool.trail.header', '<b>'));
    await page.reload();
    await expect(sticky(page)).toHaveClass(/mode-full/);
  });

  for (const mode of ['full', 'slim', 'inline'] as const) {
    test(`${mode}: the header does not move or resize from stop to stop`, async ({ app: page }) => {
      await page.addInitScript((m) => localStorage.getItem('prtool.trail.header') ?? localStorage.setItem('prtool.trail.header', m), mode);
      await openStop(page, 'rh1', 0);
      await expect(sticky(page)).toHaveClass(new RegExp(`mode-${mode}`));
      const first = await rect(page);
      if (mode !== 'full') expect(first[1]).toBeLessThanOrEqual(48);
      for (let i = 1; i < 8; i++) {
        await page.getByRole('button', { name: 'Next stop' }).click();
        await expect(page.locator('#stop-h')).toContainText(`Stop ${i + 1} of`);
        expect(await rect(page), `stop ${i + 1}`).toEqual(first);
      }
    });
  }

  test('slim: one line with the controls; the chevron opens summary and note, closes on moving, and shifts nothing', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'slim'));
    await openStop(page, 'rh1', 0);
    const bar = page.locator('.trail-slim');
    await expect(bar.getByRole('heading', { level: 2, name: 'Where the default colour comes from' })).toBeVisible();
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of 8');
    for (const name of ['Back to start', 'Up', 'Previous stop', 'Next stop', 'Close rabbit hole']) await expect(bar.getByRole('button', { name, exact: true })).toBeVisible();
    await expect(page.locator('#trail-summary')).toHaveCount(0);
    await expect(page.locator('#trail-note')).toHaveCount(0);
    const before = await rect(page);
    const codeTop = () => page.locator('pre.snippet-code').evaluate((el) => Math.round(el.getBoundingClientRect().top));
    const top0 = await codeTop();
    await chevron(page).click();
    await expect(chevron(page)).toHaveAttribute('aria-expanded', 'true');
    const panel = page.getByRole('region', { name: 'Rabbit hole details' });
    await expect(panel.locator('#trail-summary')).toContainText('Follow the default colour');
    await expect(panel.locator('#trail-note')).toContainText('is the new option');
    expect(await rect(page)).toEqual(before);
    expect(await codeTop()).toBe(top0);
    // Escape closes it, focus stays on the chevron.
    await page.keyboard.press('Escape');
    await expect(panel).toHaveCount(0);
    await chevron(page).click();
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.locator('#stop-h')).toContainText('Stop 2 of');
    await expect(page.getByRole('region', { name: 'Rabbit hole details' })).toHaveCount(0);
    await expect(chevron(page)).toHaveAttribute('aria-expanded', 'false');
    // The stops list and the settings are in the panel.
    await chevron(page).click();
    await page.getByRole('region', { name: 'Rabbit hole details' }).getByText('Stops', { exact: true }).click();
    await expect(page.getByRole('navigation', { name: 'Stops' }).getByRole('link')).toHaveCount(8);
    await expect(page.getByLabel('Highlight')).toBeVisible();
  });

  test('inline: the note is a banner above the first marked line, in a file stop', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'inline'));
    await openStop(page, 'rh1', 0);
    const snippet = page.locator('pre.snippet-code');
    const banner = snippet.getByRole('note', { name: 'Stop 1: WidgetDefaults.cs L5-8' });
    await expect(banner).toBeVisible();
    await expect(banner).toContainText('is the new option');
    // Directly above the first marked line, inside the code; the header holds no note block.
    const order = await snippet.evaluate((pre) => {
      const kids = Array.from(pre.children);
      const b = kids.findIndex((k) => k.classList.contains('stop-banner'));
      return { banner: b, next: kids[b + 1]?.className ?? '', nextLine: kids[b + 1]?.getAttribute('data-line') ?? '' };
    });
    expect(order.banner).toBeGreaterThanOrEqual(0);
    expect(order.next).toContain('l-hl-s');
    expect(order.nextLine).toBe('5');
    await expect(page.locator('.trail-notebox')).toHaveCount(0);
    await expect(page.locator('#trail-note')).toHaveCount(0);
    // Line numbering, the marked range and the code are as in the other modes.
    const numbers = () => snippet.locator('.gut').allTextContents();
    const inlineNumbers = await numbers();
    await expect(snippet.locator('.l-hl')).toHaveCount(4);
    await chevron(page).click();
    await header(page).selectOption('full');
    await expect(snippet.locator('.stop-banner')).toHaveCount(0);
    await expect(snippet.locator('.l-hl')).toHaveCount(4);
    expect(await numbers()).toEqual(inlineNumbers);
  });

  test('inline: Hide and Show are remembered, and the same choice drives the next stop', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.getItem('prtool.trail.header') ?? localStorage.setItem('prtool.trail.header', 'inline'));
    await openStop(page, 'rh1', 0);
    const banner = page.getByRole('note', { name: /^Stop 1:/ });
    await banner.getByRole('button', { name: 'Hide', exact: true }).click();
    await expect(banner.locator('.stop-banner-body')).toHaveCount(0);
    await expect(banner.getByRole('button', { name: 'Show', exact: true })).toHaveAttribute('aria-expanded', 'false');
    await page.reload();
    await expect(page.getByRole('note', { name: /^Stop 1:/ }).locator('.stop-banner-body')).toHaveCount(0);
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.getByRole('note', { name: /^Stop 2:/ }).locator('.stop-banner-body')).toHaveCount(0);
    await page.getByRole('note', { name: /^Stop 2:/ }).getByRole('button', { name: 'Show', exact: true }).click();
    await expect(page.getByRole('note', { name: /^Stop 2:/ })).toContainText('takes a colour');
  });

  test('inline: the banner is inside the diff card for a stop in a hunk, above the first marked line', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'inline'));
    await openStop(page, 'rh1', 4);
    const banner = page.locator('[data-card] pre.diff .stop-banner');
    await expect(banner).toHaveCount(1);
    await expect(banner).toHaveAttribute('role', 'note');
    const next = await banner.evaluate((el) => el.nextElementSibling?.className ?? '');
    expect(next).toContain('l-hl-s');
    // The banner and the marked range land together, below the sticky bar.
    await expect(banner).toBeInViewport();
    await expect(page.locator('[data-card] .l-hl').first()).toBeInViewport();
    const gap = await page.evaluate(() => {
      const bar = document.querySelector('.trail-sticky')!.getBoundingClientRect().bottom;
      return document.querySelector('.stop-banner')!.getBoundingClientRect().top - bar;
    });
    expect(gap).toBeGreaterThanOrEqual(-1);
    // Whole-file view of the same stop puts it in the file instead (the button lives in the details panel).
    await chevron(page).click();
    await page.getByRole('button', { name: 'View whole file' }).click();
    await expect(page.locator('pre.snippet-code .stop-banner')).toHaveCount(1);
    await expect(page.locator('[data-card]')).toHaveCount(0);
  });

  test('inline: a scrolled file stop lands the banner and the range together below the bar', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'inline'));
    await openStop(page, 'rh2', 0);
    const banner = page.locator('pre.snippet-code .stop-banner');
    await expect(banner).toBeVisible();
    await expect(page.locator('pre.snippet-code .l-hl').first()).toBeInViewport();
    await expect.poll(() =>
      page.evaluate(() => {
        const bar = document.querySelector('.trail-sticky')!.getBoundingClientRect().bottom;
        return document.querySelector('.stop-banner')!.getBoundingClientRect().top - bar;
      }),
    ).toBeGreaterThanOrEqual(-1);
  });

  test('inline: selecting and copying the code leaves the banner out; it is not a line', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'inline'));
    await openStop(page, 'rh1', 0);
    await expect(page.locator('pre.snippet-code .stop-banner')).toBeVisible();
    const selected = await page.locator('pre.snippet-code').evaluate((pre) => {
      const r = document.createRange();
      r.selectNodeContents(pre);
      const sel = window.getSelection()!;
      sel.removeAllRanges();
      sel.addRange(r);
      return sel.toString();
    });
    expect(selected).toContain('DefaultColour');
    expect(selected).not.toContain('is the new option');
    expect(selected).not.toContain('Stop 1:');
    expect(selected).not.toContain('Hide');
    const style = await page.locator('.stop-banner').evaluate((el) => getComputedStyle(el).userSelect);
    expect(style).toBe('none');
    // No line number belongs to it.
    expect(await page.locator('pre.snippet-code .stop-banner .gut').count()).toBe(0);
  });

  test('inline: with no code to show, the note stays under the slim bar', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'inline'));
    await openStop(page, 'rh1', 5); // a comment stop with no anchor in the data
    await expect(page.locator('.stop-banner')).toHaveCount(0);
    const block = page.locator('.trail-notebox.static');
    await expect(block).toBeVisible();
    await expect(block.locator('#trail-note')).toContainText('The agent comment that started this');
    await expect(block.getByRole('button', { name: 'Hide note' })).toHaveAttribute('aria-expanded', 'true');
    await expect(sticky(page)).not.toContainText('Note for stop');
    // A group stop with no note has nothing to show.
    await openStop(page, 'rh1', 6);
    await expect(page.locator('.stop-banner, .trail-notebox')).toHaveCount(0);
  });

  test.describe('file not fetched', () => {
    test.use({ tolerateResourceErrors: true });

    test('inline: a file that is not fetched shows the note under the bar, not nowhere', async ({ app: page }) => {
      await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'inline'));
      await page.route('**/api/file/**', (r) => r.fulfill({ status: 404, json: { status: 'not-fetched', command: 'prtool files fetch x' } }));
      await openStop(page, 'rh1', 0);
      await expect(page.getByRole('heading', { name: 'This file has not been fetched' })).toBeVisible();
      await expect(page.locator('.trail-notebox.static #trail-note')).toContainText('is the new option');
      await expect(page.locator('.stop-banner')).toHaveCount(0);
    });
  });

  test('every mode has named controls, a labelled region and a note role', async ({ app: page }) => {
    await page.addInitScript(() => localStorage.setItem('prtool.trail.header', 'slim'));
    await openStop(page, 'rh1', 0);
    await expect(page.getByRole('region', { name: 'Rabbit hole: Where the default colour comes from' })).toBeVisible();
    await expect(chevron(page)).toHaveAttribute('aria-controls', 'trail-panel');
    await chevron(page).focus();
    await page.keyboard.press('Enter');
    await expect(chevron(page)).toHaveAttribute('aria-expanded', 'true');
    await expect(page.getByRole('region', { name: 'Rabbit hole details' })).toBeVisible();
    const unnamed = await page.locator('.trail-sticky button, .trail-sticky a, .trail-sticky select').evaluateAll((els) =>
      els.filter((e) => !((e.getAttribute('aria-label') ?? e.textContent ?? '').trim()) && !(e as HTMLSelectElement).labels?.length).map((e) => e.outerHTML.slice(0, 80)),
    );
    expect(unnamed).toEqual([]);
  });

  test('screenshots: the three header modes on a file stop and a diff stop, light and dark', async ({ app: page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    for (const scheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme: scheme });
      for (const mode of ['full', 'slim', 'inline'] as const) {
        await page.addInitScript(() => undefined);
        await page.goto(stop('rh1', 1));
        await page.evaluate((m) => localStorage.setItem('prtool.trail.header', m), mode);
        for (const [kind, n] of [['file', 1], ['diff', 4]] as const) {
          await openStop(page, 'rh1', n);
          await expect(sticky(page)).toHaveClass(new RegExp(`mode-${mode}`));
          await expect(page.locator('.l-hl').first()).toBeInViewport();
          await page.waitForTimeout(350);
          await page.screenshot({ path: `test-results/header-${mode}-${kind}-${scheme}.png` });
        }
        if (mode === 'slim') {
          await chevron(page).click();
          await page.waitForTimeout(150);
          await page.screenshot({ path: `test-results/header-slim-panel-${scheme}.png` });
        }
      }
    }
  });
});
