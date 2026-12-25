import { shownPath, type GroupNode, type Model } from './model';
import type { ChangeClass } from './types';

/**
 * Group-editing operations, built from fixed templates. Ids always come from the loaded story model; free text only
 * ever becomes a title, rationale, summary, reason or tag. The server is the authority on every rule, this module
 * only refuses what is obviously wrong before a round trip.
 */

export type EditOp =
  | { op: 'createGroup'; title: string; id?: string; summary?: string; rationale?: string; parentId?: string; changeIds?: string[] }
  | { op: 'updateGroup'; id: string; title?: string; summary?: string | null; rationale?: string | null }
  | { op: 'moveChanges'; changeIds: string[]; to?: string }
  | { op: 'moveGroup'; id: string; parentId?: string }
  | { op: 'reorderGroups'; ids: string[]; parentId?: string }
  | { op: 'mergeGroups'; from: string[]; into: string }
  | { op: 'splitGroup'; id: string; title: string; changeIds: string[]; newId?: string }
  | { op: 'deleteGroup'; id: string; into?: string }
  | { op: 'reclassify'; changeIds: string[]; class: ChangeClass }
  | { op: 'updateChange'; id: string; reason?: string | null; tags?: string[] };

export type Built = { ok: true; op: EditOp } | { ok: false; error: string };

export const MAX_OPS = 500;
export const TITLE_MAX = 200;
export const TEXT_MAX = 4000;
export const ID_PATTERN = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;
export const TAG_PATTERN = /^(rename|move|format|generated|lockfile|test-only|config|infra|docs|mechanical-refactor|imports-only|whitespace-only|x-[a-z0-9]+(-[a-z0-9]+)*)$/;
export const CLASSES: readonly ChangeClass[] = ['trivial', 'supporting', 'significant'];

const fail = (error: string): Built => ({ ok: false, error });
const done = (op: EditOp): Built => ({ ok: true, op });

export function checkTitle(raw: string): string | null {
  const t = raw.trim();
  if (t.length < 1) return 'A title is required.';
  if (t.length > TITLE_MAX) return `The title is too long (max ${TITLE_MAX}).`;
  return null;
}

export function checkText(raw: string, what: string): string | null {
  return raw.length > TEXT_MAX ? `The ${what} is too long (max ${TEXT_MAX}).` : null;
}

export function checkNewId(raw: string): string | null {
  return raw === '' || ID_PATTERN.test(raw) ? null : 'An id starts with a letter and uses letters, digits, _ or - (max 64).';
}

/** Splits free text on commas and whitespace; every tag must be a schema tag or x-kebab, with no duplicates. */
export function parseTags(raw: string): { ok: true; tags: string[] } | { ok: false; error: string } {
  const tags = raw.split(/[\s,]+/).filter(Boolean);
  for (const t of tags) if (!TAG_PATTERN.test(t)) return { ok: false, error: `"${t}" is not a known tag (use a schema tag or x-your-tag).` };
  if (new Set(tags).size !== tags.length) return { ok: false, error: 'Tags must be unique.' };
  return { ok: true, tags };
}

const known = (model: Model, ids: readonly string[]) => ids.every((id) => model.changeById.has(id));

/* ---------- builders ---------- */

export function createGroup(model: Model, a: { title: string; changeIds: readonly string[]; parentId?: string; rationale?: string }): Built {
  const err = checkTitle(a.title) ?? checkText(a.rationale ?? '', 'rationale');
  if (err) return fail(err);
  if (a.changeIds.length === 0) return fail('Select at least one change for the new group.');
  if (!known(model, a.changeIds)) return fail('Unknown change.');
  if (a.parentId !== undefined && !model.groupById.has(a.parentId)) return fail('Unknown parent group.');
  const op: EditOp = { op: 'createGroup', title: a.title.trim(), changeIds: [...a.changeIds] };
  if (a.parentId !== undefined) op.parentId = a.parentId;
  if (a.rationale?.trim()) op.rationale = a.rationale;
  return done(op);
}

/** Only the fields that changed are sent; clearing an existing rationale sends null. */
export function renameGroup(model: Model, id: string, a: { title: string; rationale: string }): Built {
  const node = model.groupById.get(id);
  if (!node) return fail('Unknown group.');
  const err = checkTitle(a.title) ?? checkText(a.rationale, 'rationale');
  if (err) return fail(err);
  const op: Extract<EditOp, { op: 'updateGroup' }> = { op: 'updateGroup', id };
  const title = a.title.trim();
  if (title !== node.group.title) op.title = title;
  const before = node.group.rationale ?? '';
  if (a.rationale !== before) op.rationale = a.rationale.trim() === '' ? null : a.rationale;
  if (op.title === undefined && op.rationale === undefined) return fail('Nothing changed.');
  return done(op);
}

