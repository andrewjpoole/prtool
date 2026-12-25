import { describe, expect, it } from 'vitest';
import { clampWidth, initialCollapsed, parseFlag, parseWidth, railMax, RAIL_DEFAULT } from './prefs';

describe('rail width', () => {
  it('caps at 60% of the viewport or 700px, never below 200', () => {
    expect(railMax(1280)).toBe(700);
    expect(railMax(1000)).toBe(600);
    expect(railMax(300)).toBe(200);
    expect(railMax(Number.NaN)).toBe(700);
  });

  it('clamps', () => {
    expect(clampWidth(50, 1280)).toBe(200);
    expect(clampWidth(5000, 1280)).toBe(700);
    expect(clampWidth(5000, 1000)).toBe(600);
    expect(clampWidth(333.4, 1280)).toBe(333);
    expect(clampWidth(Number.NaN, 1280)).toBe(RAIL_DEFAULT);
    expect(clampWidth(Infinity, 1280)).toBe(RAIL_DEFAULT);
  });

  it('parses stored values defensively', () => {
    expect(parseWidth('400', 1280)).toBe(400);
    expect(parseWidth('100', 1280)).toBe(200);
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
