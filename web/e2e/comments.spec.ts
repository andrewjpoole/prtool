import type { Locator, Page, Route } from '@playwright/test';
import { expect, test } from './fixtures';

// GitHub comments in the viewer. Every /api/comments route is stubbed: this harness has no gh and must never post.
test.use({ tolerateResourceErrors: true });

const STORY = '/s/example-org/example-repo/42/story.json';
const BASE = '**/api/comments/example-org/example-repo/42';

interface Unit {
  id: string;
  path: string;
  unit: string;
  kind: string;
  new: { start: number; count: number } | null;
}

const comment = (id: string, over: Record<string, unknown> = {}) => ({ id, databaseId: 1, author: 'reviewer', body: 'Looks fine', createdAt: '2026-12-01T10:00:00Z', updatedAt: '2026-12-01T10:00:00Z', canUpdate: false, canDelete: false, pending: false, reactions: [], ...over });
const thread = (id: string, path: string, line: number, over: Record<string, unknown> = {}) => ({ id, resolved: false, outdated: false, path, side: 'RIGHT', line, startLine: null, startSide: null, originalLine: line, canResolve: true, canUnresolve: false, comments: [comment(`${id}-c1`)], ...over });

interface Stub {
  doc: Record<string, unknown>;
  previews: Record<string, unknown>[];
  ops: Record<string, unknown>[];
  gets: string[];
  failOp: { status: number; error: string; message?: string } | null;
  hold: Promise<void> | null;
  onOp: (body: Record<string, unknown>, doc: Record<string, unknown>) => void;
}

async function stub(page: Page, threads: unknown[], extra: Record<string, unknown> = {}): Promise<Stub> {
  const s: Stub = {
    doc: { schemaVersion: '1.0', kind: 'prtool-comments', viewer: { login: 'me' }, fetchedAt: new Date().toISOString(), truncated: false, threads, conversation: [], pendingReview: null, cached: true, refreshed: false, throttled: false, cacheDamaged: false, ...extra },
    previews: [],
    ops: [],
    gets: [],
    failOp: null,
    hold: null,
    onOp: () => undefined,
  };
  await page.route(BASE + '*', async (route: Route) => {
    s.gets.push(new URL(route.request().url()).search);
    await route.fulfill({ json: s.doc });
  });
  await page.route(`${BASE}/preview`, async (route) => {
    const body = route.request().postDataJSON() as Record<string, unknown>;
    s.previews.push(body);
    await route.fulfill({ json: { nonce: `n${s.previews.length}`, op: body['op'], target: { repo: 'example-org/example-repo', number: 42, login: 'me' }, summary: `Do ${String(body['op'])}`, expires: '2099-01-01T00:00:00Z' } });
  });
  await page.route(`${BASE}/op`, async (route) => {
    const body = route.request().postDataJSON() as Record<string, unknown>;
    s.ops.push(body);
    if (s.hold) await s.hold;
    if (s.failOp) return route.fulfill({ status: s.failOp.status, json: { error: s.failOp.error, message: s.failOp.message } });
    s.onOp(body, s.doc);
    await route.fulfill({ json: { ok: true, op: body['op'], comments: s.doc, refreshError: null } });
  });
  return s;
}

async function hunk(page: Page): Promise<{ u: Unit; line: number }> {
  const res = await page.request.get('/api/story/example-org/example-repo/42/story.json');
  const u = ((await res.json()) as { units: Unit[] }).units.find((x) => x.unit === 'hunk' && x.kind === 'modify' && x.new)!;
  return { u, line: u.new!.start };
}

const card = (page: Page, u: Unit): Locator => page.locator(`[data-card][data-unit="${u.id}"]`).first();