export function moveChanges(model: Model, changeIds: readonly string[], to: string | null): Built {
  if (changeIds.length === 0) return fail('Select at least one change.');
  if (!known(model, changeIds)) return fail('Unknown change.');
  if (to !== null && !model.groupById.has(to)) return fail('Unknown group.');
  return done(to === null ? { op: 'moveChanges', changeIds: [...changeIds] } : { op: 'moveChanges', changeIds: [...changeIds], to });
}

export function mergeGroups(model: Model, from: string, into: string): Built {
  if (from === into) return fail('A group cannot be merged into itself.');
  if (!model.groupById.has(from) || !model.groupById.has(into)) return fail('Unknown group.');
  return done({ op: 'mergeGroups', from: [from], into });
}

export function deleteGroup(model: Model, id: string, into: string | null): Built {
  if (!model.groupById.has(id)) return fail('Unknown group.');
  if (into === id) return fail('A group cannot be deleted into itself.');
  if (into !== null && !model.groupById.has(into)) return fail('Unknown group.');
  return done(into === null ? { op: 'deleteGroup', id } : { op: 'deleteGroup', id, into });
}

export function reclassify(model: Model, changeIds: readonly string[], cls: string): Built {
  if (changeIds.length === 0) return fail('Select at least one change.');
  if (!known(model, changeIds)) return fail('Unknown change.');
  if (!CLASSES.includes(cls as ChangeClass)) return fail('Unknown class.');
  return done({ op: 'reclassify', changeIds: [...changeIds], class: cls as ChangeClass });
}

export function updateChange(model: Model, id: string, a: { reason: string; tags: string }): Built {
  const change = model.changeById.get(id);
  if (!change) return fail('Unknown change.');
  const err = checkText(a.reason, 'reason');
  if (err) return fail(err);
  const parsed = parseTags(a.tags);
  if (!parsed.ok) return fail(parsed.error);
  const op: Extract<EditOp, { op: 'updateChange' }> = { op: 'updateChange', id };
  if (a.reason !== (change.reason ?? '')) op.reason = a.reason.trim() === '' ? null : a.reason;
  const before = change.tags ?? [];
  if (parsed.tags.join(' ') !== before.join(' ')) op.tags = parsed.tags;
  if (op.reason === undefined && op.tags === undefined) return fail('Nothing changed.');
  return done(op);
}

/** The parent id and ordered sibling ids of a group, from the loaded story. */
export function siblingsOf(model: Model, groupId: string): { parentId: string | undefined; ids: string[] } | null {
  const search = (nodes: GroupNode[], parentId: string | undefined): { parentId: string | undefined; ids: string[] } | null => {
    if (nodes.some((n) => n.group.id === groupId)) return { parentId, ids: nodes.map((n) => n.group.id) };
    for (const n of nodes) {
      const r = search(n.children, n.group.id);
      if (r) return r;
    }
    return null;
  };
  return search(model.roots, undefined);
}

/** A group that already has a pending reorder of its sibling set cannot be reordered again until that draft is applied. */
export function pendingReorder(draft: readonly EditOp[], parentId: string | undefined): boolean {
  return draft.some((o) => o.op === 'reorderGroups' && o.parentId === parentId);
}

export function reorder(model: Model, draft: readonly EditOp[], groupId: string, dir: -1 | 1): Built {
  const s = siblingsOf(model, groupId);
  if (!s) return fail('Unknown group.');
  if (pendingReorder(draft, s.parentId)) return fail('These groups already have a pending reorder. Apply the draft first, or undo it.');
  const at = s.ids.indexOf(groupId);
  const to = at + dir;
  if (to < 0 || to >= s.ids.length) return fail(dir < 0 ? 'Already first.' : 'Already last.');
  const ids = [...s.ids];
  [ids[at], ids[to]] = [ids[to]!, ids[at]!];
  return done(s.parentId === undefined ? { op: 'reorderGroups', ids } : { op: 'reorderGroups', ids, parentId: s.parentId });
}

/** Splitting needs every selected change to be a direct member of one group. */
export function splitPrecondition(model: Model, changeIds: readonly string[]): { ok: true; groupId: string } | { ok: false; reason: string } {
  if (changeIds.length === 0) return { ok: false, reason: 'Select at least one change.' };
  let found: string | null = null;
  for (const id of changeIds) {
    const owner = model.groupsInOrder.find((n) => n.group.changeIds.includes(id));
    if (!owner) return { ok: false, reason: 'A selected change is not in a group.' };
    if (found !== null && found !== owner.group.id) return { ok: false, reason: 'The selected changes are in different groups.' };
    found = owner.group.id;
  }
  const owner = model.groupById.get(found!)!;
  if (owner.group.changeIds.every((id) => changeIds.includes(id)) && owner.children.length === 0) {
    return { ok: false, reason: 'That would leave the group empty.' };
  }
  return { ok: true, groupId: found! };
}

