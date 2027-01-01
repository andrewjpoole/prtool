import type { Locator, Page } from '@playwright/test';
import { expect, test } from './fixtures';

// A hunk whose changed lines are all covered by marked line ranges counts as reviewed (derived in the viewer; no server change).
const STORY = '/s/example-org/example-repo/42/story.json';

interface U {
  id: string;
  path: string;
  unit: string;
  kind: string;
  text: string;
}

/** The added (head) and removed (base) line spans of a hunk, one span per run of adjacent changed lines. */
function spans(text: string): { head: [number, number][]; base: [number, number][] } {
  const out = { head: [] as [number, number][], base: [] as [number, number][] };
  const m = /^@@ -(\d+)(?:,\d+)? \+(\d+)/.exec(text)!;
  let o = Number(m[1]);
  let n = Number(m[2]);
  const push = (list: [number, number][], v: number) => {
    const last = list[list.length - 1];
    if (last && last[1] === v - 1) last[1] = v;
    else list.push([v, v]);
  };
  for (const l of text.replace(/\n$/, '').split('\n').slice(1)) {
    if (l.startsWith('+')) push(out.head, n++);
    else if (l.startsWith('-')) push(out.base, o++);
    else if (!l.startsWith('\\')) {
      o++;
      n++;
    }
  }
  return out;
}

async function pick(page: Page): Promise<{ u: U; head: [number, number][]; base: [number, number][] }> {
  const res = await page.request.get('/api/story/example-org/example-repo/42/story.json');
  const units = ((await res.json()) as { units: U[] }).units.filter((x) => x.unit === 'hunk');
  const scored = units.map((u) => ({ u, ...spans(u.text) })).filter((x) => x.head.length + x.base.length >= 2 && x.head.length + x.base.length <= 4);
  const all = units.filter((u) => units.filter((v) => v.path === u.path).length === 1);
  const best = scored.find((x) => all.includes(x.u)) ?? scored[0]!;
  return best;
}

/** The synthetic changed files are not in the local cache, so the real server refuses line marks on them: stub the ranges endpoint with the same semantics, in memory. */
async function stubRanges(page: Page): Promise<{ held: () => number }> {
  const files = new Map<string, [number, number][]>();
  await page.route('**/api/review/**/ranges', async (r) => {
    const b = r.request().postDataJSON() as { path: string; side: string; op: 'mark' | 'unmark'; from: number; to: number };
    const key = `${b.side}|${b.path}`;
    const lo = Math.min(b.from, b.to);
    const hi = Math.max(b.from, b.to);
    let cur = files.get(key) ?? [];
    if (b.op === 'mark') cur = [...cur, [lo, hi] as [number, number]];
    else cur = cur.flatMap(([x, y]): [number, number][] => (y < lo || x > hi ? [[x, y]] : [...(x < lo ? [[x, lo - 1] as [number, number]] : []), ...(y > hi ? [[hi + 1, y] as [number, number]] : [])]));
    cur.sort((p, q) => p[0] - q[0]);
    const merged: [number, number][] = [];
    for (const [x, y] of cur) {
      const last = merged[merged.length - 1];
      if (last && x <= last[1] + 1) last[1] = Math.max(last[1], y);
      else merged.push([x, y]);
    }
    files.set(key, merged);
    await r.fulfill({ json: { path: b.path, side: b.side, repo: null, sha: null, totalLines: 1000, reviewedLines: merged.reduce((n, [x, y]) => n + y - x + 1, 0), ranges: merged } });
  });
  return { held: () => [...files.values()].reduce((n, v) => n + v.length, 0) };
}

const card = (page: Page, u: U): Locator => page.locator(`[data-card][data-unit="${u.id}"]`).first();
const markBtn = (c: Locator): Locator => c.locator('.card-head .mark');

async function markSpan(c: Locator, side: 'head' | 'base', [a, b]: [number, number]): Promise<void> {
  await c.locator(`.gut-btn[data-n="${a}"][data-side="${side}"]`).first().click();
  if (b !== a) await c.locator(`.gut-btn[data-n="${b}"][data-side="${side}"]`).first().click({ modifiers: ['Shift'] });
  await c.getByRole('group', { name: 'Selected lines' }).getByRole('button', { name: /^Mark .* reviewed$/ }).click();
  await expect(c.locator(`.gut-btn[data-n="${a}"][data-side="${side}"]`).first()).toHaveAttribute('aria-label', /reviewed$/);
}

