import { marked, Parser, Renderer, type Token, type Tokens } from 'marked';

/** Rendering untrusted markdown: our own renderer (layer 1 of the two safety layers; layer 2 is dom.ts). */

export function esc(s: string): string {
  return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

// eslint-disable-next-line no-control-regex
const SAFE_HTTP = /^https?:\/\/[^\s<>"'`\u0000-\u001f\u007f-\u009f]+$/i;
const SAFE_LANG = /^[A-Za-z0-9_+#.-]{1,30}$/;

export function isSafeHttp(href: string): boolean {
  return href.length <= 2000 && SAFE_HTTP.test(href);
}

class SafeRenderer extends Renderer {
  // Raw HTML in markdown is data, not markup: shown as text.
  override html(token: Tokens.HTML | Tokens.Tag): string {
    return `<span class="md-rawhtml">${esc(token.text)}</span>`;
  }

  // Images are never loaded: a remote image is a tracking and exfiltration channel.
  override image(token: Tokens.Image): string {
    const alt = token.text || 'no description';
    return `<span class="md-img" role="img" aria-label="${esc(`Image not loaded: ${alt}`)}" title="${esc(`Not loaded: ${token.href}`)}">[image: ${esc(alt)}]</span>`;
  }

  override link(token: Tokens.Link): string {
    const inner = this.parser.parseInline(token.tokens);
    const href = token.href;
    if (isSafeHttp(href)) {
      return `<a href="${esc(href)}" target="_blank" rel="noopener noreferrer nofollow" title="${esc(href)}">${inner}</a>`;
    }
    return `<span class="md-link" title="${esc(`Link (not followed): ${href}`)}" data-href="${esc(href)}">${inner}</span>`;
  }

  override code(token: Tokens.Code): string {
    const lang = (token.lang ?? '').trim().split(/\s+/)[0] ?? '';
    const attr = SAFE_LANG.test(lang) ? ` data-lang="${esc(lang)}"` : '';
    return `<pre class="md-code"${attr}><code>${esc(token.text)}</code></pre>`;
  }

  override checkbox(token: Tokens.Checkbox): string {
    return `<span class="md-task" role="checkbox" aria-checked="${token.checked}" aria-disabled="true">${token.checked ? '☑' : '☐'}</span> `;
  }
}

const renderer = new SafeRenderer();
const parser = new Parser({ renderer });

export interface Cell {
  /** The cell's source text, trimmed. */
  text: string;
  /** Rendered (safe) HTML of the cell's content. */
  html: string;
  align: 'left' | 'right' | 'center' | null;
}

export interface TableModel {
  head: Cell[];
  rows: Cell[][];
}

export interface Block {
  type: string;
  /** Source text of the block (no trailing newlines). */
  text: string;
  /** The text with whitespace runs collapsed: what "the same block" means. */
  key: string;
  /** 0-based first and last line in the document. */
  from: number;
  to: number;
  html: string;
  table?: TableModel;
}

export const normalise = (s: string): string => s.replace(/\s+/g, ' ').trim();

function cellOf(c: Tokens.TableCell): Cell {
  return { text: c.text.trim(), html: parser.parseInline(c.tokens), align: c.align };
}

/** Splits markdown into top-level blocks, each with its line range and safe HTML. */
export function parseBlocks(src: string): Block[] {
  const tokens = marked.lexer(src.replace(/\r\n?/g, '\n'));
  const out: Block[] = [];
  let line = 0;
  for (const t of tokens) {
    const newlines = (t.raw.match(/\n/g) ?? []).length;
    const text = t.raw.replace(/\n+$/, '');
    const from = line;
    const to = from + (text.match(/\n/g) ?? []).length;
    line += newlines;
    if (t.type === 'space' || t.type === 'def') continue;
    const block: Block = { type: t.type, text, key: normalise(text), from, to, html: '' };
    if (t.type === 'table') {
      const tb = t as Tokens.Table;
      block.table = { head: tb.header.map(cellOf), rows: tb.rows.map((r) => r.map(cellOf)) };
    } else if (t.type === 'html') {
      block.html = `<p>${renderer.html(t as Tokens.HTML)}</p>`;
    } else {
      block.html = parser.parse([t] as Token[]);
    }
    out.push(block);
  }
  return out;
}
