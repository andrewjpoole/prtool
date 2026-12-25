import { canHighlight, parseHunk, splitStreams, type HunkLine } from './hunk';
import type { LanguageId } from './language';
import { parseHighlighted, type TokenLine } from './tokens';

export type HighlightFn = (code: string, language: LanguageId) => string;

/** Highlight each stream as a whole and map the lines back onto the diff lines. Pure given the highlighter. */
export function highlightHunk(lines: readonly HunkLine[], language: LanguageId, run: HighlightFn): (TokenLine | null)[] | null {
  if (!canHighlight(lines)) return null;
  const s = splitStreams(lines);
  const stream = (code: string[]) => {
    const tokens = parseHighlighted(run(code.join('\n'), language));
    // The tokenised stream must have exactly one line per code line; otherwise fall back to plain text.
    return tokens.length === code.length ? tokens : null;
  };
  const head = s.head.length ? stream(s.head) : [];
  const base = s.base.length ? stream(s.base) : [];
  if (!head || !base) return null;
  return s.index.map((ix) => (ix ? ((ix.stream === 'head' ? head : base)[ix.at] ?? null) : null));
}

type HljsCore = { registerLanguage(name: string, fn: unknown): void; highlight(code: string, o: { language: string; ignoreIllegals: boolean }): { value: string } };

const loaders: Record<LanguageId, () => Promise<{ default: unknown }>> = {
  csharp: () => import('highlight.js/lib/languages/csharp'),
  typescript: () => import('highlight.js/lib/languages/typescript'),
  javascript: () => import('highlight.js/lib/languages/javascript'),
  json: () => import('highlight.js/lib/languages/json'),
  yaml: () => import('highlight.js/lib/languages/yaml'),
  xml: () => import('highlight.js/lib/languages/xml'),
  markdown: () => import('highlight.js/lib/languages/markdown'),
  bash: () => import('highlight.js/lib/languages/bash'),
  powershell: () => import('highlight.js/lib/languages/powershell'),
  sql: () => import('highlight.js/lib/languages/sql'),
  css: () => import('highlight.js/lib/languages/css'),
  python: () => import('highlight.js/lib/languages/python'),
  go: () => import('highlight.js/lib/languages/go'),
  java: () => import('highlight.js/lib/languages/java'),
  rust: () => import('highlight.js/lib/languages/rust'),
  ini: () => import('highlight.js/lib/languages/ini'),
  dockerfile: () => import('highlight.js/lib/languages/dockerfile'),
  diff: () => import('highlight.js/lib/languages/diff'),
};

let core: Promise<HljsCore> | null = null;
const ready = new Map<LanguageId, Promise<HighlightFn>>();

/** Loads highlight.js core and one grammar on demand (each is its own chunk). */
export function loadHighlighter(language: LanguageId): Promise<HighlightFn> {
  let p = ready.get(language);
  if (!p) {
    core ??= import('highlight.js/lib/core').then((m) => m.default as unknown as HljsCore);
    p = Promise.all([core, loaders[language]()]).then(([hljs, mod]) => {
      hljs.registerLanguage(language, mod.default);
      return (code: string, lang: LanguageId) => hljs.highlight(code, { language: lang, ignoreIllegals: true }).value;
    });
    ready.set(language, p);
  }
  return p;
}

const cache = new Map<string, (TokenLine | null)[] | null>();
let chain: Promise<void> = Promise.resolve();

const tick = () => new Promise<void>((r) => setTimeout(r, 0));

/**
 * Highlights one unit, one job at a time with a yield between jobs, so many expanded cards never block the page.
 * Results are cached per unit id and language.
 */
export function highlightUnit(unitId: string, text: string, language: LanguageId): Promise<(TokenLine | null)[] | null> {
  const key = `${unitId}\u0000${language}\u0000${text.length}`;
  if (cache.has(key)) return Promise.resolve(cache.get(key) ?? null);
  const job = chain.then(async () => {
    await tick();
    if (cache.has(key)) return cache.get(key) ?? null;
    const run = await loadHighlighter(language);
    const result = highlightHunk(parseHunk(text), language, run);
    cache.set(key, result);
    return result;
  });
  chain = job.then(
    () => undefined,
    () => undefined,
  );
  return job.catch(() => null);
}

export function cachedHighlight(unitId: string, text: string, language: LanguageId): (TokenLine | null)[] | null | undefined {
  return cache.get(`${unitId}\u0000${language}\u0000${text.length}`);
}
