/** Gutter and list icons: one 16px box, currentColor, so the two markers have the same size and weight. Shapes differ, not just colour. */

const base = { viewBox: '0 0 16 16', focusable: 'false' as const, 'aria-hidden': true as const };

/** A bookmark ribbon: filled when something is bookmarked, an outline for "add". */
export function BookmarkIcon({ filled = true, size = 16 }: { filled?: boolean; size?: number }) {
  return (
    <svg {...base} width={size} height={size} className="icn icn-bm">
      <path d="M4 2h8v12l-4-3.2L4 14z" fill={filled ? 'currentColor' : 'none'} stroke="currentColor" strokeWidth="1.5" strokeLinejoin="round" />
    </svg>
  );
}

/** A rabbit hole: a rim with a dark opening. */
export function HoleIcon({ size = 16 }: { size?: number }) {
  return (
    <svg {...base} width={size} height={size} className="icn icn-hole">
      <circle cx="8" cy="8" r="6.2" fill="none" stroke="currentColor" strokeWidth="1.5" />
      <ellipse cx="8" cy="8.7" rx="3.4" ry="2.5" fill="currentColor" />
    </svg>
  );
}
