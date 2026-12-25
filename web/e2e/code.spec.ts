import { expect, openStory, STORY, test } from './fixtures';
import { makeStory, routeStory } from './synthetic';

test('a C# card is highlighted, and copying excludes the gutters', async ({ app: page }) => {
  await openStory(page);
  const diff = page.locator('.diff[data-highlighted="true"]').first();
  await expect(diff).toBeVisible();
  await expect(diff.locator('.tok').first()).toBeVisible();

  const { copied, code } = await diff.evaluate((pre) => {
    const range = document.createRange();
    range.selectNodeContents(pre);
    const sel = window.getSelection()!;
    sel.removeAllRanges();
    sel.addRange(range);
    const lines = [...pre.querySelectorAll('.l')].map((l) => (l.querySelector('.code') as HTMLElement).textContent ?? '');
    return { copied: sel.toString(), code: lines };
  });
  const copiedLines = copied.split('\n').map((l) => l.trimEnd());
  expect(copiedLines.filter((l) => l !== '' || true)).toEqual(code.map((l) => l.trimEnd()));
  // gutters hold line numbers; none of them leaked into the copied text
  const gutters = await diff.locator('.gut').allTextContents();
  expect(gutters.some((g) => /\d/.test(g))).toBe(true);
  expect(copied).not.toMatch(/^\s*\d+\s*$/m);
  // markers are not selectable either
  expect(await diff.locator('.mk').first().evaluate((el) => getComputedStyle(el).userSelect)).toBe('none');
});

const colour = (loc: import('@playwright/test').Locator) => loc.evaluate((el) => getComputedStyle(el).color);

async function csharpCard(page: import('@playwright/test').Page) {
  await routeStory(page, makeStory(3));
  await page.goto(STORY);
  const diff = page.locator('.diff[data-highlighted="true"]').first();
  await expect(diff).toBeVisible();
  return diff;
}

