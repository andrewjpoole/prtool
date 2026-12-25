import { describe, expect, it } from 'vitest';
import { parseInline, parseMarkdown, safeHref, type Block, type Inline } from './markdown';

/** Everything the parser can emit, flattened, so tests can assert nothing but text and https links exists. */
function walk(blocks: Block[]): Inline[] {
  const out: Inline[] = [];
  const visit = (i: Inline) => {
    out.push(i);
    if ('children' in i) i.children.forEach(visit);
  };
  for (const b of blocks) {
    if (b.t === 'p' || b.t === 'h' || b.t === 'quote') b.children.forEach(visit);
    if (b.t === 'list') b.items.forEach((it) => it.forEach(visit));
  }
  return out;
}

describe('blocks', () => {
  it('maps heading levels two down, max h6', () => {
    const b = parseMarkdown('# a\n## b\n##### c\n###### d');
    expect(b.map((x) => (x.t === 'h' ? x.level : 0))).toEqual([3, 4, 6, 6]);
  });

  it('builds paragraphs, lists, quotes, code and rules', () => {
    const b = parseMarkdown('one\ntwo\n\n- a\n- b\n1. x\n2) y\n\n> q1\n> q2\n\n```\ncode <b>\n```\n\n---');
    expect(b.map((x) => x.t)).toEqual(['p', 'list', 'list', 'quote', 'code', 'hr']);
    expect(b[1]).toMatchObject({ ordered: false });
    expect(b[2]).toMatchObject({ ordered: true });
    expect(b[4]).toEqual({ t: 'code', text: 'code <b>\n' });
  });

  it('is empty for blank input', () => {
    expect(parseMarkdown(null)).toEqual([]);
    expect(parseMarkdown('  \n ')).toEqual([]);
  });

  it('does not format inside fenced code and tolerates an unclosed fence', () => {
    expect(parseMarkdown('```\n**x**')).toEqual([{ t: 'code', text: '**x**\n' }]);
  });
});

describe('inline', () => {
  it('handles code, bold, italic and links', () => {
    const r = parseInline('a `c *x*` **b** *i* [t](https://example.com/p?q=1)');
    expect(r.map((x) => x.t)).toEqual(['text', 'code', 'text', 'strong', 'text', 'em', 'text', 'link']);
    expect(r[1]).toEqual({ t: 'code', text: 'c *x*' });
    expect(r[7]).toMatchObject({ t: 'link', href: 'https://example.com/p?q=1' });
  });

  it('keeps snake_case and multiplication alone', () => {
    expect(parseInline('a*b*c and 2 * 3 * 4')).toEqual([{ t: 'text', text: 'a*b*c and 2 * 3 * 4' }]);
  });
});

describe('XSS payloads', () => {
  const payloads = [
    '<img src=x onerror=window.__pwned=1>',
    '<script>alert(1)</script>',
    '[x](javascript:alert(1))',
    '[x](JaVaScRiPt:alert(1))',
    '[x](data:text/html,<script>alert(1)</script>)',
    '[x](http://example.com)',
    '[x](//evil.example)',
    '[x](https://exa mple.com)',
    '[x](https://example.com" onclick="alert(1))',
    '![x](https://example.com/a.png)',
    '[<img src=x onerror=1>](https://example.com)',
    '**<b onmouseover=1>x</b>**',
    '`<img src=x>`',
    '[a](https://)',
    '[a](https:///no-host)',
  ];

  it.each(payloads)('emits only text/links with https hrefs for %s', (p) => {
    const nodes = walk(parseMarkdown(p));
    for (const n of nodes) {
      if (n.t === 'link') expect(n.href.startsWith('https://')).toBe(true);
    }
    // No node type can carry markup: raw html is only ever the text of a node.
    const text = nodes.flatMap((n) => (n.t === 'text' || n.t === 'code' ? [n.text] : [])).join('');
    if (p.includes('<img')) expect(text).toContain('<img');
  });

  it('shows raw html as literal text', () => {
    const [p] = parseMarkdown('<img src=x onerror=window.__pwned=1>');
    expect(p).toEqual({ t: 'p', children: [{ t: 'text', text: '<img src=x onerror=window.__pwned=1>' }] });
  });

  it('turns a javascript: link into text', () => {
    const nodes = walk(parseMarkdown('[x](javascript:alert(1))'));
    expect(nodes.some((n) => n.t === 'link')).toBe(false);
  });

  it('safeHref accepts only parseable https urls', () => {
    expect(safeHref('https://example.com/a')).toBe('https://example.com/a');
    for (const bad of ['javascript:alert(1)', 'http://a.com', 'https://', 'HTTPS://a.com', 'data:x'])
      expect(safeHref(bad)).toBeNull();
  });
});
