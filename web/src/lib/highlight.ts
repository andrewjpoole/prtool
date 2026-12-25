import { canHighlight, parseHunk, splitStreams, type HunkLine } from './hunk';
import type { LanguageId } from './language';
import { toSegments, type ThemedLike, type TokenLine } from './tokens';

/** Tokenises code in a language into per-line themed tokens (injected, so the mapping is testable without Shiki). */
export type TokenizeFn = (code: string, language: LanguageId) => ThemedLike[][];

/** Tokenise each stream as a whole and map the lines back onto the diff lines. Pure given the tokenizer. */
export function highlightHunk(lines: readonly HunkLine[], language: LanguageId, tokenize: TokenizeFn): (TokenLine | null)[] | null {
  if (!canHighlight(lines)) return null;
  const s = splitStreams(lines);
  const stream = (code: string[]) => {
    const tokens = tokenize(code.join('\n'), language).map(toSegments);
    // One token line per code line, or fall back to plain text.
    return tokens.length === code.length ? tokens : null;
  };
  const head = s.head.length ? stream(s.head) : [];
  const base = s.base.length ? stream(s.base) : [];
  if (!head || !base) return null;
  return s.index.map((ix) => (ix ? ((ix.stream === 'head' ? head : base)[ix.at] ?? null) : null));
}

// One dynamic import per grammar and per theme, so each is its own chunk. Only the JavaScript regex engine is used
// (no WebAssembly, so the CSP needs no 'wasm-unsafe-eval').
const grammars: Record<LanguageId, () => Promise<unknown>> = {
  csharp: () => import('shiki/langs/csharp.mjs'),
  razor: () => import('shiki/langs/razor.mjs'),
  typescript: () => import('shiki/langs/typescript.mjs'),
  tsx: () => import('shiki/langs/tsx.mjs'),
  javascript: () => import('shiki/langs/javascript.mjs'),
  jsx: () => import('shiki/langs/jsx.mjs'),
  json: () => import('shiki/langs/json.mjs'),
  jsonc: () => import('shiki/langs/jsonc.mjs'),
  yaml: () => import('shiki/langs/yaml.mjs'),
  xml: () => import('shiki/langs/xml.mjs'),
  html: () => import('shiki/langs/html.mjs'),
  markdown: () => import('shiki/langs/markdown.mjs'),
  shellscript: () => import('shiki/langs/shellscript.mjs'),
  powershell: () => import('shiki/langs/powershell.mjs'),
  sql: () => import('shiki/langs/sql.mjs'),
  css: () => import('shiki/langs/css.mjs'),
  scss: () => import('shiki/langs/scss.mjs'),
  python: () => import('shiki/langs/python.mjs'),
  go: () => import('shiki/langs/go.mjs'),
  java: () => import('shiki/langs/java.mjs'),
  rust: () => import('shiki/langs/rust.mjs'),
  toml: () => import('shiki/langs/toml.mjs'),
  ini: () => import('shiki/langs/ini.mjs'),
  docker: () => import('shiki/langs/docker.mjs'),
  terraform: () => import('shiki/langs/terraform.mjs'),
  bicep: () => import('shiki/langs/bicep.mjs'),
  diff: () => import('shiki/langs/diff.mjs'),
  graphql: () => import('shiki/langs/graphql.mjs'),
  kotlin: () => import('shiki/langs/kotlin.mjs'),
  cpp: () => import('shiki/langs/cpp.mjs'),
  c: () => import('shiki/langs/c.mjs'),
  ruby: () => import('shiki/langs/ruby.mjs'),
  php: () => import('shiki/langs/php.mjs'),
  swift: () => import('shiki/langs/swift.mjs'),
  lua: () => import('shiki/langs/lua.mjs'),
  proto: () => import('shiki/langs/proto.mjs'),
};

export const grammarLoaders = grammars;

interface Core {
  loadLanguage(...langs: unknown[]): Promise<void>;
  codeToTokensWithThemes(code: string, o: { lang: string; themes: { light: string; dark: string } }): ThemedLike[][];
}

let core: Promise<Core> | null = null;
const loaded = new Map<LanguageId, Promise<TokenizeFn>>();

async function createCore(): Promise<Core> {
  const [{ createHighlighterCore }, { createJavaScriptRegexEngine }] = await Promise.all([import('shiki/core'), import('shiki/engine/javascript')]);
  const hl = await createHighlighterCore({
    themes: [import('shiki/themes/github-light.mjs'), import('shiki/themes/github-dark.mjs')],
    langs: [],
    engine: createJavaScriptRegexEngine(),
  });
  return hl as unknown as Core;
}

export function loadTokenizer(language: LanguageId): Promise<TokenizeFn> {
  let p = loaded.get(language);
  if (!p) {
    core ??= createCore();
    p = core.then(async (hl) => {
      await hl.loadLanguage(grammars[language]());
      return (code: string, lang: LanguageId) => hl.codeToTokensWithThemes(code, { lang, themes: { light: 'github-light', dark: 'github-dark' } });
    });
    loaded.set(language, p);
  }
  return p;
}

/* ---------- scheduling: visible cards first, the rest in idle time, one card per task ---------- */

type Result = (TokenLine | null)[] | null;

interface Job {
  key: string;
  unitId: string;
  text: string;
  language: LanguageId;
  high: boolean;
  waiters: ((r: Result) => void)[];
}

const cache = new Map<string, Result>();
const jobs = new Map<string, Job>();
let pumping = false;

const keyOf = (unitId: string, text: string, language: LanguageId) => `${unitId}\u0000${language}\u0000${text.length}`;
const tick = () => new Promise<void>((r) => setTimeout(r, 0));

async function pump(): Promise<void> {
  if (pumping) return;
  pumping = true;
  try {
    for (;;) {
      const next = [...jobs.values()].find((j) => j.high) ?? jobs.values().next().value;
      if (!next) return;
      jobs.delete(next.key);
      await tick();
      let result: Result = null;
      try {
        const tokenize = await loadTokenizer(next.language);
        result = highlightHunk(parseHunk(next.text), next.language, tokenize);
      } catch {
        result = null;
      }
      cache.set(next.key, result);
      next.waiters.forEach((w) => w(result));
    }
  } finally {
    pumping = false;
    if (jobs.size > 0) void pump();
  }
}

/** Highlights one unit. `high` jobs (cards near the viewport) run before the rest; a later call can promote a queued job. */
export function highlightUnit(unitId: string, text: string, language: LanguageId, high = false): Promise<Result> {
  const key = keyOf(unitId, text, language);
  if (cache.has(key)) return Promise.resolve(cache.get(key) ?? null);
  return new Promise<Result>((resolve) => {
    const existing = jobs.get(key);
    if (existing) {
      existing.waiters.push(resolve);
      existing.high ||= high;
    } else {
      jobs.set(key, { key, unitId, text, language, high, waiters: [resolve] });
    }
    void pump();
  });
}

export function cachedHighlight(unitId: string, text: string, language: LanguageId): Result | undefined {
  return cache.get(keyOf(unitId, text, language));
}