export function splitGroup(model: Model, changeIds: readonly string[], title: string): Built {
  const p = splitPrecondition(model, changeIds);
  if (!p.ok) return fail(p.reason);
  const err = checkTitle(title);
  if (err) return fail(err);
  return done({ op: 'splitGroup', id: p.groupId, title: title.trim(), changeIds: [...changeIds] });
}

/* ---------- draft ---------- */

export type DraftAction = { type: 'add'; op: EditOp } | { type: 'undo' } | { type: 'discard' };

export function draftReducer(state: readonly EditOp[], action: DraftAction): EditOp[] {
  switch (action.type) {
    case 'add':
      return state.length >= MAX_OPS ? [...state] : [...state, action.op];
    case 'undo':
      return state.slice(0, -1);
    case 'discard':
      return [];
  }
}

export function requestBody(draft: readonly EditOp[]): string {
  return JSON.stringify({ ops: draft });
}

/** Change ids touched by pending ops, to mark their cards. */
export function touchedChanges(draft: readonly EditOp[]): Set<string> {
  const out = new Set<string>();
  for (const o of draft) {
    if (o.op === 'moveChanges' || o.op === 'reclassify' || o.op === 'splitGroup') o.changeIds.forEach((c) => out.add(c));
    else if (o.op === 'createGroup') (o.changeIds ?? []).forEach((c) => out.add(c));
    else if (o.op === 'updateChange') out.add(o.id);
  }
  return out;
}

/* ---------- readable lines ---------- */

const q = (s: string) => `"${s}"`;

export function describeOp(o: EditOp, model: Model): string {
  const g = (id: string) => q(model.groupById.get(id)?.group.title ?? id);
  const changes = (ids: readonly string[]) => {
    if (ids.length !== 1) return `${ids.length} changes`;
    const c = model.changeById.get(ids[0]!);
    const u = c ? model.unitById.get(c.hunkRef) : undefined;
    return u ? `the change in ${shownPath(u)}` : '1 change';
  };
  switch (o.op) {
    case 'createGroup':
      return `Create ${o.parentId ? `group ${q(o.title)} under ${g(o.parentId)}` : `group ${q(o.title)}`} from ${changes(o.changeIds ?? [])}`;
    case 'updateGroup': {
      const parts = [o.title !== undefined ? `rename to ${q(o.title)}` : '', o.rationale !== undefined ? (o.rationale === null ? 'clear rationale' : 'edit rationale') : '', o.summary !== undefined ? 'edit summary' : ''].filter(Boolean);
      return `Update ${g(o.id)}: ${parts.join(', ')}`;
    }
    case 'moveChanges':
      return `Move ${changes(o.changeIds)} to ${o.to ? g(o.to) : 'Ungrouped'}`;
    case 'moveGroup':
      return `Move ${g(o.id)} ${o.parentId ? `under ${g(o.parentId)}` : 'to the top level'}`;
    case 'reorderGroups':
      return `Reorder ${o.parentId ? `the groups under ${g(o.parentId)}` : 'the top-level groups'}: ${o.ids.map(g).join(', ')}`;
    case 'mergeGroups':
      return `Merge ${o.from.map(g).join(', ')} into ${g(o.into)}`;
    case 'splitGroup':
      return `Split ${changes(o.changeIds)} out of ${g(o.id)} into new group ${q(o.title)}`;
    case 'deleteGroup':
      return `Delete ${g(o.id)}${o.into ? `, moving its contents into ${g(o.into)}` : ' (its contents go to the parent or Ungrouped)'}`;
    case 'reclassify':
      return `Reclassify ${changes(o.changeIds)} as ${o.class}`;
    case 'updateChange': {
      const c = model.changeById.get(o.id);
      const u = c ? model.unitById.get(c.hunkRef) : undefined;
      const parts = [o.reason !== undefined ? (o.reason === null ? 'clear reason' : 'edit reason') : '', o.tags !== undefined ? `tags: ${o.tags.join(', ') || 'none'}` : ''].filter(Boolean);
      return `Update the change in ${u ? shownPath(u) : o.id}: ${parts.join('; ')}`;
    }
  }
}

/* ---------- saved notice ---------- */

const FILE = /^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json$/;

export function isStoryFileName(name: unknown): name is string {
  return typeof name === 'string' && FILE.test(name);
}

/** ?saved=1 on the new page: read once, then dropped from the URL (by the view/hide sync, which never writes it). */
export function readSaved(search: string): boolean {
  return new URLSearchParams(search).get('saved') === '1';
}

export function savedQuery(view: string, hide: boolean): string {
  const p = new URLSearchParams();
  if (view !== 'story') p.set('view', view);
  if (hide) p.set('hide', '1');
  p.set('saved', '1');
  return `?${p.toString()}`;
}
