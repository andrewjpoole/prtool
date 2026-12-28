import { describe, expect, it } from 'vitest';
import { classifyFile, cleanCommand, parseFileBody } from './api';
import { canHighlightLines, tokenizeLines } from './filelines';
import { MAX_HIGHLIGHT_LINES } from './hunk';

const ok = { path: 'a.cs', side: 'head', repo: null, sha: null, totalLines: 2, from: 1, to: 2, truncated: false, lines: [{ n: 1, text: 'x' }, { n: 2, text: 'y' }] };

describe('file response handling', () => {
  it('accepts a well-formed body', () => {
    const f = parseFileBody(ok);
    expect(f).toMatchObject({ path: 'a.cs', totalLines: 2, from: 1, to: 2, truncated: false, repo: null });
    expect(f?.lines).toHaveLength(2);
    expect(classifyFile(200, { ...ok, repo: 'o/r', sha: 'a'.repeat(40) })).toMatchObject({ kind: 'ok', file: { repo: 'o/r' } });
  });

  it('accepts an empty file', () => {
    expect(parseFileBody({ ...ok, totalLines: 0, from: 1, to: 0, lines: [] })?.lines).toEqual([]);
  });

  it.each([
    ['null', null],
    ['a string', 'x'],
    ['no lines', { ...ok, lines: undefined }],
    ['lines not an array', { ...ok, lines: 'x' }],
    ['line without text', { ...ok, lines: [{ n: 1 }] }],
    ['line number zero', { ...ok, lines: [{ n: 0, text: 'a' }] }],
    ['fractional line number', { ...ok, lines: [{ n: 1.5, text: 'a' }] }],
    ['null line', { ...ok, lines: [null] }],
    ['text not a string', { ...ok, lines: [{ n: 1, text: { html: '<b>' } }] }],
    ['negative total', { ...ok, totalLines: -1 }],
    ['total as string', { ...ok, totalLines: '2' }],
    ['no path', { ...ok, path: undefined }],
  ])('rejects %s as an error, not a half render', (_n, body) => {
    expect(parseFileBody(body)).toBeNull();
    expect(classifyFile(200, body).kind).toBe('error');
  });

  it('maps the not-fetched 404 to its command', () => {
    expect(classifyFile(404, { status: 'not-fetched', command: 'prtool files fetch --snapshot d src/A.cs' })).toEqual({
      kind: 'not-fetched',
      command: 'prtool files fetch --snapshot d src/A.cs',
    });
  });

  it('a not-fetched 404 without a usable command is an error, never an empty box', () => {
    expect(classifyFile(404, { status: 'not-fetched' }).kind).toBe('error');
    expect(classifyFile(404, { status: 'not-fetched', command: '' }).kind).toBe('error');
    expect(classifyFile(404, { status: 'not-fetched', command: 7 }).kind).toBe('error');
    expect(classifyFile(404, { status: 'not-fetched', command: 'x'.repeat(5000) }).kind).toBe('error');
  });

  it('replaces control and bidi characters in a command', () => {
    expect(cleanCommand('a\u0000b\u202Ec\nd')).toBe('a\uFFFDb\uFFFDc\uFFFDd');
  });

  it('maps the other statuses to clear messages', () => {
    for (const [status, body] of [
      [404, { status: 'not-found' }],
      [400, { status: 'bad-request' }],
      [403, {}],
      [500, { status: 'cache-error' }],
      [500, { status: 'snapshot-error' }],
      [502, undefined],
    ] as const) {
      const r = classifyFile(status, body);
      expect(r.kind, String(status)).toBe('error');
      expect(r.kind === 'error' && r.message.length > 0).toBe(true);
    }
    expect(classifyFile(500, { status: 'cache-error' })).toMatchObject({ message: expect.stringContaining('cache') });
  });
});

describe('tokenizeLines', () => {
  const fake = (code: string) => code.split('\n').map((l) => [{ content: l, variants: { light: { color: '#112233' }, dark: { color: '#445566' } } }]);

  it('maps one token line per file line', () => {
    const t = tokenizeLines(['a', 'b'], 'csharp', fake);
    expect(t).toHaveLength(2);
    expect(t?.[0]?.[0]).toMatchObject({ text: 'a', light: '#112233' });
  });

  it('falls back to plain text when the line count differs', () => {
    expect(tokenizeLines(['a', 'b'], 'csharp', () => [])).toBeNull();
  });

  it('does not highlight empty, huge or very wide input', () => {
    expect(canHighlightLines([])).toBe(false);
    expect(canHighlightLines(new Array(MAX_HIGHLIGHT_LINES + 1).fill('x'))).toBe(false);
    expect(canHighlightLines(['x'.repeat(3001)])).toBe(false);
    expect(canHighlightLines(['x'.repeat(3000)])).toBe(true);
  });
});
