/** Local UI preferences only. Nothing from a story is ever stored. */

export const KEY_COLLAPSED = 'prtool.rail.collapsed';
export const KEY_WIDTH = 'prtool.rail.width';
export const KEY_WRAP = 'prtool.wrap';

export const RAIL_DEFAULT = 320;
export const RAIL_MIN = 240;
export const RAIL_ABS_MAX = 700;
export const RAIL_STEP = 16;
export const NARROW_VIEWPORT = 900;

/** The widest the rail may be: 60% of the viewport or 700px, whichever is smaller (never below the minimum). */
export function railMax(viewport: number): number {
  if (!Number.isFinite(viewport)) return RAIL_ABS_MAX;
  return Math.max(RAIL_MIN, Math.min(RAIL_ABS_MAX, Math.floor(viewport * 0.6)));
}

export function clampWidth(width: number, viewport: number): number {
  if (!Number.isFinite(width)) return Math.min(RAIL_DEFAULT, railMax(viewport));
  return Math.round(Math.min(railMax(viewport), Math.max(RAIL_MIN, width)));
}

/** A stored width: only plain integers are accepted; anything else gives the default. */
export function parseWidth(raw: string | null | undefined, viewport: number): number {
  if (typeof raw !== 'string' || !/^\d{1,5}$/.test(raw.trim())) return clampWidth(RAIL_DEFAULT, viewport);
  return clampWidth(Number(raw.trim()), viewport);
}

/** A stored flag: "1"/"true" and "0"/"false"; anything else is "not set". */
export function parseFlag(raw: string | null | undefined): boolean | null {
  if (raw === '1' || raw === 'true') return true;
  if (raw === '0' || raw === 'false') return false;
  return null;
}

/** Collapsed unless the user chose otherwise; a narrow viewport starts collapsed. */
export function initialCollapsed(raw: string | null | undefined, viewport: number): boolean {
  return parseFlag(raw) ?? viewport < NARROW_VIEWPORT;
}

export function readPref(key: string): string | null {
  try {
    return window.localStorage.getItem(key);
  } catch {
    return null;
  }
}

export function writePref(key: string, value: string): void {
  try {
    window.localStorage.setItem(key, value);
  } catch {
    /* storage unavailable: the preference lasts for this page only */
  }
}

export const KEY_OPEN = 'prtool.rail.open';
export const KEY_MARKERS = 'prtool.trail.markers';
export const KEY_TRAIL_NOTE = 'prtool.trail.note';
const MAX_OPEN_ENTRIES = 500;

/** Stored open/closed state of tree folders: a JSON object of key -> boolean. Anything else is ignored. */
export function parseOpenState(raw: string | null | undefined): Map<string, boolean> {
  const out = new Map<string, boolean>();
  if (typeof raw !== 'string' || raw.length > 100_000) return out;
  let v: unknown;
  try {
    v = JSON.parse(raw);
  } catch {
    return out;
  }
  if (!v || typeof v !== 'object' || Array.isArray(v)) return out;
  for (const [k, open] of Object.entries(v)) {
    if (out.size >= MAX_OPEN_ENTRIES) break;
    if (typeof open === 'boolean' && k.length > 0 && k.length <= 400) out.set(k, open);
  }
  return out;
}

export function serializeOpenState(state: ReadonlyMap<string, boolean>): string {
  const entries = [...state].slice(-MAX_OPEN_ENTRIES);
  return JSON.stringify(Object.fromEntries(entries));
}

export const KEY_HL = 'prtool.trail.highlight';
export const HL_STYLES = ['A', 'B', 'C', 'D'] as const;
export type HlStyle = (typeof HL_STYLES)[number];
export const DEFAULT_HL: HlStyle = 'B';
export const HL_NAMES: Record<HlStyle, string> = {
  A: 'A · gutter bar',
  B: 'B · gutter bar + tint',
  C: 'C · filled numbers',
  D: 'D · outline box',
};

/** A stored highlight style; anything else is the default. */
export function parseHl(raw: string | null | undefined): HlStyle {
  return HL_STYLES.find((x) => x === raw) ?? DEFAULT_HL;
}

export const KEY_HEADER = 'prtool.trail.header';
export const HEADER_MODES = ['full', 'slim', 'inline'] as const;
export type HeaderMode = (typeof HEADER_MODES)[number];
export const DEFAULT_HEADER: HeaderMode = 'full';
export const HEADER_NAMES: Record<HeaderMode, string> = {
  full: 'Full',
  slim: 'Slim',
  inline: 'Inline',
};

/** A stored header mode; anything else is the default. */
export function parseHeaderMode(raw: string | null | undefined): HeaderMode {
  return HEADER_MODES.find((x) => x === raw) ?? DEFAULT_HEADER;
}

const KEY_WHOLE = 'prtool.trail.whole';

/** Stops switched to the whole-file view, for this browser session only (stop keys like "rh1/7"). */
export function parseStopSet(raw: string | null | undefined): Set<string> {
  const out = new Set<string>();
  if (typeof raw !== 'string' || raw.length > 20_000) return out;
  for (const part of raw.split(',')) if (/^[A-Za-z][A-Za-z0-9_-]{0,63}\/[0-9]{1,4}$/.test(part) && out.size < 500) out.add(part);
  return out;
}

export function readWholeStops(): Set<string> {
  try {
    return parseStopSet(window.sessionStorage.getItem(KEY_WHOLE));
  } catch {
    return new Set();
  }
}

export function writeWholeStops(set: ReadonlySet<string>): void {
  try {
    window.sessionStorage.setItem(KEY_WHOLE, [...set].join(','));
  } catch {
    /* storage unavailable: the choice lasts for this page only */
  }
}

/* ---------- rendered markdown ---------- */

export const KEY_MD_VIEW = 'prtool.md.view';
export const KEY_MD_LAYOUT = 'prtool.md.layout';
export type MdView = 'raw' | 'rendered';
export type MdLayout = 'side' | 'inline';

/** Rendered unless the reader chose raw; anything unknown is the default. */
export function parseMdView(raw: string | null | undefined): MdView {
  return raw === 'raw' ? 'raw' : 'rendered';
}

/** Side-by-side unless the reader chose inline. */
export function parseMdLayout(raw: string | null | undefined): MdLayout {
  return raw === 'inline' ? 'inline' : 'side';
}

export const KEY_STATS_OPEN = 'prtool.stats.open';
export const KEY_STATS_DEPTH = 'prtool.stats.depth';
