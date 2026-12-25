/**
 * Keeps the reader's place when cards appear or disappear (Hide reviewed, bulk marks, collapsing).
 * Before a change: capture the first card at or below the header, with its offset from the header.
 * After it: find that card, or the one that took its place, and return how far to scroll to restore the offset.
 */

export interface CardBox {
  key: string;
  top: number;
  bottom: number;
}

export interface Anchor {
  key: string;
  /** Distance from the header's bottom edge to the card's top edge. */
  offset: number;
  /** The cards in display order when the anchor was taken (to find a replacement). */
  order: string[];
}

export function captureAnchor(cards: readonly CardBox[], headerBottom: number): Anchor | null {
  if (cards.length === 0) return null;
  let pick = cards.find((c) => c.top >= headerBottom - 0.5);
  if (!pick) {
    // Every card starts above the header: use the last one still reaching into the viewport, else the last card.
    pick = [...cards].reverse().find((c) => c.bottom > headerBottom) ?? cards[cards.length - 1]!;
  }
  return { key: pick.key, offset: pick.top - headerBottom, order: cards.map((c) => c.key) };
}

/** The scroll delta that puts the anchor (or its successor) back at its offset; null when nothing survives. */
export function restoreDelta(anchor: Anchor, after: readonly CardBox[], headerBottom: number): number | null {
  const byKey = new Map(after.map((c) => [c.key, c]));
  let target = byKey.get(anchor.key);
  if (!target) {
    const at = anchor.order.indexOf(anchor.key);
    for (let i = at + 1; i < anchor.order.length && !target; i++) target = byKey.get(anchor.order[i]!);
    if (!target) {
      for (let i = at - 1; i >= 0 && !target; i--) target = byKey.get(anchor.order[i]!);
    }
  }
  if (!target) return null;
  return target.top - headerBottom - anchor.offset;
}
