import { isSafeHttp } from './blocks';
import { isSpace, tokenize, type Seg } from './worddiff';

/**
 * Layer 2 of the safety of rendered markdown. The HTML from our renderer is parsed in an inert document and rebuilt
 * element by element from an allowlist of tags and attributes. Nothing is ever assigned with innerHTML.
 */

const TAGS = new Set(['p', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6', 'ul', 'ol', 'li', 'blockquote', 'pre', 'code', 'em', 'strong', 'del', 's', 'ins', 'br', 'hr', 'table', 'thead', 'tbody', 'tr', 'th', 'td', 'a', 'span', 'div']);
// Elements whose content is never shown, even as text.
const DROP = new Set(['script', 'style', 'iframe', 'object', 'embed', 'template', 'noscript', 'svg', 'math', 'title', 'head', 'link', 'meta', 'base', 'form', 'input', 'textarea', 'select', 'button', 'img', 'picture', 'video', 'audio', 'source', 'canvas']);
const CLASSES = new Set(['md-img', 'md-link', 'md-task', 'md-code', 'md-rawhtml']);
const ROLES = new Set(['img', 'checkbox']);
const SAFE_LANG = /^[A-Za-z0-9_+#.-]{1,30}$/;

function copyAttrs(from: Element, to: HTMLElement, tag: string): void {
  const get = (n: string) => from.getAttribute(n);
  const set = (n: string, v: string | null) => {
    if (v !== null) to.setAttribute(n, v);
  };
  if (tag === 'a') {
    const href = get('href');
    if (href !== null && isSafeHttp(href)) {
      to.setAttribute('href', href);
      to.setAttribute('target', '_blank');
      to.setAttribute('rel', 'noopener noreferrer nofollow');
      to.setAttribute('referrerpolicy', 'no-referrer');
    }
    set('title', get('title'));
    return;
  }
  if (tag === 'span' || tag === 'pre') {
    const cls = (get('class') ?? '').split(/\s+/).filter((c) => CLASSES.has(c));
    if (cls.length) to.className = cls.join(' ');
  }
  if (tag === 'span') {
    const role = get('role');
    if (role && ROLES.has(role)) to.setAttribute('role', role);
    set('aria-label', get('aria-label'));
    set('title', get('title'));
    const checked = get('aria-checked');
    if (checked === 'true' || checked === 'false') to.setAttribute('aria-checked', checked);
    if (get('aria-disabled') === 'true') to.setAttribute('aria-disabled', 'true');
    set('data-href', get('data-href'));
  }
  if (tag === 'pre') {
    const lang = get('data-lang');
    if (lang !== null && SAFE_LANG.test(lang)) to.setAttribute('data-lang', lang);
  }
  if (tag === 'ol') {
    const start = get('start');
    if (start !== null && /^\d{1,6}$/.test(start)) to.setAttribute('start', start);
  }
}

function clean(n: Node, out: Node[]): void {
  if (n.nodeType === Node.TEXT_NODE) {
    out.push(document.createTextNode((n as Text).data));
    return;
  }
  if (n.nodeType !== Node.ELEMENT_NODE) return;
  const el = n as Element;
  const tag = el.localName.toLowerCase();
  if (DROP.has(tag)) return;
  if (!TAGS.has(tag)) {
    // Unknown element: its children are kept, the element is not.
    for (const c of Array.from(el.childNodes)) clean(c, out);
    return;
  }
  const copy = document.createElement(tag);
  copyAttrs(el, copy, tag);
  const kids: Node[] = [];
  for (const c of Array.from(el.childNodes)) clean(c, kids);
  copy.append(...kids);
  out.push(copy);
}

/** Safe nodes for an HTML string made by our renderer (or any other string: only the allowlist gets through). */
export function toNodes(html: string): Node[] {
  const doc = new DOMParser().parseFromString(`<!doctype html><body>${html}`, 'text/html');
  const out: Node[] = [];
  for (const c of Array.from(doc.body.childNodes)) clean(c, out);
  return out;
}

/* ---------- marking changed words ---------- */

export interface DomTok {
  node: Text;
  start: number;
  end: number;
  str: string;
}

/** The word tokens of the text under `root`, each tied to its text node (a token never spans two nodes). */
export function domTokens(root: Node): DomTok[] {
  const out: DomTok[] = [];
  const tw = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  for (let n = tw.nextNode() as Text | null; n; n = tw.nextNode() as Text | null) {
    let at = 0;
    for (const str of tokenize(n.data)) {
      out.push({ node: n, start: at, end: at + str.length, str });
      at += str.length;
    }
  }
  return out;
}

type Mode = 'old' | 'new' | 'merged';

interface Edit {
  /** Wrap tokens [from, to) of the tokens list in <ins> or <del>. */
  wrap?: { from: number; to: number; tag: 'ins' | 'del' };
  /** Or put deleted text in a <del> before token `at`. */
  insertDel?: { at: number; text: string };
}

/**
 * Applies a word diff to the DOM under one root. `old` marks deleted words with <del>, `new` marks inserted words
 * with <ins>, `merged` (the root is the new text) marks inserted words and puts the deleted ones back as <del>.
 * Whitespace that changed gets class md-ws, so it can be shown.
 */
export function applyDiff(toks: DomTok[], segs: readonly Seg[], oldStrs: readonly string[], mode: Mode): void {
  const edits: Edit[] = [];
  for (const s of segs) {
    if (s.op === 'ins' && mode !== 'old') edits.push({ wrap: { from: s.b[0], to: s.b[1], tag: 'ins' } });
    if (s.op === 'del' && mode === 'old') edits.push({ wrap: { from: s.a[0], to: s.a[1], tag: 'del' } });
    if (s.op === 'del' && mode === 'merged') edits.push({ insertDel: { at: s.b[0], text: oldStrs.slice(s.a[0], s.a[1]).join('') } });
  }
  // Back to front, so that splitting a text node never moves a position that is still to be used.
  for (let e = edits.length - 1; e >= 0; e--) {
    const edit = edits[e]!;
    if (edit.wrap) wrapTokens(toks, edit.wrap.from, edit.wrap.to, edit.wrap.tag);
    else if (edit.insertDel) insertDeleted(toks, edit.insertDel.at, edit.insertDel.text);
  }
}

function wrapTokens(toks: DomTok[], from: number, to: number, tag: 'ins' | 'del'): void {
  // Runs of tokens in one text node become one element; the last run goes first.
  let hi = to;
  while (hi > from) {
    let lo = hi - 1;
    while (lo > from && toks[lo - 1]!.node === toks[hi - 1]!.node) lo--;
    const first = toks[lo]!;
    const last = toks[hi - 1]!;
    const el = document.createElement(tag);
    if (toks.slice(lo, hi).every((t) => isSpace(t.str))) el.className = 'md-ws';
    const r = document.createRange();
    r.setStart(first.node, first.start);
    r.setEnd(last.node, last.end);
    r.surroundContents(el);
    hi = lo;
  }
}

function insertDeleted(toks: DomTok[], at: number, text: string): void {
  if (!text) return;
  const el = document.createElement('del');
  el.textContent = text;
  if (isSpace(text)) el.className = 'md-ws';
  const next = toks[at];
  if (next) {
    if (next.start === 0) next.node.before(el);
    else next.node.splitText(next.start).before(el);
  } else {
    toks[toks.length - 1]?.node.after(el);
  }
}

/** The target of each link under root, in order. */
export function linkTargets(root: ParentNode): HTMLElement[] {
  return Array.from(root.querySelectorAll<HTMLElement>('a[href], span.md-link'));
}
export const targetOf = (el: HTMLElement): string => el.getAttribute('href') ?? el.getAttribute('data-href') ?? '';
