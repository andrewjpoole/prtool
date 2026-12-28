import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

// The fixture story with schema 1.2 trails (same PR snapshot as story.json, plus a context cache).
const RH = '/s/example-org/example-repo/42/rabbit-holes.json';
const stop = (tour: string, n: number) => `${RH}/h/${tour}/${n}`;
const KIT_SHA = 'a'.repeat(40);

async function openStop(page: Page, tour: string, n: number): Promise<void> {
  await page.goto(stop(tour, n));
  await expect(page.locator('#stop-h')).toContainText(`Stop ${n + 1}:`);
}

test.describe('rabbit-hole tree', () => {
  test('lists trails under their group and at the top, with stop counts and progress', async ({ app: page }) => {
    await page.goto(RH);
    const rail = page.getByRole('navigation', { name: 'Groups' });
    const holes = rail.getByRole('list', { name: 'Rabbit holes' });
    await expect(holes).toHaveCount(3);
    const first = rail.getByRole('link', { name: 'Where the default colour comes from' });
    await expect(first).toHaveAttribute('href', stop('rh1', 0));
    // Under group g0 (its parent item), with its count and 0 of 7 seen.
    const g0 = rail.locator('li', { has: page.getByRole('button', { name: 'Harden widget creation' }) }).first();
    await expect(g0.getByRole('link', { name: 'Where the default colour comes from' })).toBeVisible();
    await expect(first.locator('xpath=..').getByText('7 stops')).toBeVisible();
    await expect(first.locator('xpath=..').getByText('0/7')).toBeVisible();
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
    const holes = page.getByRole('list', { name: 'Rabbit holes' });
    await expect(holes).toHaveCount(1);
    await holes.getByRole('link', { name: 'Why widget creation changed' }).click();
    await expect(page).toHaveURL(/\/story\.json\/h\/t1\/0$/);
    await expect(page.locator('#stop-h')).toContainText('Stop 1:');
    // A linear tour: every stop is at depth 0, so Up is never possible.
    await expect(page.getByRole('button', { name: 'Up', exact: true })).toBeDisabled();
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.getByRole('button', { name: 'Up', exact: true })).toBeDisabled();
  });
});

test.describe('a trail', () => {
  test('opens from a URL: header, code, highlighted anchor lines, path and range', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await expect(page.getByRole('heading', { level: 2, name: 'Where the default colour comes from' })).toBeVisible();
    await expect(page.getByText('Follow the')).toBeVisible();
    await expect(page.locator('.crumbs')).toContainText('WidgetDefaults.cs L5-8');
    await expect(page.getByText('Stop 1 of 7')).toBeVisible();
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
    const items = page.getByRole('navigation', { name: 'Stops' }).getByRole('listitem');
    await expect(items).toHaveCount(7);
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
    await expect(page.locator('#stop-h')).toContainText('Stop 3:');
    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 2:');
    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 0)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 1:');
    await page.goForward();
    await expect(page.locator('#stop-h')).toContainText('Stop 2:');
    await page.reload();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 2:');
    await expect(page.locator('pre.snippet-code')).toContainText('Colour = colour');
  });

  test('the stop list and the Up button also push history entries', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await page.getByRole('navigation', { name: 'Stops' }).getByRole('link', { name: /IWidgetFactory/ }).click();
    await expect(page.locator('#stop-h')).toContainText('Stop 4:');
    await page.getByRole('button', { name: 'Up', exact: true }).click();
    await expect(page.locator('#stop-h')).toContainText('Stop 1:');
    await page.goBack();
    await expect(page.locator('#stop-h')).toContainText('Stop 4:');
    await page.goBack();
    await expect(page.locator('#stop-h')).toContainText('Stop 1:');
  });

  test('a deep link opens in a fresh tab', async ({ app: page }) => {
    const tab = await page.context().newPage();
    const problems: string[] = [];
    tab.on('console', (m) => m.type() === 'error' && problems.push(m.text()));
    await tab.goto(stop('rh1', 3));
    await expect(tab.locator('#stop-h')).toContainText('Stop 4:');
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

  test('Show whole file widens the window', async ({ app: page }) => {
    await openStop(page, 'rh2', 0);
    const snippet = page.locator('pre.snippet-code');
    await expect(snippet).toContainText('Shade17');
    await expect(snippet).not.toContainText('Shade01');
    await expect(snippet).toContainText('lines above');
    await expect(snippet.locator('.l-hl')).toHaveCount(3);
    const toggle = page.getByRole('button', { name: 'Show whole file' });
    await toggle.click();
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
    await expect(snippet).toContainText('Shade01');
    await expect(snippet).not.toContainText('lines above');
    await toggle.click();
    await expect(snippet).not.toContainText('Shade01');
    // Moving on resets the toggle.
    await toggle.click();
    await page.getByRole('button', { name: 'Next stop' }).click();
    await expect(page.getByRole('button', { name: 'Show whole file' })).toHaveAttribute('aria-pressed', 'false');
  });

  test('comment and group stops link into the story', async ({ app: page }) => {
    await openStop(page, 'rh1', 5);
    await expect(page.getByRole('main').getByText(/The core change is this guard/)).toHaveCount(0); // the payload has no comment text today
    await openStop(page, 'rh1', 6);
    await page.getByRole('button', { name: 'Open group in the story' }).click();
    await expect(page.getByRole('heading', { name: 'Reject blank widget names' })).toBeInViewport();
  });

  test('Open file view shows the whole file with the range marked', async ({ app: page }) => {
    await openStop(page, 'rh1', 1);
    await page.getByRole('link', { name: 'Open file view' }).click();
    await expect(page).toHaveURL(/\/f\/example-org\/example-repo\/42\/rabbit-holes\.json\?path=src%2FWidgets%2FWidget\.cs&side=head&lines=5-9$/);
    await expect(page.getByRole('heading', { level: 2 })).toHaveText('src/Widgets/Widget.cs');
    await expect(page.locator('pre.snippet-code .l-hl')).toHaveCount(5);
    await expect(page.locator('pre.snippet-code')).toContainText('namespace Example.Widgets');
    await page.goBack();
    await expect(page.locator('#stop-h')).toContainText('Stop 2:');
  });
});

