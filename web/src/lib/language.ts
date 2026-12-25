/** Shiki language ids we map to (each has a lazily loaded grammar chunk in highlight.ts). */
export const LANGUAGE_IDS = [
  'csharp', 'razor', 'typescript', 'tsx', 'javascript', 'jsx', 'json', 'jsonc', 'yaml', 'xml', 'html', 'markdown', 'shellscript',
  'powershell', 'sql', 'css', 'scss', 'python', 'go', 'java', 'rust', 'toml', 'ini', 'docker', 'terraform', 'bicep', 'diff',
  'graphql', 'kotlin', 'cpp', 'c', 'ruby', 'php', 'swift', 'lua', 'proto',
] as const;

export type LanguageId = (typeof LANGUAGE_IDS)[number];

const BY_EXTENSION: Record<string, LanguageId> = {
  cs: 'csharp',
  razor: 'razor', cshtml: 'razor',
  ts: 'typescript', mts: 'typescript', cts: 'typescript',
  tsx: 'tsx',
  js: 'javascript', mjs: 'javascript', cjs: 'javascript',
  jsx: 'jsx',
  json: 'json',
  jsonc: 'jsonc',
  yml: 'yaml', yaml: 'yaml',
  xml: 'xml', csproj: 'xml', props: 'xml', targets: 'xml', slnx: 'xml', config: 'xml', svg: 'xml',
  html: 'html', htm: 'html',
  md: 'markdown',
  sh: 'shellscript', bash: 'shellscript', zsh: 'shellscript',
  ps1: 'powershell',
  sql: 'sql',
  css: 'css',
  scss: 'scss',
  py: 'python',
  go: 'go',
  java: 'java',
  rs: 'rust',
  toml: 'toml',
  ini: 'ini', editorconfig: 'ini',
  dockerfile: 'docker',
  tf: 'terraform',
  bicep: 'bicep',
  diff: 'diff', patch: 'diff',
  graphql: 'graphql', gql: 'graphql',
  kt: 'kotlin',
  cpp: 'cpp', cc: 'cpp', h: 'cpp', hpp: 'cpp',
  c: 'c',
  rb: 'ruby',
  php: 'php',
  swift: 'swift',
  lua: 'lua',
  proto: 'proto',
};

/** The language for a path, by extension (or the file name for Dockerfile). Unknown: null, shown as plain text. */
export function languageFor(path: string): LanguageId | null {
  const name = (path.split('/').pop() ?? '').toLowerCase();
  if (name === 'dockerfile' || name.startsWith('dockerfile.')) return 'docker';
  const dot = name.lastIndexOf('.');
  const ext = dot < 0 ? '' : name.slice(dot + 1);
  if (dot < 0 && name !== 'editorconfig') return null;
  const key = dot < 0 ? name : ext;
  return Object.hasOwn(BY_EXTENSION, key) ? (BY_EXTENSION[key] ?? null) : null;
}

/** Deletes are shown from their old path; everything else from the new one. */
export function languageForUnit(u: { kind: string; path: string; oldPath: string | null; newPath: string | null }): LanguageId | null {
  const p = u.kind === 'delete' ? (u.oldPath ?? u.path) : (u.newPath ?? u.path);
  return languageFor(p);
}

export const MAPPED_EXTENSIONS: readonly string[] = Object.keys(BY_EXTENSION);
export function languageOfExtension(ext: string): LanguageId | undefined {
  return Object.hasOwn(BY_EXTENSION, ext) ? BY_EXTENSION[ext] : undefined;
}
