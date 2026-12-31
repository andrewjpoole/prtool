import { describe, expect, it } from 'vitest';
import { alignBlocks, lcsPairs, similarity } from './align';
import { isSafeHttp, parseBlocks } from './blocks';
import { diffTables } from './tablediff';
import { diffTokens, onlyWhitespace, tokenize, wordDiff } from './worddiff';

const rows = (a: string, b: string) => alignBlocks(parseBlocks(a), parseBlocks(b)).map((r) => r.status);

describe('parseBlocks', () => {
  it('keeps each block with its line range and source', () => {
    const b = parseBlocks('# Title\n\nSome *text*\nmore\n\n- a\n- b\n\n```js\nx\n```\n');
    expect(b.map((x) => [x.type, x.from, x.to])).toEqual([['heading', 0, 0], ['paragraph', 2, 3], ['list', 5, 6], ['code', 8, 10]]);
    expect(b[1]!.html).toContain('<em>text</em>');
    expect(b[3]!.html).toContain('data-lang="js"');
  });

  it('reads a table into cells with alignment', () => {
    const [t] = parseBlocks('| a | b |\n|:--|--:|\n| 1 | **2** |\n');
    expect(t!.table!.head.map((c) => [c.text, c.align])).toEqual([['a', 'left'], ['b', 'right']]);
    expect(t!.table!.rows[0]![1]!.html).toBe('<strong>2</strong>');
  });

  it('GFM: strikethrough and task lists', () => {
    const b = parseBlocks('~~gone~~\n\n- [x] done\n- [ ] todo\n');
    expect(b[0]!.html).toContain('<del>gone</del>');
    expect(b[1]!.html).toContain('aria-checked="true"');
    expect(b[1]!.html).not.toContain('<input');
  });
});

