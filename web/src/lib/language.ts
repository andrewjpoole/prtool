export type LanguageId =
  | 'csharp' | 'typescript' | 'javascript' | 'json' | 'yaml' | 'xml' | 'markdown' | 'bash' | 'powershell'
  | 'sql' | 'css' | 'python' | 'go' | 'java' | 'rust' | 'ini' | 'dockerfile' | 'diff';

const BY_EXTENSION: Record<string, LanguageId> = {
  cs: 'csharp',
  ts: 'typescript', tsx: 'typescript', mts: 'typescript', cts: 'typescript',
  js: 'javascript', jsx: 'javascript', mjs: 'javascript', cjs: 'javascript',
  json: 'json', jsonc: 'json',
  yml: 'yaml', yaml: 'yaml',
  xml: 'xml', csproj: 'xml', props: 'xml', targets: 'xml', slnx: 'xml', config: 'xml', html: 'xml', svg: 'xml',
  md: 'markdown',
  sh: 'bash', bash: 'bash', zsh: 'bash',
  ps1: 'powershell',
  sql: 'sql',
  css: 'css',
  py: 'python',
  go: 'go',
  java: 'java',
  rs: 'rust',
  toml: 'ini', ini: 'ini', editorconfig: 'ini',
  dockerfile: 'dockerfile',
  diff: 'diff', patch: 'diff',
};

/** The language for a path, by extension (or the file name for Dockerfile). Unknown: null, shown as plain text. */
export function languageFor(path: string): LanguageId | null {
  const name = (path.split('/').pop() ?? '').toLowerCase();
  if (name === 'dockerfile' || name.startsWith('dockerfile.')) return 'dockerfile';
  const dot = name.lastIndexOf('.');
  if (dot < 0) return Object.hasOwn(BY_EXTENSION, name) && name === 'editorconfig' ? BY_EXTENSION[name]! : null;
  const ext = name.slice(dot + 1);
  return Object.hasOwn(BY_EXTENSION, ext) ? (BY_EXTENSION[ext] ?? null) : null;
}

/** Deletes are shown from their old path; everything else from the new one. */
export function languageForUnit(u: { kind: string; path: string; oldPath: string | null; newPath: string | null }): LanguageId | null {
  const p = u.kind === 'delete' ? (u.oldPath ?? u.path) : (u.newPath ?? u.path);
  return languageFor(p);
}
