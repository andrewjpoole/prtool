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

const stroke = { fill: 'none', stroke: 'currentColor', strokeWidth: 1.5, strokeLinecap: 'round' as const, strokeLinejoin: 'round' as const };

/** The whole-file switch (as GitHub's expand and collapse): chevrons away from, or towards, the middle. */
export function UnfoldAllIcon({ size = 16 }: { size?: number }) {
  return (
    <svg {...base} width={size} height={size} className="icn icn-fold">
      <path d="M4.5 5.5L8 2 11.5 5.5M4.5 10.5L8 14l3.5-3.5" {...stroke} />
    </svg>
  );
}

export function FoldIcon({ size = 16 }: { size?: number }) {
  return (
    <svg {...base} width={size} height={size} className="icn icn-fold">
      <path d="M4.5 2.5L8 6 11.5 2.5M4.5 13.5L8 10l3.5 3.5" {...stroke} />
    </svg>
  );
}

/** A speech bubble. Filled: a conversation is anchored here. Outlined: start one ("Add comment"). */
export function CommentIcon({ size = 16, filled = false }: { size?: number; filled?: boolean }) {
  return (
    <svg {...base} width={size} height={size} className={`icn icn-cm${filled ? ' icn-cm-filled' : ''}`}>
      <path d="M2.5 3h11v7.5H8L5 13.5v-3H2.5z" fill={filled ? 'currentColor' : 'none'} stroke="currentColor" strokeWidth="1.5" strokeLinejoin="round" />
    </svg>
  );
}