describe('the renderer treats the content as untrusted', () => {
  const html = (md: string) => parseBlocks(md).map((b) => b.html + (b.table ? JSON.stringify(b.table) : '')).join('');
  const payloads = [
    '<script>alert(1)</script>',
    '<img src=x onerror=alert(1)>',
    '<svg onload=alert(1)><circle/></svg>',
    '<iframe src="javascript:alert(1)"></iframe>',
    '<style>body{background:url(//evil)}</style>',
    '<a href="javascript:alert(1)">x</a>',
    '<div onclick="alert(1)">x</div>',
    '<details open ontoggle=alert(1)>',
  ];
  for (const p of payloads) {
    it(`raw HTML is shown as text: ${p.slice(0, 30)}`, () => {
      const out = html(p + '\n\ntext ' + p + ' more');
      expect(out).not.toMatch(/<(script|img|svg|iframe|style|a|div|details)[\s>]/i);
      expect(out).toContain('&lt;');
    });
  }

  it('links: only http(s) become links; everything else is inert text with the target in a tooltip', () => {
    const out = html('[a](javascript:alert(1)) [b](data:text/html;base64,PHNjcmlwdD4=) [c](vbscript:x) [d](/rel/path) [e](https://ok.example/x) [f](http://ok.example) [g](mailto:a@b.c)');
    expect(out).not.toMatch(/\shref="(javascript|data|vbscript|\/rel|mailto)/i);
    expect(out.match(/<a /g)).toHaveLength(2);
    expect(out).toContain('rel="noopener noreferrer nofollow"');
    expect(out.match(/class="md-link"/g)).toHaveLength(5);
  });

  it('images are never emitted, only a placeholder with the alt text', () => {
    const out = html('![alt text](https://track.example/p.png) ![x](data:image/png;base64,AAAA) ![y](rel.png "t")');
    expect(out).not.toContain('<img');
    expect(out).not.toMatch(/\ssrc=/);
    expect(out).toContain('[image: alt text]');
    expect(out.match(/class="md-img"/g)).toHaveLength(3);
  });

  it('quotes in alt text, titles and fence languages cannot break out of attributes', () => {
    const out = html('![a" onmouseover="alert(1)](http://x.example/"><script>)\n\n```js" onfocus="x\ncode\n```\n\n[t](https://x.example/a"onmouseover="x)');
    // An attribute value is closed by its quote; here every quote from the content is escaped.
    expect(out).not.toMatch(/"\s+on\w+=/);
    expect(out).toContain('&quot;');
    expect(out).not.toContain('<script');
  });

  it('isSafeHttp rejects spaces, control characters, other schemes and very long targets', () => {
    expect(isSafeHttp('https://a.example/x?y=1#z')).toBe(true);
    for (const bad of ['javascript:alert(1)', 'https://a b', 'https://a\n.example', 'HTTP://a.example/\u0001', 'ftp://x', 'https://x/"', 'https://' + 'a'.repeat(2100)]) expect(isSafeHttp(bad)).toBe(false);
  });
});

describe('word diff', () => {
  it('tokenises words, punctuation and whitespace runs separately', () => {
    expect(tokenize('Hello,  world!')).toEqual(['Hello', ',', '  ', 'world', '!']);
  });

  it('finds the changed words only', () => {
    const d = wordDiff('The quick brown fox', 'The slow brown fox');
    const ops = d.segs.map((s) => [s.op, s.op === 'ins' ? d.new.slice(...s.b) : d.old.slice(...s.a)]);
    expect(ops).toEqual([['eq', ['The', ' ']], ['del', ['quick']], ['ins', ['slow']], ['eq', [' ', 'brown', ' ', 'fox']]]);
  });

  it('shows whitespace changes, and says when that is all there is', () => {
    const d = wordDiff('a  b', 'a b');
    expect(d.segs.some((s) => s.op !== 'eq')).toBe(true);
    expect(onlyWhitespace(d)).toBe(true);
    expect(onlyWhitespace(wordDiff('a b', 'a c'))).toBe(false);
    expect(onlyWhitespace(wordDiff('same', 'same'))).toBe(true);
  });

  it('handles empty sides and replaces a huge middle in one piece', () => {
    expect(diffTokens([], ['a']).map((s) => s.op)).toEqual(['ins']);
    expect(diffTokens(['a'], []).map((s) => s.op)).toEqual(['del']);
    const big = Array.from({ length: 2500 }, (_, i) => `w${i}`);
    const other = Array.from({ length: 2500 }, (_, i) => `x${i}`);
    expect(diffTokens(big, other).map((s) => s.op)).toEqual(['del', 'ins']);
  });
});

describe('block alignment', () => {
  it('equal documents are all same; whitespace-only edits are flagged, not hidden', () => {
    expect(rows('# A\n\nText\n', '# A\n\nText\n')).toEqual(['same', 'same']);
    expect(rows('# A\n\nSome   text\n', '# A\n\nSome text\n')).toEqual(['same', 'ws']);
    expect(rows('A paragraph.\n', 'A paragraph.  \n')).toEqual(['ws']);
  });

  it('pairs an edited block, and shows an added and a removed one', () => {
    expect(rows('# Intro\n\nOld text here.\n\nKeep.\n', '# Introduction\n\nNew text here.\n\nKeep.\n\nBrand new.\n')).toEqual(['changed', 'changed', 'same', 'added']);
    expect(rows('One.\n\nTwo.\n\nThree.\n', 'One.\n\nThree.\n')).toEqual(['same', 'removed', 'same']);
    expect(rows('', 'x\n')).toEqual(['added']);
    expect(rows('x\n', '')).toEqual(['removed']);
  });

  it('unrelated blocks of the same kind are not forced together', () => {
    expect(rows('Alpha beta gamma.\n\n# H\n', 'Completely different words entirely here.\n\nAnother new paragraph.\n\n# H\n')).toEqual(['removed', 'added', 'added', 'same']);
    // a lone pair of the same kind is a change, whatever the words
    expect(rows('Alpha beta.\n', 'Zed omega.\n')).toEqual(['changed']);
  });

  it('keeps the order of the document', () => {
    const r = alignBlocks(parseBlocks('a\n\nb\n\nc\n'), parseBlocks('c\n\nb\n\na\n'));
    expect(r.filter((x) => x.new).map((x) => x.new!.text)).toEqual(['c', 'b', 'a']);
  });

  it('similarity and lcs basics', () => {
    expect(similarity('a b c', 'a b d')).toBeCloseTo(0.5);
    expect(similarity('', '')).toBe(1);
    expect(lcsPairs([1, 2, 3, 4], [2, 4, 5], (x, y) => x === y)).toEqual([[1, 0], [3, 1]]);
  });
});

describe('table diff', () => {
  const tbl = (md: string) => parseBlocks(md)[0]!.table!;
  const base = '| Name | Qty | Note |\n|---|---|---|\n| apple | 1 | red |\n| pear | 2 | green |\n| plum | 3 | blue |\n';

  it('marks a changed cell and nothing else', () => {
    const r = diffTables(tbl(base), tbl(base.replace('| pear | 2 |', '| pear | 5 |')));
    expect(r.map((x) => x.status)).toEqual(['same', 'same', 'changed', 'same']);
    expect(r[2]!.cells).toEqual(['same', 'changed', 'same']);
  });

  it('marks added and removed rows', () => {
    const added = diffTables(tbl(base), tbl(base + '| fig | 4 | purple |\n'));
    expect(added.map((x) => x.status)).toEqual(['same', 'same', 'same', 'same', 'added']);
    const removed = diffTables(tbl(base), tbl(base.replace('| pear | 2 | green |\n', '')));
    expect(removed.map((x) => x.status)).toEqual(['same', 'same', 'removed', 'same']);
    expect(removed[2]!.old![0]!.text).toBe('pear');
  });

  it('marks an added column and a changed header', () => {
    const wider = '| Name | Qty | Note | Price |\n|---|---|---|---|\n| apple | 1 | red | 3 |\n| pear | 2 | green | 4 |\n| plum | 3 | blue | 5 |\n';
    const r = diffTables(tbl(base), tbl(wider));
    expect(r[0]!.cells).toEqual(['same', 'same', 'same', 'added']);
    expect(r[1]!.status).toBe('changed');
    const renamed = diffTables(tbl(base), tbl(base.replace('Qty', 'Count')));
    expect(renamed[0]!.status).toBe('changed');
    expect(renamed[0]!.cells[1]).toBe('changed');
  });

  it('an edited row pairs with its old row; an unrelated one is removed and added', () => {
    const r = diffTables(tbl(base), tbl(base.replace('| plum | 3 | blue |', '| plum | 3 | indigo |')));
    expect(r.map((x) => x.status)).toEqual(['same', 'same', 'same', 'changed']);
    const swap = diffTables(tbl(base), tbl(base.replace('| plum | 3 | blue |', '| fig | 9 | tan |')));
    expect(swap.map((x) => x.status)).toEqual(['same', 'same', 'same', 'removed', 'added']);
  });
});
