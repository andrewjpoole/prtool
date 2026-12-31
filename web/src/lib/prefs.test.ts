import { describe, expect, it } from 'vitest';
import { clampWidth, initialCollapsed, parseFlag, parseMdLayout, parseMdView, parseHeaderMode, DEFAULT_HEADER, parseHl, parseOpenState, parseStopSet, DEFAULT_HL, parseWidth, railMax, RAIL_DEFAULT, serializeOpenState } from './prefs';

describe('rail width', () => {
  it('caps at 60% of the viewport or 700px, never below 240', () => {
    expect(railMax(1280)).toBe(700);
    expect(railMax(1000)).toBe(600);
    expect(railMax(300)).toBe(240);
    expect(railMax(Number.NaN)).toBe(700);
  });

  it('clamps', () => {
    expect(clampWidth(50, 1280)).toBe(240);
    expect(clampWidth(5000, 1280)).toBe(700);
    expect(clampWidth(5000, 1000)).toBe(600);
    expect(clampWidth(333.4, 1280)).toBe(333);
    expect(clampWidth(Number.NaN, 1280)).toBe(RAIL_DEFAULT);
    expect(clampWidth(Infinity, 1280)).toBe(RAIL_DEFAULT);
  });

  it('parses stored values defensively', () => {
    expect(parseWidth('400', 1280)).toBe(400);
    expect(parseWidth('100', 1280)).toBe(240);
    expect(parseWidth('99999', 1280)).toBe(700);
    for (const bad of [null, undefined, '', 'abc', '-5', '1e3', '12px', '{"a":1}', '0x40', '3.5', '999999']) {
      expect(parseWidth(bad, 1280), String(bad)).toBe(RAIL_DEFAULT);
    }
    expect(parseWidth('320', 400)).toBe(240);
  });
});

describe('collapsed flag', () => {
  it('parses flags and ignores garbage', () => {
    expect(parseFlag('1')).toBe(true);
    expect(parseFlag('false')).toBe(false);
    for (const bad of [null, undefined, '', 'yes', '2', '{}']) expect(parseFlag(bad)).toBeNull();
  });

  it('defaults to collapsed under 900px, but a stored choice wins', () => {
    expect(initialCollapsed(null, 899)).toBe(true);
    expect(initialCollapsed(null, 900)).toBe(false);
    expect(initialCollapsed('0', 500)).toBe(false);
    expect(initialCollapsed('1', 1600)).toBe(true);
    expect(initialCollapsed('junk', 500)).toBe(true);
  });
});

describe('tree open state', () => {
  it('round-trips explicit choices', () => {
    const m = new Map([['gf:g1', false], ['gd:g1:src', true]]);
    expect(parseOpenState(serializeOpenState(m))).toEqual(m);
  });

  it('ignores anything that is not an object of booleans', () => {
    for (const bad of [null, undefined, '', 'x', '[]', '1', 'null', '{"a":1}x', '"s"']) expect(parseOpenState(bad as string).size, String(bad)).toBe(0);
    expect([...parseOpenState('{"a":true,"b":"yes","c":1,"d":false,"":true}')]).toEqual([['a', true], ['d', false]]);
  });

  it('is bounded', () => {
    const big = Object.fromEntries(Array.from({ length: 2000 }, (_, i) => [`k${i}`, true]));
    expect(parseOpenState(JSON.stringify(big)).size).toBe(500);
    expect(parseOpenState('x'.repeat(200_000)).size).toBe(0);
    expect(parseOpenState(JSON.stringify({ ['k'.repeat(401)]: true })).size).toBe(0);
  });
});

describe('highlight style and whole-file stops', () => {
  it('only A to D are accepted; anything else is the default', () => {
    for (const v of ['A', 'B', 'C', 'D']) expect(parseHl(v)).toBe(v);
    for (const v of ['full', 'slim', 'inline'] as const) expect(parseHeaderMode(v)).toBe(v);
    expect(DEFAULT_HEADER).toBe('full');
    for (const bad of [null, undefined, '', 'Full', 'band', '<b>']) expect(parseHeaderMode(bad as string)).toBe('full');
    for (const bad of [null, undefined, '', 'a', 'E', 'AB', '<b>']) expect(parseHl(bad as string)).toBe(DEFAULT_HL);
  });

  it('stop sets keep only well-formed stop keys', () => {
    expect([...parseStopSet('rh1/7,rh2/0,bad,1x/2,rh1/99999,../x/1,rh1/7')].sort()).toEqual(['rh1/7', 'rh2/0']);
    expect(parseStopSet(null).size).toBe(0);
    expect(parseStopSet('x'.repeat(30_000)).size).toBe(0);
  });
});

describe('markdown view preferences', () => {
  it('default to rendered and side-by-side; only the exact other value changes them', () => {
    expect(parseMdView(null)).toBe('rendered');
    expect(parseMdView('raw')).toBe('raw');
    for (const bad of ['', 'Raw', 'x', undefined]) expect(parseMdView(bad)).toBe('rendered');
    expect(parseMdLayout(null)).toBe('side');
    expect(parseMdLayout('inline')).toBe('inline');
    for (const bad of ['', 'Inline', 'x', undefined]) expect(parseMdLayout(bad)).toBe('side');
  });
});
