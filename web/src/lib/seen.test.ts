import { describe, expect, it } from 'vitest';
import { parseSeen, readSeen, seenKey, serializeSeen, withSeen, writeSeen, type StorageLike } from './seen';

function memory(initial: Record<string, string> = {}): StorageLike & { data: Record<string, string> } {
  const data = { ...initial };
  return { data, getItem: (k) => (k in data ? (data[k] ?? null) : null), setItem: (k, v) => void (data[k] = v) };
}

const PR = { owner: 'example-org', repo: 'example-repo', number: 42 };

describe('seen storage', () => {
  it('the key names the PR, the diff fingerprint and the trail', () => {
    const k = seenKey(PR, 'dfp1-abc', 'rh1');
    expect(k).toContain('example-org/example-repo#42');
    expect(k).toContain('dfp1-abc');
    expect(k.endsWith('.rh1')).toBe(true);
    expect(seenKey(PR, 'dfp1-other', 'rh1')).not.toBe(k);
    expect(seenKey(PR, 'dfp1-abc', 'rh2')).not.toBe(k);
    expect(seenKey({ ...PR, number: 43 }, 'dfp1-abc', 'rh1')).not.toBe(k);
  });

  it('round-trips sorted indexes', () => {
    expect(serializeSeen(new Set([3, 0, 2]))).toBe('0,2,3');
    expect([...parseSeen('0,2,3', 5)]).toEqual([0, 2, 3]);
    expect(serializeSeen(new Set())).toBe('');
    expect(parseSeen('', 5).size).toBe(0);
  });

  it('ignores garbage, out-of-range and non-canonical values', () => {
    expect([...parseSeen('1,x,-2,1.5,007,99,3, 4,,2', 5)].sort()).toEqual([1, 2, 3]);
    expect(parseSeen(null, 5).size).toBe(0);
    expect(parseSeen(undefined, 5).size).toBe(0);
    expect(parseSeen('{"a":1}', 5).size).toBe(0);
    expect(parseSeen('1'.repeat(200_000), 5).size).toBe(0);
    expect(parseSeen('1', 0).size).toBe(0);
  });

  it('reads and writes through storage', () => {
    const s = memory();
    const key = seenKey(PR, 'f', 't');
    expect(readSeen(key, 4, s).size).toBe(0);
    expect(writeSeen(key, new Set([1, 3]), s)).toBe(true);
    expect(s.data[key]).toBe('1,3');
    expect([...readSeen(key, 4, s)]).toEqual([1, 3]);
    // A shorter trail drops indexes that no longer exist.
    expect([...readSeen(key, 2, s)]).toEqual([1]);
  });

  it('keeps trails and PR versions apart', () => {
    const s = memory();
    writeSeen(seenKey(PR, 'f1', 't'), new Set([0]), s);
    expect(readSeen(seenKey(PR, 'f2', 't'), 3, s).size).toBe(0);
    expect(readSeen(seenKey(PR, 'f1', 'u'), 3, s).size).toBe(0);
  });

  it('survives storage that is missing or throws', () => {
    const boom: StorageLike = {
      getItem: () => {
        throw new Error('denied');
      },
      setItem: () => {
        throw new Error('full');
      },
    };
    expect(readSeen('k', 3, boom).size).toBe(0);
    expect(writeSeen('k', new Set([1]), boom)).toBe(false);
    expect(readSeen('k', 3, null).size).toBe(0);
    expect(writeSeen('k', new Set([1]), null)).toBe(false);
  });

  it('stores nothing but the indexes', () => {
    const s = memory();
    writeSeen('k', new Set([0, 1]), s);
    expect(s.data['k']).toMatch(/^[0-9,]*$/);
  });

  it('withSeen does not mutate its input', () => {
    const a = new Set([1]);
    const b = withSeen(a, 2, true);
    expect([...a]).toEqual([1]);
    expect([...b].sort()).toEqual([1, 2]);
    expect([...withSeen(b, 1, false)]).toEqual([2]);
  });
});