test('marking several ranges that together cover a hunk flips its button; Hide reviewed hides it; un-marking clears the ranges', async ({ app: page }) => {
  const { u, head, base } = await pick(page);
  const ranges = await stubRanges(page);
  await page.goto(STORY);
  const c = card(page, u);
  await expect(markBtn(c)).toHaveText('Mark reviewed');
  const all: ['head' | 'base', [number, number]][] = [...head.map((s) => ['head', s] as ['head', [number, number]]), ...base.map((s) => ['base', s] as ['base', [number, number]])];
  for (const [i, [side, s]] of all.entries()) {
    // Not reviewed until the last range is in.
    await expect(markBtn(c)).toHaveText('Mark reviewed');
    await markSpan(c, side, s);
    if (i < all.length - 1) await expect(markBtn(c)).toHaveText('Mark reviewed');
  }
  await expect(markBtn(c)).toHaveText(/Unmark/);
  await expect(markBtn(c)).toHaveAttribute('aria-pressed', 'true');
  await expect(c).toHaveClass(/reviewed/);
  // It is derived: the server holds ranges, not a hunk mark.
  const server = (await (await page.request.get('/api/story/example-org/example-repo/42/story.json')).json()) as { reviewed: string[] };
  expect(server.reviewed).not.toContain(u.id);
  expect(ranges.held()).toBeGreaterThan(0);
  // Progress counts it.
  await expect(page.getByRole('status').filter({ hasText: /Reviewed [1-9]/ }).first()).toBeVisible();
  // Hide reviewed hides it.
  await page.getByRole('button', { name: 'Hide reviewed' }).click();
  await expect(page.locator(`[data-card][data-unit="${u.id}"]`)).toHaveCount(0);
  await page.getByRole('button', { name: 'Hide reviewed' }).click();
  await expect(c).toBeVisible();
  // Unmarking clears the ranges that cover its lines.
  await markBtn(card(page, u)).click();
  await expect(markBtn(card(page, u))).toHaveText('Mark reviewed');
  await expect.poll(() => ranges.held()).toBe(0);
});

test('removing one of the ranges un-derives it, and the hunk button marks it again by hand', async ({ app: page }) => {
  const { u, head, base } = await pick(page);
  const ranges = await stubRanges(page);
  await page.goto(STORY);
  const c = card(page, u);
  for (const s of head) await markSpan(c, 'head', s);
  for (const s of base) await markSpan(c, 'base', s);
  await expect(markBtn(c)).toHaveText(/Unmark/);
  const [side, s] = (head.length > 0 ? ['head', head[0]!] : ['base', base[0]!]) as ['head' | 'base', [number, number]];
  await c.locator(`.gut-btn[data-n="${s[0]}"][data-side="${side}"]`).first().click();
  if (s[1] !== s[0]) await c.locator(`.gut-btn[data-n="${s[1]}"][data-side="${side}"]`).first().click({ modifiers: ['Shift'] });
  await c.getByRole('group', { name: 'Selected lines' }).getByRole('button', { name: /^Unmark / }).click();
  await expect(markBtn(c)).toHaveText('Mark reviewed');
  await markBtn(c).click();
  await expect(markBtn(c)).toHaveText(/Unmark/);
  await markBtn(c).click();
  await expect(markBtn(c)).toHaveText('Mark reviewed');
  // A hand mark was not derived from lines, so un-marking it leaves the remaining line marks alone.
  expect(ranges.held()).toBeGreaterThan(0);
});

test('one range over the visible new-side lines of a hunk with removed lines flips it; the file header follows in the Files view', async ({ app: page }) => {
  const res = await page.request.get('/api/story/example-org/example-repo/42/story.json');
  const units = ((await res.json()) as { units: U[] }).units.filter((x) => x.unit === 'hunk' && x.kind === 'modify' && spans(x.text).base.length > 0);
  const u = units.find((x) => units.filter((v) => v.path === x.path).length === 1) ?? units[0]!;
  // First and last line that has a new-side number (added or context).
  const m = /^@@ -\d+(?:,\d+)? \+(\d+)/.exec(u.text)!;
  let n = Number(m[1]);
  const nums: number[] = [];
  for (const l of u.text.replace(/\n$/, '').split('\n').slice(1)) {
    if (l.startsWith('-') || l.startsWith('\\')) continue;
    nums.push(n++);
  }
  await stubRanges(page);
  await page.goto('/s/example-org/example-repo/42/story.json?view=files');
  const section = page.locator('section.file', { has: page.locator(`[data-card][data-unit="${u.id}"]`) });
  await expect(section.locator('.file-head .mark')).toHaveText('Mark file reviewed');
  const c = section.locator(`[data-card][data-unit="${u.id}"]`).first();
  // Only the new-side lines are selected: the removed lines are in between and are not in the selection.
  await c.locator(`.gut-btn[data-n="${nums[0]}"][data-side="head"]`).first().click();
  await c.locator(`.gut-btn[data-n="${nums[nums.length - 1]}"][data-side="head"]`).first().click({ modifiers: ['Shift'] });
  await c.getByRole('group', { name: 'Selected lines' }).getByRole('button', { name: /^Mark .* reviewed$/ }).click();
  if (units.filter((v) => v.path === u.path).length === 1) await expect(section.locator('.file-head .mark')).toHaveText(/Unmark file/);
  await expect(markBtn(c)).toHaveText(/Unmark/);
  // Un-marking the file clears those ranges.
  if (units.filter((v) => v.path === u.path).length === 1) {
    await section.locator('.file-head .mark').click();
    await expect(markBtn(c)).toHaveText('Mark reviewed');
  }
});
