import { describe, expect, it } from 'vitest';
import { captureAnchor, restoreDelta, type CardBox } from './anchor';

const box = (key: string, top: number, h = 100): CardBox => ({ key, top, bottom: top + h });

describe('scroll anchor', () => {
  const header = 100;

  it('anchors on the first card at or below the header', () => {
    const a = captureAnchor([box('a', -50), box('b', 90), box('c', 130), box('d', 300)], header)!;
    expect(a.key).toBe('c');
    expect(a.offset).toBe(30);
    expect(a.order).toEqual(['a', 'b', 'c', 'd']);
  });

  it('falls back to the card reaching into the viewport when all start above it', () => {
    expect(captureAnchor([box('a', -300), box('b', 20, 200)], header)!.key).toBe('b');
    expect(captureAnchor([], header)).toBeNull();
  });

  it('restores the offset when cards above were removed', () => {
    const a = captureAnchor([box('a', -400), box('b', -200), box('c', 150), box('d', 400)], header)!;
    // a and b disappear, so c moved up by 600px
    expect(restoreDelta(a, [box('c', -450), box('d', -200)], header)).toBe(-450 - header - 50);
    // scrolling by that delta puts c back at the same distance from the header
  });

  it('moves the replacement to the offset when the anchor itself was removed', () => {
    const a = captureAnchor([box('a', 120), box('b', 300), box('c', 500)], header)!;
    expect(a.key).toBe('a');
    // a is gone; b slid up into its place exactly: nothing to do
    expect(restoreDelta(a, [box('b', 120), box('c', 320)], header)).toBe(0);
    // b is gone too: c is next
    expect(restoreDelta(a, [box('c', 120)], header)).toBe(0);
    expect(restoreDelta(a, [box('c', 70)], header)).toBe(-50);
  });

  it('uses an earlier card when nothing after the anchor survives, and null when nothing does', () => {
    const a = captureAnchor([box('a', -300), box('b', 150)], header)!;
    expect(a.key).toBe('b');
    expect(restoreDelta(a, [box('a', -350)], header)).toBe(-350 - header - 50);
    expect(restoreDelta(a, [], header)).toBeNull();
  });

  it('is zero when nothing moved', () => {
    const cards = [box('a', 130), box('b', 300)];
    expect(restoreDelta(captureAnchor(cards, header)!, cards, header)).toBe(0);
  });
});
