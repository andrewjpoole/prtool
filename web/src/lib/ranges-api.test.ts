import { describe, expect, it } from 'vitest';
import { classifyRanges } from './api';

const ok = { path: 'a.cs', side: 'head', repo: null, sha: null, totalLines: 40, ranges: [[3, 4], [1, 2]], reviewedLines: 4, totals: { files: 1, ranges: 2, lines: 4 } };

describe('classifyRanges', () => {
  it('reads a good answer, merging the ranges for display', () => {
    expect(classifyRanges(200, ok)).toEqual({ ok: true, data: { path: 'a.cs', side: 'head', repo: null, sha: null, totalLines: 40, ranges: [[1, 4]], reviewedLines: 4 } });
    const other = classifyRanges(200, { ...ok, repo: 'o/r', sha: 'ab'.repeat(20) });
    expect(other.ok && other.data.repo).toBe('o/r');
  });

  it('turns a malformed 200 into a server error, not a crash', () => {
    for (const body of [null, {}, { ...ok, ranges: 'x' }, { ...ok, side: 'both' }, { ...ok, totalLines: '4' }]) {
      expect(classifyRanges(200, body)).toEqual({ ok: false, error: { kind: 'server', status: 200 } });
    }
  });

  it('names each refusal', () => {
    expect(classifyRanges(400, { status: 'bad-request' })).toEqual({ ok: false, error: { kind: 'bad-request' } });
    expect(classifyRanges(400, { status: 'limit-reached' })).toEqual({ ok: false, error: { kind: 'limit-reached' } });
    expect(classifyRanges(404, { status: 'not-found' })).toEqual({ ok: false, error: { kind: 'not-found' } });
    expect(classifyRanges(404, { status: 'not-fetched', command: 'prtool files fetch x' })).toEqual({ ok: false, error: { kind: 'not-fetched', command: 'prtool files fetch x' } });
    expect(classifyRanges(403, {})).toEqual({ ok: false, error: { kind: 'forbidden' } });
    expect(classifyRanges(500, {})).toEqual({ ok: false, error: { kind: 'server', status: 500 } });
  });

  it('makes the command safe to show as text', () => {
    const r = classifyRanges(404, { status: 'not-fetched', command: 'a\u202eb\u0007' });
    expect(r.ok === false && r.error.kind === 'not-fetched' && r.error.command).toBe('a\uFFFDb\uFFFD');
  });
});
