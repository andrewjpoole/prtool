import type { Locator, Page } from '@playwright/test';
import { expect, test } from './fixtures';

// Rendered markdown in the diff cards and the file view, against the real server (PR 43, all synthetic).
const S43 = '/s/example-org/example-repo/43/story.json';
const FILE = (path: string, extra = '') => `/f/example-org/example-repo/43/story.json?path=${encodeURIComponent(path)}&side=head${extra}`;

async function open(page: Page, url = S43): Promise<void> {
  await page.goto(url);
  await expect(page.locator('.card').first()).toBeVisible();
}

const card = (page: Page, text: string | RegExp): Locator => page.locator('.card', { hasText: text });
const guide = (page: Page) => card(page, 'docs/guide.md').first();
const pricing = (page: Page) => card(page, 'docs/pricing.md').first();
const rendered = (c: Locator) => c.locator('.md-rendered').first();
const prefs = (page: Page) => page.evaluate(() => ({ view: localStorage.getItem('prtool.md.view'), layout: localStorage.getItem('prtool.md.layout') }));

test.describe('rendered markdown', () => {
  test('defaults to Rendered and side-by-side; both switches persist across reloads', async ({ app: page }) => {
    await open(page);
    const g = guide(page);
    await expect(rendered(g)).toBeVisible();
    await expect(g.locator('.md-diff.md-side').first()).toBeVisible();
    await expect(g.getByRole('button', { name: 'Rendered' }).first()).toHaveAttribute('aria-pressed', 'true');
    await expect(g.getByRole('button', { name: 'Side-by-side' }).first()).toHaveAttribute('aria-pressed', 'true');
    expect(await prefs(page)).toEqual({ view: null, layout: null });

    await g.getByRole('button', { name: 'Inline' }).first().click();
    await expect(g.locator('.md-diff.md-inline').first()).toBeVisible();
    expect(await prefs(page)).toEqual({ view: null, layout: 'inline' });
    await page.reload();
    await expect(guide(page).locator('.md-diff.md-inline').first()).toBeVisible();

    await guide(page).getByRole('button', { name: 'Raw' }).first().click();
    await expect(guide(page).locator('.md-rendered')).toHaveCount(0);
    await expect(guide(page).locator('.hunk, .code').first()).toBeVisible();
    // The layout switch only exists for Rendered.
    await expect(guide(page).getByRole('button', { name: 'Inline' })).toHaveCount(0);
    expect(await prefs(page)).toEqual({ view: 'raw', layout: 'inline' });
    await page.reload();
    await expect(guide(page).locator('.md-rendered')).toHaveCount(0);
    // One switch for every markdown view on the page.
    await expect(card(page, 'docs/pricing.md').first().locator('.md-rendered')).toHaveCount(0);
  });

  test('a markdown view shares one switch; other files are not affected', async ({ app: page }) => {
    await open(page);
    await expect(page.locator('.card .md-bar').first()).toBeVisible();
    await page.goto('/s/example-org/example-repo/42/story.json');
    await expect(page.locator('.card').first()).toBeVisible();
    // 42 has guideNN.md too, so those show the bar; the .cs hunk must not.
    const cs = card(page, 'WidgetService.cs').first();
    await expect(cs.locator('.md-bar')).toHaveCount(0);
  });

  test('side-by-side: old on the left, new on the right, rows aligned, words marked with more than colour', async ({ app: page }) => {
    await open(page);
    const g = guide(page);
    const heading = g.locator('.md-row.md-changed').first();
    await expect(heading.locator('.md-old')).toContainText('Getting started');
    await expect(heading.locator('.md-new')).toContainText('Quick start');
    await expect(heading.locator('.md-old del').first()).toBeVisible();
    await expect(heading.locator('.md-new ins').first()).toBeVisible();
    // Not colour alone: a gutter glyph with a name, and underline / strike-through.
    await expect(heading.locator('.md-glyph').first()).toHaveText('~');
    await expect(heading.locator('.md-glyph').first()).toHaveAttribute('aria-label', 'Changed');
    expect(await heading.locator('.md-new ins').first().evaluate((e) => getComputedStyle(e).textDecorationLine)).toContain('underline');
    expect(await heading.locator('.md-old del').first().evaluate((e) => getComputedStyle(e).textDecorationLine)).toContain('line-through');
    // Both sides of a row start at the same height.
    const [a, b] = await Promise.all([heading.locator('.md-old').boundingBox(), heading.locator('.md-new').boundingBox()]);
    expect(Math.abs(a!.y - b!.y)).toBeLessThan(1);
  });

  test('inline: one merged document with removed and added words', async ({ app: page }) => {
    await open(page);
    const g = guide(page);
    await g.getByRole('button', { name: 'Inline' }).first().click();
    const row = g.locator('.md-row.md-changed').first();
    await expect(row.locator('del').first()).toContainText('Getting');
    await expect(row.locator('ins').first()).toContainText('Quick');
    await expect(row).toContainText('start');
    await expect(row.locator('.md-glyph').first()).toHaveText('~');
  });

  test('a whitespace-only change is visible and says so', async ({ app: page }) => {
    await open(page);
    const ws = page.locator('.md-row.md-ws').first();
    await expect(ws).toBeVisible();
    await expect(ws.locator('.md-note').first()).toHaveText('Whitespace-only change: the text reads the same.');
    await expect(ws.locator('.md-glyph').first()).toHaveAttribute('aria-label', 'Whitespace-only change');
    await expect(ws.locator('.md-glyph').first()).toHaveText('␣');
    await expect(ws.locator('.md-ws').first()).toBeVisible();
    await expect(ws.locator('ins.md-ws, del.md-ws').first()).toBeVisible();
  });

  test('added and removed blocks, list items, code fences and links', async ({ app: page }) => {
    await open(page);
    const g = page.locator('.card', { hasText: 'docs/guide.md' });
    await expect(g.locator('.md-row.md-added li, .md-row.md-changed li ins').filter({ hasText: 'tags' }).first()).toBeVisible();
    await expect(g.locator('.md-row.md-changed pre.md-code ins').first()).toContainText('Colour.Teal');
    // The removed image is a placeholder, never a request (the fixture would fail on a foreign request).
    await expect(g.locator('.md-row.md-removed .md-img').first()).toContainText('Architecture diagram');
    await expect(page.locator('.md-rendered img')).toHaveCount(0);
    // A link whose address changed is marked.
    const link = g.locator('.md-linkchg').first();
    await expect(link).toBeVisible();
    await expect(link).toHaveAttribute('title', /Link target changed: https:\/\/docs\.example\.org\/design\/v1/);
  });

  test('tables: the changed cell, the removed row, the added row; a whole table added or removed', async ({ app: page }) => {
    await open(page);
    const p = pricing(page);
    const changed = p.locator('.md-new td.md-cell-changed').first();
    await expect(changed).toContainText('14');
    await expect(changed.locator('ins')).toContainText('14');
    await expect(p.locator('.md-old td.md-cell-changed').first().locator('del')).toContainText('12');
    await expect(p.locator('.md-old tr.md-removed').first()).toContainText('Legacy');
    await expect(p.locator('.md-new tr.md-added').first()).toContainText('Team');
    await expect(p.locator('.md-old tr.md-removed .md-glyph').first()).toHaveText('−');
    await expect(p.locator('.md-new tr.md-added .md-glyph').first()).toHaveText('+');
    // Rows stay aligned: a spacer row stands where the other side has none.
    await expect(p.locator('.md-new tr.md-gaprow').first()).toHaveCount(1);
    // The second pricing hunk: one table out, another in.
    const p2 = card(page, 'docs/pricing.md').nth(1);
    await expect(p2.locator('.md-old table tr.md-removed').first()).toContainText('Widgets');
    await expect(p2.locator('.md-new table tr.md-added').first()).toContainText('Extra seats');
  });

  test('an added file is all added, a deleted file all removed', async ({ app: page }) => {
    await open(page);
    const added = card(page, 'docs/release-notes.md').first();
    await expect(added.locator('.md-row.md-added').first()).toBeVisible();
    await expect(added.locator('.md-row:not(.md-added):not(.md-heads)')).toHaveCount(0);
    await expect(added.locator('.md-task').first()).toBeVisible();
    await expect(added.locator('table').first()).toContainText('Rendered markdown');
    const gone = card(page, 'docs/old-notes.md').first();
    await expect(gone.locator('.md-row.md-removed').first()).toBeVisible();
    await expect(gone.locator('.md-row:not(.md-removed):not(.md-heads)')).toHaveCount(0);
  });

  test('Mark reviewed still works per hunk in Rendered, and Raw says how to mark lines', async ({ app: page }) => {
    await open(page);
    const g = guide(page);
    await expect(g.locator('.md-hint').first()).toContainText('Switch to Raw to mark or comment on specific lines');
    await expect(g.locator('.gut-btn')).toHaveCount(0);
    await g.getByRole('button', { name: 'Raw' }).first().click();
    await expect(g.locator('.gut-btn').first()).toBeVisible();
    await expect(g.locator('.md-hint', { hasText: 'Switch to Raw' })).toHaveCount(0);
    await g.getByRole('button', { name: 'Rendered' }).first().click();
    await expect(rendered(g)).toBeVisible();
    // The review unit is the hunk: the same control, in either view.
    await expect(page.getByText('Reviewed 0 of 9')).toBeVisible();
    await g.getByRole('button', { name: /mark reviewed/i }).first().click();
    await expect(page.getByText('Reviewed 1 of 9')).toBeVisible();
  });

  test('the whole-file view renders markdown; a link to lines stays raw', async ({ app: page }) => {
    await page.goto(FILE('docs/release-notes.md'));
    await expect(page.locator('.md-doc')).toBeVisible();
    await expect(page.locator('.md-doc h1')).toHaveText('Release notes');
    await expect(page.locator('.md-doc table')).toBeVisible();
    await expect(page.locator('.md-doc .md-rm').first()).toBeHidden();
    await expect(page.locator('.md-doc img')).toHaveCount(0);
    await page.getByRole('button', { name: 'Raw' }).click();
    await expect(page.locator('pre.snippet-code')).toBeVisible();
    await page.getByRole('button', { name: 'Rendered' }).click();
    await expect(page.locator('.md-doc')).toBeVisible();
    await page.goto(FILE('docs/release-notes.md', '&lines=3-4'));
    await expect(page.locator('pre.snippet-code')).toBeVisible();
    await expect(page.locator('.md-doc')).toHaveCount(0);
    await expect(page.locator('.md-hint', { hasText: 'this link points at lines' })).toBeVisible();
  });

  test('the controls are named, and the changes are exposed to assistive technology', async ({ app: page }) => {
    await open(page);
    const g = guide(page);
    await expect(pricing(page).locator('.md-gaprow td').first()).toHaveAttribute('aria-hidden', 'true');
    await expect(g.getByRole('group', { name: 'Markdown view' }).first()).toBeVisible();
    await expect(g.getByRole('group', { name: 'Layout' }).first()).toBeVisible();
    await expect(g.getByRole('status').first()).toContainText(/\d+ added, \d+ removed, \d+ changed/);
    // Spacers are hidden from the accessibility tree; glyphs carry a name.
    for (const l of await g.locator('.md-glyph:not(:empty)').all()) await expect(l).toHaveAttribute('aria-label', /.+/);
  });

  test('untrusted markdown: no script, frame, image, svg, style or javascript: link ever reaches the page', async ({ app: page }) => {
    const evil = [
      '# Title <script>window.__x=1</script>',
      '',
      '<img src="https://track.example/p.gif" onerror="window.__x=2"> <svg onload="window.__x=3"></svg>',
      '',
      '<iframe src="javascript:window.__x=4"></iframe><style>body{display:none}</style>',
      '',
      '[click](javascript:window.__x=5) [data](data:text/html;base64,PHNjcmlwdD4=) [ok](https://ok.example/x)',
      '',
      '![remote](https://track.example/q.png) ![inline](data:image/png;base64,AAAA)',
      '',
      '| a | b |',
      '|---|---|',
      '| <script>1</script> | [x](javascript:1) |',
      '',
    ].join('\n');
    const diff = ['diff --git a/docs/evil.md b/docs/evil.md', 'new file mode 100644', '--- /dev/null', '+++ b/docs/evil.md', `@@ -0,0 +1,${evil.split('\n').length - 1} @@`, ...evil.split('\n').slice(0, -1).map((l) => '+' + l)].join('\n');
    await page.route('**/api/story/example-org/example-repo/43/story.json', async (route) => {
      const res = await route.fetch();
      const body = (await res.json()) as { units: { path: string; text: string; unit: string }[] };
      const u = body.units.find((x) => x.path === 'docs/release-notes.md' && x.unit === 'hunk');
      if (u) u.text = diff.slice(diff.indexOf('@@'));
      await route.fulfill({ response: res, json: body });
    });
    await open(page);
    const c = card(page, 'docs/release-notes.md').first();
    await expect(c.locator('.md-rendered')).toBeVisible();
    for (const sel of ['script', 'iframe', 'img', 'svg', 'style', 'object', 'embed', 'input']) await expect(c.locator(`.md-rendered ${sel}`)).toHaveCount(0);
    await expect(c.locator('.md-rendered [onerror], .md-rendered [onload], .md-rendered [onclick], .md-rendered [style]')).toHaveCount(0);
    const hrefs = await c.locator('.md-rendered a').evaluateAll((as) => as.map((a) => a.getAttribute('href')));
    expect(hrefs).toEqual(['https://ok.example/x']);
    await expect(c.locator('.md-rendered a').first()).toHaveAttribute('rel', 'noopener noreferrer nofollow');
    await expect(c.locator('.md-rendered')).toContainText('<script>window.__x=1</script>');
    await expect(c.locator('.md-img')).toHaveCount(2);
    expect(await page.evaluate(() => (window as unknown as { __x?: number }).__x)).toBeUndefined();
    await expect(page.locator('body')).toBeVisible();
  });

  test('a very large markdown file falls back to Raw with a note, and does not freeze the page', async ({ app: page }) => {
    const lines = Array.from({ length: 5000 }, (_, i) => `Line ${i} of a very long document with some **bold** text.`);
    const hunk = [`@@ -0,0 +1,${lines.length} @@`, ...lines.map((l) => '+' + l)].join('\n');
    await page.route('**/api/story/example-org/example-repo/43/story.json', async (route) => {
      const res = await route.fetch();
      const body = (await res.json()) as { units: { path: string; text: string; unit: string }[] };
      const u = body.units.find((x) => x.path === 'docs/release-notes.md' && x.unit === 'hunk');
      if (u) u.text = hunk;
      await route.fulfill({ response: res, json: body });
    });
    const t0 = Date.now();
    await open(page);
    const c = card(page, 'docs/release-notes.md').first();
    await expect(c.locator('.md-hint', { hasText: 'too large to render' })).toBeVisible();
    await expect(c.locator('.md-rendered')).toHaveCount(0);
    expect(Date.now() - t0).toBeLessThan(15_000);
    await expect(page.getByRole('button', { name: 'Raw' }).first()).toBeVisible();
  });

  for (const scheme of ['light', 'dark'] as const) {
    test(`screenshots (${scheme})`, async ({ app: page }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await open(page);
      await expect(rendered(pricing(page))).toBeVisible();
      await guide(page).scrollIntoViewIfNeeded();
      await guide(page).screenshot({ path: `test-results/markdown-side-${scheme}.png` });
      await pricing(page).screenshot({ path: `test-results/markdown-table-${scheme}.png` });
      await guide(page).getByRole('button', { name: 'Inline' }).first().click();
      await guide(page).screenshot({ path: `test-results/markdown-inline-${scheme}.png` });
      await card(page, 'docs/release-notes.md').first().screenshot({ path: `test-results/markdown-added-${scheme}.png` });
    });
  }
});
