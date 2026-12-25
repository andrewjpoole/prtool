import { describe, expect, it } from 'vitest';
import { highlightHunk } from './highlight';
import { canHighlight, MAX_HIGHLIGHT_LINE_LENGTH, MAX_HIGHLIGHT_LINES, parseHunk, splitStreams } from './hunk';
import { languageFor, languageForUnit } from './language';

describe('language', () => {
  it.each([
    ['a/b/C.cs', 'csharp'], ['x.razor', 'razor'], ['x.cshtml', 'razor'], ['x.ts', 'typescript'], ['x.MTS', 'typescript'], ['x.tsx', 'tsx'],
    ['x.jsx', 'jsx'], ['x.cjs', 'javascript'], ['a.json', 'json'], ['a.jsonc', 'jsonc'], ['a.yml', 'yaml'], ['A.csproj', 'xml'],
    ['Directory.Build.props', 'xml'], ['x.slnx', 'xml'], ['a.svg', 'xml'], ['web.config', 'xml'], ['a.html', 'html'], ['a.htm', 'html'],
    ['README.md', 'markdown'], ['run.zsh', 'shellscript'], ['x.ps1', 'powershell'], ['q.sql', 'sql'], ['s.css', 'css'], ['s.scss', 'scss'],
    ['a.py', 'python'], ['m.go', 'go'], ['A.java', 'java'], ['lib.rs', 'rust'], ['a.toml', 'toml'], ['a.ini', 'ini'], ['.editorconfig', 'ini'],
    ['Dockerfile', 'docker'], ['sub/dockerfile', 'docker'], ['main.tf', 'terraform'], ['x.bicep', 'bicep'], ['x.patch', 'diff'],
    ['a.gql', 'graphql'], ['a.graphql', 'graphql'], ['a.kt', 'kotlin'], ['a.cc', 'cpp'], ['a.h', 'cpp'], ['a.hpp', 'cpp'], ['a.c', 'c'],
    ['a.rb', 'ruby'], ['a.php', 'php'], ['a.swift', 'swift'], ['a.lua', 'lua'], ['a.proto', 'proto'],
  ])('%s -> %s', (path, lang) => expect(languageFor(path)).toBe(lang));

  it('is null for unknown, extensionless and prototype-ish names', () => {
    for (const p of ['LICENSE', 'a.unknown', 'x.', 'constructor', 'a.__proto__', 'a.toString', '']) expect(languageFor(p), p).toBeNull();
  });

  it('uses the old path for deletes and the new path otherwise', () => {
    const base = { path: 'p.cs', oldPath: 'old.ts', newPath: 'new.py' };
    expect(languageForUnit({ ...base, kind: 'delete' })).toBe('typescript');
    expect(languageForUnit({ ...base, kind: 'rename' })).toBe('python');
    expect(languageForUnit({ kind: 'add', path: 'a.go', oldPath: null, newPath: null })).toBe('go');
  });
});

describe('hunk gutters', () => {
  it('numbers lines from the header', () => {
    const l = parseHunk('@@ -10,3 +20,4 @@ ctx\n a\n-b\n+c\n+d\n e\n');
    expect(l.map((x) => [x.kind, x.oldNo, x.newNo, x.marker])).toEqual([
      ['hunk', null, null, ''],
      ['ctx', 10, 20, ' '],
      ['del', 11, null, '-'],
      ['add', null, 21, '+'],
      ['add', null, 22, '+'],
      ['ctx', 12, 23, ' '],
    ]);
    expect(l[1]!.code).toBe('a');
  });

  it('does not number "\\ No newline at end of file" lines and keeps counting after them', () => {
    const l = parseHunk('@@ -1,2 +1,2 @@\n a\n-b\n\\ No newline at end of file\n+c\n\\ No newline at end of file\n');
    expect(l.map((x) => x.kind)).toEqual(['hunk', 'ctx', 'del', 'noeol', 'add', 'noeol']);
    expect(l[4]).toMatchObject({ oldNo: null, newNo: 2 });
    expect(l[3]).toMatchObject({ oldNo: null, newNo: null, marker: '' });
  });

  it('handles a new file hunk starting at line 0 and a missing count', () => {
    const l = parseHunk('@@ -0,0 +1,2 @@\n+x\n+y\n');
    expect(l.slice(1).map((x) => [x.oldNo, x.newNo])).toEqual([[null, 1], [null, 2]]);
    const one = parseHunk('@@ -5 +7 @@\n-a\n+b');
    expect(one[1]).toMatchObject({ oldNo: 5 });
    expect(one[2]).toMatchObject({ newNo: 7 });
  });

  it('numbers a rename hunk like any other and keeps blank lines and CRLF', () => {
    const l = parseHunk('@@ -1,3 +1,3 @@\r\n a\r\n\r\n+b\r\n');
    expect(l.map((x) => x.code)).toEqual(['@@ -1,3 +1,3 @@', 'a', '', 'b']);
    expect(l[2]).toMatchObject({ kind: 'ctx', oldNo: 2, newNo: 2 });
  });

  it('numbers text without a header from 1', () => {
    expect(parseHunk(' a\n+b')[1]).toMatchObject({ newNo: 2 });
  });
});

describe('streams', () => {
  const lines = parseHunk('@@ -1,3 +1,3 @@\n a\n-b\n+c\n d\n');
  it('splits head and base and maps lines back', () => {
    const s = splitStreams(lines);
    expect(s.head).toEqual(['a', 'c', 'd']);
    expect(s.base).toEqual(['a', 'b', 'd']);
    expect(s.index).toEqual([null, { stream: 'head', at: 0 }, { stream: 'base', at: 1 }, { stream: 'head', at: 1 }, { stream: 'head', at: 2 }]);
  });

  it('limits what is highlighted', () => {
    expect(canHighlight(lines)).toBe(true);
    expect(canHighlight(parseHunk(`@@ -1 +1 @@\n+${'x'.repeat(MAX_HIGHLIGHT_LINE_LENGTH + 1)}`))).toBe(false);
    expect(canHighlight(parseHunk(`@@ -1 +1 @@\n${'+x\n'.repeat(MAX_HIGHLIGHT_LINES)}`))).toBe(false);
  });

  it('maps tokens from the right stream', () => {
    const run = (code: string) => code.split('\n').map((l) => [{ content: l, variants: { light: { color: '#cf222e' }, dark: { color: '#ff7b72' } } }]);
    const out = highlightHunk(lines, 'csharp', run)!;
    expect(out[0]).toBeNull();
    expect(out.slice(1).map((t) => t![0]!.text)).toEqual(['a', 'b', 'c', 'd']);
  });

  it('falls back to plain text when the highlighter changes the line count', () => {
    expect(highlightHunk(lines, 'csharp', () => [[{ content: 'x', variants: {} }]])).toBeNull();
  });
});