test.describe('reading', () => {
  test('a thread sits under its line, with a gutter icon; resolved is collapsed; outdated is grouped; suggestions are diffs; markdown is sanitised', async ({ app: page }) => {
    const { u, line } = await hunk(page);
    const evil = 'See [ok](https://example.com/x) and [bad](javascript:alert(1)) ![pic](https://example.com/p.png)\n\n```suggestion\nreplacement();\n```';
    await stub(page, [
      thread('T1', u.path, line, { comments: [comment('c1', { body: evil, reactions: [{ content: 'HEART', count: 2, viewerReacted: true }] })] }),
      thread('T2', u.path, line + 1, { resolved: true, comments: [comment('c2', { body: 'Resolved one' })] }),
      thread('T3', u.path, 999, { outdated: true, line: null, originalLine: 5, comments: [comment('c3', { body: 'Old news' })] }),
    ]);
    await page.goto(STORY);
    const c = card(page, u);
    const t1 = c.locator('[data-thread="T1"]');
    await expect(t1).toBeVisible();
    await expect(t1.getByRole('link', { name: 'ok' })).toHaveAttribute('href', 'https://example.com/x');
    await expect(t1.locator('a[href^="javascript"]')).toHaveCount(0);
    await expect(t1.locator('img')).toHaveCount(0);
    await expect(t1.locator('.cm-suggestion .l-add')).toContainText('replacement();');
    await expect(t1.getByRole('button', { name: /heart, 2, you reacted/ })).toBeVisible();
    // The line before the thread carries the icon with a name.
    await expect(c.getByRole('button', { name: /^Conversation: reviewer/ }).first()).toBeVisible();
    // Resolved: collapsed to one line, opens on demand.
    await expect(c.locator('[data-thread="T2"]')).toHaveCount(0);
    await c.getByRole('button', { name: /Resolved.*Show conversation/ }).click();
    await expect(c.locator('[data-thread="T2"]')).toBeVisible();
    // Outdated: in its own group.
    await expect(c.locator('[data-thread="T3"]')).toBeHidden();
    await c.getByText('Outdated conversations (1)').click();
    await expect(c.locator('[data-thread="T3"]')).toBeVisible();
    // The toggle hides conversations and icons.
    await page.getByRole('button', { name: 'Comments', exact: true }).click();
    await expect(c.locator('[data-thread="T1"]')).toHaveCount(0);
    await expect(c.locator('.cm-glyph')).toHaveCount(0);
  });

  test('refresh asks gh once, shows how old the data is; opening the page asks only for the cache', async ({ app: page }) => {
    const { u } = await hunk(page);
    const s = await stub(page, []);
    await page.goto(STORY);
    await expect(card(page, u).locator('pre.diff')).toBeVisible();
    expect(s.gets.every((q) => q === '')).toBe(true);
    await page.getByRole('button', { name: 'Refresh comments from GitHub' }).click();
    await expect.poll(() => s.gets.filter((q) => q === '?refresh=1').length).toBe(1);
    await expect(page.getByText(/updated (just now|\d+s ago)/)).toBeVisible();
  });
});

