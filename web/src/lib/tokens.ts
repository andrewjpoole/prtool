/**
 * Turns highlight.js HTML into per-line token segments without touching the DOM or innerHTML.
 * Only `<span class="hljs-...">`, `</span>` and text (with a few entities) are understood; every other
 * piece of markup is kept as literal text, so hostile or unexpected input can only ever show as text.
 */

export interface Segment {
  text: string;
  /** The innermost highlight class list (e.g. "hljs-keyword"), or '' for plain text. */
  cls: string;
}

export type TokenLine = Segment[];

const OPEN = /^<span class="([^"<>&]*)">/;
const CLASS_OK = /^(hljs-[a-z_-]+|language-[A-Za-z0-9_-]+)$/;
const ENTITIES: Record<string, string> = { '&amp;': '&', '&lt;': '<', '&gt;': '>', '&quot;': '"', '&#x27;': "'", '&#39;': "'" };

function decode(text: string): string {
  return text.replace(/&(?:amp|lt|gt|quot|#x27|#39);/g, (m) => ENTITIES[m] ?? m);
}

function validClasses(value: string): string | null {
  const parts = value.split(/\s+/).filter(Boolean);
  if (parts.length === 0) return null;
  // hljs may add sub-scope classes like "title function_"; accept those next to a valid hljs- class.
  const ok = parts.every((p) => CLASS_OK.test(p) || /^[a-z_]+_{1,2}$/.test(p) || /^[a-z]+_?$/.test(p));
  return ok && parts.some((p) => CLASS_OK.test(p)) ? parts.join(' ') : null;
}

export function parseHighlighted(html: string): TokenLine[] {
  const lines: TokenLine[] = [[]];
  const stack: string[] = [];
  const emit = (text: string) => {
    if (!text) return;
    const cls = stack.length ? (stack[stack.length - 1] ?? '') : '';
    const parts = text.split('\n');
    parts.forEach((part, i) => {
      if (i > 0) lines.push([]);
      if (!part) return;
      const line = lines[lines.length - 1]!;
      const last = line[line.length - 1];
      if (last && last.cls === cls) last.text += part;
      else line.push({ text: part, cls });
    });
  };

  let i = 0;
  let literal = '';
  const flush = () => {
    if (literal) emit(decode(literal));
    literal = '';
  };
  while (i < html.length) {
    const ch = html[i];
    if (ch === '<') {
      const rest = html.slice(i);
      const open = OPEN.exec(rest);
      const cls = open ? validClasses(open[1] ?? '') : null;
      if (open && cls) {
        flush();
        stack.push(cls);
        i += open[0].length;
        continue;
      }
      if (rest.startsWith('</span>') && stack.length > 0) {
        flush();
        stack.pop();
        i += '</span>'.length;
        continue;
      }
      // Any other tag-like text is shown as it is: literal text, not decoded or interpreted.
      flush();
      emit('<');
      i += 1;
      continue;
    }
    literal += ch;
    i += 1;
  }
  flush();
  return lines;
}

export const plainLine = (code: string): TokenLine => (code ? [{ text: code, cls: '' }] : []);
