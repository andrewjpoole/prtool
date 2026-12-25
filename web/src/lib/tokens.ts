/**
 * Shiki tokens -> render-ready segments. Token text is only ever data for a React text child (never HTML), and colours
 * are checked against a strict hex pattern before they reach a style custom property.
 */

export const FS_ITALIC = 1;
export const FS_BOLD = 2;
export const FS_UNDERLINE = 4;

export interface Segment {
  text: string;
  /** Colour for the light and dark themes (#rgb, #rgba, #rrggbb, #rrggbbaa), when the theme sets one. */
  light?: string;
  dark?: string;
  /** Bit flags: 1 italic, 2 bold, 4 underline. */
  fs: number;
}

export type TokenLine = Segment[];

/** The part of Shiki's ThemedToken (from codeToTokensWithThemes) that we use. */
export interface ThemedLike {
  content: string;
  variants: Record<string, { color?: string; fontStyle?: number } | undefined>;
}

const HEX = /^#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/;

export function safeColor(c: unknown): string | undefined {
  return typeof c === 'string' && HEX.test(c) ? c : undefined;
}

export function toSegments(line: readonly ThemedLike[]): TokenLine {
  const out: TokenLine = [];
  for (const t of line) {
    if (!t.content) continue;
    const light = t.variants['light'];
    const dark = t.variants['dark'];
    const fsRaw = light?.fontStyle ?? dark?.fontStyle ?? 0;
    const seg: Segment = { text: t.content, fs: Number.isInteger(fsRaw) && fsRaw > 0 ? fsRaw & 7 : 0 };
    const l = safeColor(light?.color);
    const d = safeColor(dark?.color);
    if (l) seg.light = l;
    if (d) seg.dark = d;
    out.push(seg);
  }
  return out;
}

export const plainLine = (code: string): TokenLine => (code ? [{ text: code, fs: 0 }] : []);

export function segmentClass(s: Segment): string {
  let c = s.light || s.dark ? 'tok' : '';
  if (s.fs & FS_ITALIC) c += ' tok-i';
  if (s.fs & FS_BOLD) c += ' tok-b';
  if (s.fs & FS_UNDERLINE) c += ' tok-u';
  return c.trim();
}

/** CSS custom properties for a segment; only validated colours get in. */
export function segmentVars(s: Segment): Record<string, string> | undefined {
  if (!s.light && !s.dark) return undefined;
  const v: Record<string, string> = {};
  if (s.light) v['--l'] = s.light;
  if (s.dark) v['--d'] = s.dark;
  return v;
}