test.describe('writing: preview, confirm, post', () => {
  test('a line comment: "+" opens the composer; posting needs no second dialog; nothing shows until GitHub confirms', async ({ app: page }) => {
    const { u, line } = await hunk(page);
    const s = await stub(page, []);
    s.onOp = (body, doc) => {
      (doc['threads'] as unknown[]).push(thread('NEW', u.path, line, { comments: [comment('cn', { author: 'me', body: String(body['body']), canUpdate: true, canDelete: true })] }));
    };
    await page.goto(STORY);
    const c = card(page, u);
    const row = c.locator('.l', { has: page.locator(`.gut-btn[data-n="${line}"][data-side="head"]`) }).first();
    await row.hover();
    await row.getByRole('button', { name: new RegExp(`Add comment`) }).click();
    const composer = c.getByRole('group', { name: /New comment on/ });
    await expect(composer).toBeVisible();
    // Suggestion button inserts a block prefilled with the line.
    await composer.getByRole('button', { name: /Insert a suggestion/ }).click();
    await expect(composer.getByRole('textbox')).toHaveValue(/^```suggestion\n.+\n```$/s);
    await composer.getByRole('textbox').fill('Please **check** this');
    await composer.getByRole('tab', { name: 'Preview' }).click();
    await expect(composer.locator('.cm-preview strong')).toHaveText('check');
    await composer.getByRole('tab', { name: 'Write' }).click();
    let release = () => {};
    s.hold = new Promise<void>((r) => (release = r));
    await composer.getByRole('button', { name: 'Add single comment' }).click();
    // Preview and op go back to back; while GitHub has not answered nothing is shown as posted.
    await expect(composer.getByRole('status')).toHaveText('Posting…');
    await expect.poll(() => s.ops.length).toBe(1);
    await expect(c.locator('[data-thread="NEW"]')).toHaveCount(0);
    await expect(page.getByRole('dialog')).toHaveCount(0);
    release();
    await expect(c.locator('[data-thread="NEW"]')).toBeVisible();
    expect(s.previews).toHaveLength(1);
    expect(s.ops[0]).toMatchObject({ op: 'comment-line', path: u.path, side: 'RIGHT', line, body: 'Please **check** this', nonce: 'n1' });
    expect(s.ops[0]!['pending']).toBeUndefined();
  });

  test('a failed write shows the error and nothing as posted; the text is kept', async ({ app: page }) => {
    const { u, line } = await hunk(page);
    const s = await stub(page, []);
    s.failOp = { status: 502, error: 'github-error', message: 'Unprocessable: line not in diff' };
    await page.goto(STORY);
    const c = card(page, u);
    const row = c.locator('.l', { has: page.locator(`.gut-btn[data-n="${line}"][data-side="head"]`) }).first();
    await row.hover();
    await row.getByRole('button', { name: 'Add comment' }).click();
    const composer = c.getByRole('group', { name: /New comment on/ });
    await composer.getByRole('textbox').fill('Will fail');
    await composer.getByRole('button', { name: 'Add single comment' }).click();
    await expect(composer.getByRole('alert')).toContainText('Unprocessable: line not in diff');
    await expect(composer.getByRole('alert')).toContainText('Nothing was posted');
    await expect(c.locator('[data-thread]')).toHaveCount(0);
    await expect(composer.getByRole('textbox')).toHaveValue('Will fail');
  });

  test('edit and delete only on your own comments; delete asks; reply and resolve go through the confirm step', async ({ app: page }) => {
    const { u, line } = await hunk(page);
    const s = await stub(page, [
      thread('T1', u.path, line, { comments: [comment('mine', { author: 'me', body: 'My words', canUpdate: true, canDelete: true }), comment('theirs', { body: 'Their words' })] }),
    ]);
    await page.goto(STORY);
    const t = card(page, u).locator('[data-thread="T1"]');
    await expect(t.locator('[data-comment="theirs"]').getByRole('button', { name: 'Comment actions' })).toHaveCount(0);
    const mine = t.locator('[data-comment="mine"]');
    await mine.getByRole('button', { name: 'Comment actions' }).click();
    await mine.getByRole('menuitem', { name: 'Edit' }).click();
    await mine.getByRole('textbox').fill('Edited words');
    await mine.getByRole('button', { name: 'Update comment' }).click();
    await expect.poll(() => s.ops.length).toBe(1);
    expect(s.ops[0]).toMatchObject({ op: 'edit', commentId: 'mine', body: 'Edited words' });
    // Delete asks inline on the comment (no modal); Cancel does nothing.
    await mine.getByRole('button', { name: 'Comment actions' }).click();
    await mine.getByRole('menuitem', { name: 'Delete' }).click();
    await expect(mine.getByText('Delete this comment?')).toBeVisible();
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await mine.getByRole('button', { name: 'Cancel' }).click();
    expect(s.ops).toHaveLength(1);
    await mine.getByRole('button', { name: 'Comment actions' }).click();
    await mine.getByRole('menuitem', { name: 'Delete' }).click();
    await mine.getByRole('button', { name: 'Delete', exact: true }).click();
    await expect.poll(() => s.ops.length).toBe(2);
    expect(s.ops[1]).toMatchObject({ op: 'delete', commentId: 'mine' });
    // Reply.
    await t.getByRole('button', { name: 'Reply…' }).click();
    await t.getByRole('textbox', { name: 'Reply' }).fill('Thanks');
    await t.getByRole('button', { name: 'Reply', exact: true }).click();
    await expect.poll(() => s.ops.length).toBe(3);
    expect(s.ops[2]).toMatchObject({ op: 'reply', threadId: 'T1', body: 'Thanks' });
    // Resolve.
    await t.getByRole('button', { name: 'Resolve conversation' }).click();
    await expect.poll(() => s.ops.length).toBe(4);
    expect(s.ops[3]).toMatchObject({ op: 'resolve', threadId: 'T1' });
  });

  test('pending review: the bar counts pending comments; Submit review asks for the type and goes through confirm', async ({ app: page }) => {
    const { u, line } = await hunk(page);
    const s = await stub(page, [thread('P1', u.path, line, { comments: [comment('pc', { author: 'me', pending: true, body: 'Draft', canUpdate: true, canDelete: true })] })], {
      pendingReview: { id: 'PRR_1', comments: [{ id: 'pc', threadId: 'P1', path: u.path, side: 'RIGHT', line, startLine: null, body: 'Draft' }] },
    });
    await page.goto(STORY);
    await expect(card(page, u).locator('[data-comment="pc"] .cm-pending')).toHaveText('Pending');
    const review = page.getByRole('button', { name: /^Review \(1 pending\)/ });
    await review.click();
    const d = page.getByRole('dialog', { name: 'Finish your review' });
    await expect(d).toContainText('1 pending comment');
    await d.getByRole('radio', { name: /Request changes/ }).check();
    await d.getByRole('textbox').fill('Please fix');
    await d.getByRole('button', { name: 'Submit review' }).click();
    await expect.poll(() => s.ops.length).toBe(1);
    expect(s.ops[0]).toMatchObject({ op: 'review-submit', event: 'REQUEST_CHANGES', body: 'Please fix' });
  });

  test('the PR conversation lists comments above the files and has its own composer', async ({ app: page }) => {
    const s = await stub(page, [], { conversation: [comment('v1', { body: 'Overall good' })] });
    await page.goto(STORY);
    const conv = page.locator('.cm-conversation');
    await expect(conv).toContainText('Overall good');
    await conv.getByRole('textbox', { name: 'Comment on the pull request' }).fill('Merge when green');
    await conv.getByRole('button', { name: 'Comment', exact: true }).click();
    await expect.poll(() => s.ops.length).toBe(1);
    expect(s.ops[0]).toMatchObject({ op: 'conversation-add', body: 'Merge when green' });
  });

test.describe('commenting on lines and ranges', () => {
  /** A removed line of a modified hunk: its old line number and text. */
  async function removed(page: Page): Promise<{ u: Unit; old: number; code: string }> {
    const res = await page.request.get('/api/story/example-org/example-repo/42/story.json');
    const units = ((await res.json()) as { units: (Unit & { text: string })[] }).units.filter((x) => x.unit === 'hunk');
    for (const u of units) {
      const lines = u.text.replace(/\n$/, '').split('\n');
      const m = /^@@ -(\d+)/.exec(lines[0] ?? '');
      if (!m) continue;
      let old = Number(m[1]);
      for (const l of lines.slice(1)) {
        if (l.startsWith('-')) return { u, old, code: l.slice(1) };
        if (!l.startsWith('+') && !l.startsWith('\\')) old++;
      }
    }
    throw new Error('fixture has no removed line');
  }

  test('a removed line takes a comment on the old side (LEFT)', async ({ app: page }) => {
    const { u, old } = await removed(page);
    const s = await stub(page, []);
    await page.goto(STORY);
    const c = card(page, u);
    const row = c.locator('.l.l-del', { has: page.locator(`.gut-btn[data-n="${old}"][data-side="base"]`) }).first();
    await row.hover();
    await row.getByRole('button', { name: new RegExp(`Add comment`) }).click();
    const composer = c.getByRole('group', { name: /New comment on/ });
    await expect(composer).toContainText(`old line ${old}`);
    await composer.getByRole('textbox').fill('Why remove this?');
    await composer.getByRole('button', { name: 'Add single comment' }).click();
    await expect.poll(() => s.ops.length).toBe(1);
    expect(s.ops[0]).toMatchObject({ op: 'comment-line', path: u.path, side: 'LEFT', line: old });
  });

  test('select a range, then Comment in the selection toolbar; a drag on the "+" does the same', async ({ app: page }) => {
    const { u, line } = await hunk(page);
    const s = await stub(page, []);
    await page.goto(STORY);
    const c = card(page, u);
    await c.locator(`.gut-btn[data-n="${line}"][data-side="head"]`).click();
    await c.locator(`.gut-btn[data-n="${line + 1}"][data-side="head"]`).click({ modifiers: ['Shift'] });
    const bar = c.getByRole('group', { name: 'Selected lines' });
    await bar.getByRole('button', { name: `Comment on lines ${line}-${line + 1}` }).click();
    const composer = c.getByRole('group', { name: /New comment on/ });
    await expect(composer).toContainText(`lines ${line}-${line + 1}`);
    await composer.getByRole('textbox').fill('Both lines');
    await composer.getByRole('button', { name: 'Start a review' }).click();
    await expect.poll(() => s.ops.length).toBe(1);
    expect(s.ops[0]).toMatchObject({ op: 'comment-line', path: u.path, side: 'RIGHT', startLine: line, line: line + 1, pending: true });
    // Drag from one "+" to the next.
    await page.reload();
    const a = c.locator('.l', { has: page.locator(`.gut-btn[data-n="${line}"][data-side="head"]`) }).first();
    const b = c.locator('.l', { has: page.locator(`.gut-btn[data-n="${line + 1}"][data-side="head"]`) }).first();
    await a.hover();
    const from = await a.locator('.cm-add').boundingBox();
    await page.mouse.move(from!.x + 5, from!.y + 5);
    await page.mouse.down();
    await b.hover();
    const to = await b.locator('.cm-add').boundingBox();
    await page.mouse.move(to!.x + 5, to!.y + 5);
    await page.mouse.up();
    await expect(c.getByRole('group', { name: /New comment on/ })).toContainText(`lines ${line}-${line + 1}`);
  });

  test('lines GitHub cannot take a comment on show a disabled "+" with the reason, in revealed whole-file lines and in the selection toolbar', async ({ app: page }) => {
    const { u, line } = await hunk(page);
    await stub(page, []);
    await page.route('**/api/file/**', (r) => r.fulfill({ json: { path: u.path, side: 'head', repo: null, sha: null, totalLines: 400, from: 1, to: 400, truncated: false, lines: Array.from({ length: 400 }, (_, i) => ({ n: i + 1, text: `line ${i + 1}` })) } }));
    await page.goto(STORY);
    const c = card(page, u);
    await c.getByRole('button', { name: 'Show whole file' }).click();
    const far = c.locator('.l', { has: page.locator('.gut-btn[data-n="400"][data-side="head"]') }).first();
    await far.scrollIntoViewIfNeeded();
    const off = far.locator('.cm-add.cm-off');
    await expect(off).toHaveAttribute('aria-disabled', 'true');
    await expect(off).toHaveAttribute('data-gtip-text', 'GitHub only allows comments on lines in the diff.');
    await off.click({ force: true });
    await expect(page.getByRole('status').filter({ hasText: 'GitHub only allows comments on lines in the diff.' })).toBeAttached();
    // The same for a selection outside the diff.
    await c.locator('.gut-btn[data-n="400"][data-side="head"]').click();
    await expect(c.getByRole('button', { name: 'Comment on line 400', exact: true })).toHaveAttribute('aria-disabled', 'true');
    // Inside the hunk the "+" is a real button, focusable, and faintly visible on hover.
    const inside = c.locator('.l', { has: page.locator(`.gut-btn[data-n="${line}"][data-side="head"]`) }).first();
    await inside.hover();
    await expect(inside.locator('.cm-add').first()).not.toHaveCSS('opacity', '0');
    await inside.locator('.cm-add').first().hover();
    await expect(inside.locator('.cm-add').first()).toHaveCSS('opacity', '1');
  });
});
});
