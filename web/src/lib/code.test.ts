import { describe, expect, it } from 'vitest';
import { highlightHunk } from './highlight';
import { canHighlight, MAX_HIGHLIGHT_LINE_LENGTH, MAX_HIGHLIGHT_LINES, parseHunk, splitStreams } from './hunk';
import { languageFor, languageForUnit } from './language';
import { parseHighlighted } from './tokens';

describe('language', () => {
  it.each([
    ['a/b/C.cs', 'csharp'], ['x.ts', 'typescript'], ['x.TSX', 'typescript'], ['x.mts', 'typescript'], ['x.jsx', 'javascript'], ['x.cjs', 'javascript'],
    ['a.jsonc', 'json'], ['a.yml', 'yaml'], ['A.csproj', 'xml'], ['Directory.Build.props', 'xml'], ['x.slnx', 'xml'], ['a.svg', 'xml'], ['web.config', 'xml'],
    ['README.md', 'markdown'], ['run.zsh', 'bash'], ['x.ps1', 'powershell'], ['q.sql', 'sql'], ['s.css', 'css'], ['a.py', 'python'], ['m.go', 'go'],
    ['A.java', 'java'], ['lib.rs', 'rust'], ['a.toml', 'ini'], ['.editorconfig', 'ini'], ['Dockerfile', 'dockerfile'], ['sub/dockerfile', 'dockerfile'], ['x.patch', 'diff'],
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
    // A fake highlighter that marks the first character class by stream content.
    const run = (code: string) => code.split('\n').map((l) => `<span class="hljs-keyword">${l}</span>`).join('\n');
    const out = highlightHunk(lines, 'csharp', run)!;
    expect(out[0]).toBeNull();
    expect(out.slice(1).map((t) => t![0]!.text)).toEqual(['a', 'b', 'c', 'd']);
  });

  it('falls back to plain text when the highlighter changes the line count', () => {
    expect(highlightHunk(lines, 'csharp', () => 'one line')).toBeNull();
  });
});

describe('highlight html parser', () => {
  const texts = (html: string) => parseHighlighted(html).map((l) => l.map((s) => s.text).join(''));

  it('reads spans and decodes only the known entities', () => {
    const l = parseHighlighted('<span class="hljs-keyword">if</span> (a &lt; b &amp;&amp; &quot;x&quot; &#x27;y&#x27; &gt; &bogus; &amp;lt;)');
    expect(l[0]![0]).toEqual({ text: 'if', cls: 'hljs-keyword' });
    expect(texts('x &lt;b&gt; &bogus; &amp;lt;')).toEqual(['x <b> &bogus; &lt;']);
  });

  it('keeps a span that crosses lines open on every line', () => {
    const l = parseHighlighted('a <span class="hljs-comment">/* one\ntwo\n</span>three <span class="hljs-string">"x"</span>');
    expect(l).toHaveLength(3);
    expect(l[0]).toEqual([{ text: 'a ', cls: '' }, { text: '/* one', cls: 'hljs-comment' }]);
    expect(l[1]).toEqual([{ text: 'two', cls: 'hljs-comment' }]);
    expect(l[2]).toEqual([{ text: 'three ', cls: '' }, { text: '"x"', cls: 'hljs-string' }]);
  });

  it('handles nested spans: the innermost class wins and the outer resumes', () => {
    const l = parseHighlighted('<span class="hljs-string">"a<span class="hljs-subst">${b}</span>c"</span>');
    expect(l[0]!.map((s) => s.cls)).toEqual(['hljs-string', 'hljs-subst', 'hljs-string']);
  });

  it('accepts hljs sub-scope classes', () => {
    expect(parseHighlighted('<span class="hljs-title function_">f</span>')[0]![0]!.cls).toBe('hljs-title function_');
  });

  it.each([
    '<img src=x onerror=alert(1)>',
    '<script>alert(1)</script>',
    '<span class="x" onclick="alert(1)">t</span>',
    '<span class="hljs-keyword" style="x">t</span>',
    '<span class="evil">t</span>',
    '<span class="hljs-keyword evil onclick">t</span>',
    '<span class=hljs-keyword>t</span>',
    '<a href="javascript:alert(1)">t</a>',
    '</span></span>unmatched',
    '<span class="hljs-keyword',
    '<<span class="hljs-keyword">x</span>',
  ])('shows hostile or unknown markup as literal text: %s', (html) => {
    const lines = parseHighlighted(html);
    const all = lines.flat();
    // Only valid hljs classes can ever appear, and the markup characters survive as text.
    for (const s of all) expect(s.cls === '' || /^hljs-[a-z_-]+( [a-z_]+)*$/.test(s.cls)).toBe(true);
    const text = lines.map((l) => l.map((s) => s.text).join('')).join('\n');
    if (html.startsWith('<img') || html.startsWith('<script') || html.startsWith('<a ')) expect(text).toContain('<');
    expect(text).not.toContain('&lt;img');
    if (html.includes('onclick="alert')) expect(text).toContain('onclick="alert(1)"');
  });

  it('never treats an entity-encoded tag as a tag', () => {
    const l = parseHighlighted('&lt;span class=&quot;hljs-keyword&quot;&gt;x&lt;/span&gt;');
    expect(l[0]).toEqual([{ text: '<span class="hljs-keyword">x</span>', cls: '' }]);
  });
});
