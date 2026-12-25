/** Local UI preferences only. Nothing from a story is ever stored. */

export const KEY_COLLAPSED = 'prtool.rail.collapsed';
export const KEY_WIDTH = 'prtool.rail.width';
export const KEY_WRAP = 'prtool.wrap';

export const RAIL_DEFAULT = 320;
export const RAIL_MIN = 200;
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