test.describe('seen marks', () => {
  test('toggle per stop, persist across reload, show in the tree, never touch hunk progress', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    const seen = page.getByRole('button', { name: 'Seen', exact: true });
    await expect(seen).toHaveAttribute('aria-pressed', 'false');
    await seen.click();
    await expect(seen).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByText('1/7 seen')).toBeVisible();
    await expect(page.getByRole('navigation', { name: 'Groups' }).getByText('1/7')).toBeVisible();
    await expect(page.getByRole('navigation', { name: 'Stops' }).getByText('(seen)')).toHaveCount(1);
    await page.reload();
    await expect(page.getByRole('button', { name: 'Seen', exact: true })).toHaveAttribute('aria-pressed', 'true');
    // Ids only: nothing but step numbers is stored for the trail.
    const stored = await page.evaluate(() => Object.entries(localStorage).filter(([k]) => k.startsWith('prtool.seen.')));
    expect(stored).toHaveLength(1);
    expect(stored[0]?.[1]).toBe('0');
    await page.getByRole('button', { name: 'Seen', exact: true }).click();
    await expect(page.getByText('0/7 seen')).toBeVisible();
    // Hunk review state is untouched.
    await page.goto('/s/example-org/example-repo/42/rabbit-holes.json');
    await expect(page.getByText('Reviewed 0 of 26')).toBeVisible();
  });

  test('Mark stop seen and go next', async ({ app: page }) => {
    await openStop(page, 'rh1', 0);
    await page.getByRole('button', { name: 'Mark stop seen and go next' }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 2:');
    await expect(page.getByRole('navigation', { name: 'Groups' }).getByText('1/7')).toBeVisible();
    await page.goBack();
    await expect(page.getByRole('button', { name: 'Seen', exact: true })).toHaveAttribute('aria-pressed', 'true');
    // On the last stop it marks and stays.
    await openStop(page, 'rh2', 1);
    await page.getByRole('button', { name: 'Mark stop seen', exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh2', 1)}$`));
    await expect(page.getByRole('button', { name: 'Seen', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByRole('navigation', { name: 'Groups' }).getByText('1/2')).toBeVisible();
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
    await expect(page.locator('#stop-h')).toContainText('Stop 1:');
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
    await expect(page.locator('.stop-meta .badge')).toHaveText('shared-kit@aaaaaaa');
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
    await expect(page.getByRole('navigation', { name: 'Stops' })).toBeVisible();
    await expect(page.getByRole('navigation', { name: /Path from the start/ })).toBeVisible();
    await expect(page.getByRole('group', { name: 'Move through the rabbit hole' })).toBeVisible();
    await expect(page.getByRole('region', { name: 'Where the default colour comes from' })).toBeVisible();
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
    await expect(page.locator('#stop-h')).toContainText('Stop 1:');
    await expect(page.locator('#stop-h')).toBeFocused();
    // Seen is a toggle button operable from the keyboard.
    const seen = page.getByRole('button', { name: 'Seen', exact: true });
    await seen.focus();
    await page.keyboard.press('Enter');
    await expect(seen).toHaveAttribute('aria-pressed', 'true');
    // The snippet is reachable by keyboard for scrolling.
    await expect(page.locator('pre.snippet-code')).toHaveAttribute('tabindex', '0');
    // The step counter is a polite live region.
    await expect(page.locator('.trail-count')).toHaveAttribute('aria-live', 'polite');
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
    await openStop(page, 'rh1', 4);
    await expect(page.locator('pre.snippet-code[data-highlighted="true"]')).toBeVisible();
    expect(await page.locator('script:not([src])').count()).toBe(0);
    expect(await page.locator('[onclick], [onerror], [onload]').count()).toBe(0);
    // The fixture enforces: no securitypolicyviolation events, no console errors, same-origin requests only.
  });
});

test.describe('visual check', () => {
  test('screenshots of the tree, a deep stop and the not-fetched state', async ({ app: page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await openStop(page, 'rh1', 2);
    await expect(page.locator('pre.snippet-code[data-highlighted="true"]')).toBeVisible();
    await page.screenshot({ path: 'test-results/trail-deep-stop.png' });
    await page.goto(RH);
    await expect(page.getByRole('list', { name: 'Rabbit holes' }).first()).toBeVisible();
    await page.screenshot({ path: 'test-results/trail-tree.png' });
    await page.goto(stop('rh2', 0));
    await expect(page.locator('pre.snippet-code .l-hl').first()).toBeVisible();
    await page.screenshot({ path: 'test-results/trail-window.png' });
  });
});