test('C# doc comments are comment-coloured throughout; keywords and types differ', async ({ app: page }) => {
  const diff = await csharpCard(page);
  const doc = diff.locator('.l', { hasText: 'Finds an executable' }).first().locator('.code');
  const slashes = doc.locator('.tok', { hasText: '///' }).first();
  const sentence = doc.locator('.tok', { hasText: 'Finds an executable on PATH.' }).first();
  const comment = await colour(slashes);
  expect(await colour(sentence)).toBe(comment);
  const sig = diff.locator('.l', { hasText: 'RunAsync' }).first().locator('.code');
  const keyword = await colour(sig.locator('.tok', { hasText: /^public$/ }).first());
  expect(keyword).not.toBe(comment);
  const plain = await diff.evaluate((el) => getComputedStyle(el).color);
  const list = await colour(sig.locator('.tok', { hasText: /^List$/ }).first());
  expect(list).not.toBe(plain);
  expect(list).not.toBe(keyword);
  // the colours come from custom properties, not inline colour declarations
  expect(await slashes.evaluate((el) => (el as HTMLElement).style.getPropertyValue('--l'))).toMatch(/^#[0-9a-f]{3,8}$/i);
  expect(await slashes.evaluate((el) => (el as HTMLElement).style.color)).toBe('');
});

test('dark mode switches the token colours', async ({ app: page }) => {
  const diff = await csharpCard(page);
  const kw = diff.locator('.tok', { hasText: /^public$/ }).first();
  const light = await colour(kw);
  await page.emulateMedia({ colorScheme: 'dark' });
  const dark = await colour(kw);
  expect(dark).not.toBe(light);
  await page.emulateMedia({ colorScheme: 'light' });
  expect(await colour(kw)).toBe(light);
});

test('gutters show old and new numbers from the hunk header', async ({ app: page }) => {
  await openStory(page);
  const first = page.locator('.diff').first();
  const rows = await first.locator('.l').evaluateAll((ls) => ls.map((l) => [...l.querySelectorAll('.gut')].map((g) => g.textContent)));
  expect(rows[0]).toEqual(['', '']);
  expect(rows.some((r) => r[0] !== '' && r[1] !== '')).toBe(true);
});

test('wrap lines toggle works and persists', async ({ app: page }) => {
  const long = makeStory(2);
  (long.units[0] as { text: string }).text = `@@ -1,1 +1,1 @@\n+var s = "${'word '.repeat(80)}";\n`;
  await routeStory(page, long);
  await page.goto(STORY);
  const code = page.locator('.diff .l-add .code').first();
  await expect(code).toBeVisible();
  const h = async () => (await code.boundingBox())!.height;
  const single = await h();
  const scrolls = await page.locator('.diff').first().evaluate((el) => el.scrollWidth > el.clientWidth);
  expect(scrolls).toBe(true);
  await page.getByRole('button', { name: 'Wrap lines' }).click();
  await expect(page.getByRole('button', { name: 'Wrap lines' })).toHaveAttribute('aria-pressed', 'true');
  expect(await h()).toBeGreaterThan(single * 2);
  expect(await page.locator('.diff').first().evaluate((el) => el.scrollWidth > el.clientWidth)).toBe(false);
  await page.reload();
  await expect(page.getByRole('button', { name: 'Wrap lines' })).toHaveAttribute('aria-pressed', 'true');
  expect(await page.evaluate(() => localStorage.getItem('prtool.wrap'))).toBe('1');
  await page.getByRole('button', { name: 'Wrap lines' }).click();
  expect(await h()).toBe(single);
});

test('a 400-unit story with every card expanded stays responsive', async ({ app: page }, info) => {
  test.setTimeout(90_000);
  await routeStory(page, makeStory(400, { groups: 20 }));
  await page.addInitScript(() => {
    const w = window as unknown as { __long: number[] };
    w.__long = [];
    new PerformanceObserver((l) => l.getEntries().forEach((e) => w.__long.push(e.duration))).observe({ entryTypes: ['longtask'] });
  });
  await page.goto(STORY);
  await expect(page.getByText(/Reviewed 0 of 400/)).toBeVisible();
  await expect(page.locator('.diff')).toHaveCount(0);

  const t0 = Date.now();
  const clicked = await page.evaluate(() => {
    const buttons = [...document.querySelectorAll<HTMLButtonElement>('button[aria-label="Expand"]')];
    buttons.forEach((b) => b.click());
    return buttons.length;
  });
  expect(clicked).toBeGreaterThan(0);
  await expect(page.locator('.diff')).toHaveCount(400);
  const plainMs = Date.now() - t0;
  await expect(page.locator('.diff[data-highlighted="true"]')).toHaveCount(400, { timeout: 60_000 });
  const highlightedMs = Date.now() - t0;

  // Responsiveness: frame times while scrolling through the page, and a mark click after it.
  const frames = await page.evaluate(async () => {
    const times: number[] = [];
    let last = performance.now();
    for (let i = 0; i < 40; i++) {
      window.scrollBy(0, 1500);
      await new Promise<void>((r) => requestAnimationFrame(() => r()));
      const now = performance.now();
      times.push(now - last);
      last = now;
    }
    return times;
  });
  const worstFrame = Math.max(...frames);
  const t1 = Date.now();
  await page.getByRole('button', { name: 'Mark reviewed', exact: true }).first().evaluate((b: HTMLElement) => b.click());
  await expect(page.getByText(/Reviewed 1 of 400/)).toBeVisible();
  const markMs = Date.now() - t1;
  const longTasks = await page.evaluate(() => (window as unknown as { __long: number[] }).__long);
  const longest = Math.max(0, ...longTasks);
  const report = { plainMs, highlightedMs, worstFrameMs: Math.round(worstFrame), markMs, longestLongTaskMs: Math.round(longest), longTasks: longTasks.length };
  console.log('400-unit numbers', JSON.stringify(report));
  info.annotations.push({ type: 'numbers', description: JSON.stringify(report) });

  expect(plainMs).toBeLessThan(8_000);
  expect(highlightedMs).toBeLessThan(40_000);
  expect(longest).toBeLessThan(1_500);
  expect(worstFrame).toBeLessThan(1_000);
  expect(markMs).toBeLessThan(3_000);
});
