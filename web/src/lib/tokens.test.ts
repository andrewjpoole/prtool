import { describe, expect, it } from 'vitest';
import { FS_BOLD, FS_ITALIC, FS_UNDERLINE, plainLine, safeColor, segmentClass, segmentVars, toSegments } from './tokens';

const tok = (content: string, light?: { color?: string; fontStyle?: number }, dark?: { color?: string; fontStyle?: number }) => ({
  content,
  variants: { light, dark },
});

describe('token mapping', () => {
  it('carries both theme colours and drops empty tokens', () => {
    const line = toSegments([tok('public', { color: '#cf222e' }, { color: '#ff7b72' }), tok(''), tok(' ', {}, {}), tok('x', { color: '#24292f' })]);
    expect(line).toEqual([
      { text: 'public', light: '#cf222e', dark: '#ff7b72', fs: 0 },
      { text: ' ', fs: 0 },
      { text: 'x', light: '#24292f', fs: 0 },
    ]);
  });

  it('maps font style flags to classes', () => {
    const [s] = toSegments([tok('c', { color: '#6e7781', fontStyle: FS_ITALIC | FS_BOLD | FS_UNDERLINE })]);
    expect(segmentClass(s!)).toBe('tok tok-i tok-b tok-u');
    expect(segmentClass(toSegments([tok('c', { color: '#111', fontStyle: FS_ITALIC })])[0]!)).toBe('tok tok-i');
    expect(segmentClass({ text: 'p', fs: 0 })).toBe('');
    expect(segmentVars({ text: 'p', fs: 0 })).toBeUndefined();
    expect(segmentVars(s!)).toEqual({ '--l': '#6e7781' });
  });

  it('only accepts hex colours, so nothing else can reach a style value', () => {
    for (const bad of ['red', 'url(javascript:alert(1))', '#12', '#12345', '#gggggg', 'var(--x)', '#fff; background:url(x)', '', undefined, 5, null]) {
      expect(safeColor(bad), String(bad)).toBeUndefined();
    }
    for (const ok of ['#fff', '#ffff', '#cf222e', '#cf222eff']) expect(safeColor(ok)).toBe(ok);
    const [s] = toSegments([tok('t', { color: 'expression(alert(1))' }, { color: '#fff; x:y' })]);
    expect(s).toEqual({ text: 't', fs: 0 });
  });

  it('keeps hostile token text as plain text data', () => {
    const hostile = ['<img src=x onerror=alert(1)>', '</script><script>alert(1)</script>', '"><svg onload=1>', '&lt;b&gt;', '\u0000<'];
    for (const h of hostile) {
      const [s] = toSegments([tok(h, { color: '#fff' })]);
      expect(s!.text).toBe(h);
      expect(s!.text).toBe(h);
    }
  });

  it('plainLine', () => {
    expect(plainLine('')).toEqual([]);
    expect(plainLine('a<b')).toEqual([{ text: 'a<b', fs: 0 }]);
  });
});
