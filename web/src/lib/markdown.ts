/**
 * A small, safe Markdown subset (port of MarkdownLite.cs) that produces a data tree, never HTML. The renderer
 * turns it into React elements, so raw HTML in the input is plain text and cannot become an element.
 * Supported: ATX headings (shown two levels smaller, max h6), paragraphs, bullet/numbered lists, block quotes,
 * fenced code, rules, and inline code, bold, italic and https links.
 */

export type Inline =
  | { t: 'text'; text: string }
  | { t: 'br' }
  | { t: 'code'; text: string }
  | { t: 'strong'; children: Inline[] }
  | { t: 'em'; children: Inline[] }
  | { t: 'link'; href: string; children: Inline[] };

export type Block =
  | { t: 'p'; children: Inline[] }
  | { t: 'h'; level: number; children: Inline[] }
  | { t: 'list'; ordered: boolean; items: Inline[][] }
  | { t: 'quote'; children: Inline[] }
  | { t: 'code'; text: string }
  | { t: 'hr' };

const HEADING = /^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$/;
const RULE = /^\s{0,3}([-*_])(\s*\1){2,}\s*$/;
const LIST = /^(\s{0,3})([-*+]|\d{1,9}[.)])\s+(.*)$/;

// code | link | bold | italic. Alternatives are tried left to right at each position.
const INLINE = /`([^`\n]+)`|\[([^\]\n]+)\]\((https:\/\/[^\s()"'<>`]+)\)|\*\*(?=\S)(.+?)(?<=\S)\*\*|(?<![\w*])\*(?=\S)([^*\n]+?)(?<=\S)\*(?!\w)/g;

function plain(text: string): Inline[] {
  const out: Inline[] = [];
  text.split('\n').forEach((part, i) => {
    if (i > 0) out.push({ t: 'br' });
    if (part) out.push({ t: 'text', text: part });
  });
  return out;
}

/** An https URL that parses and has a host; anything else is not made a link. */
export function safeHref(href: string): string | null {
  if (!href.startsWith('https://')) return null;
  try {
    const u = new URL(href);
    return u.protocol === 'https:' && u.hostname ? u.href : null;
  } catch {
    return null;
  }
}

export function parseInline(text: string): Inline[] {
  const out: Inline[] = [];
  let last = 0;
  for (const m of text.matchAll(INLINE)) {
    const at = m.index ?? 0;
    if (at > last) out.push(...plain(text.slice(last, at)));
    last = at + m[0].length;
    if (m[1] !== undefined) {
      out.push({ t: 'code', text: m[1] });
    } else if (m[2] !== undefined && m[3] !== undefined) {
      const href = safeHref(m[3]);
      if (href) out.push({ t: 'link', href, children: parseInline(m[2]) });
      else out.push(...plain(m[0]));
    } else if (m[4] !== undefined) {
      out.push({ t: 'strong', children: parseInline(m[4]) });
    } else if (m[5] !== undefined) {
      out.push({ t: 'em', children: parseInline(m[5]) });
    }
  }
  if (last < text.length) out.push(...plain(text.slice(last)));
  return out;
}

export function parseMarkdown(markdown: string | null | undefined): Block[] {
  if (!markdown || !markdown.trim()) return [];
  const lines = markdown.replace(/\r\n?/g, '\n').split('\n');
  const blocks: Block[] = [];
  let paragraph: string[] = [];
  let list: { ordered: boolean; items: Inline[][] } | null = null;
  let quote: string[] | null = null;

  const flush = () => {
    if (paragraph.length) blocks.push({ t: 'p', children: parseInline(paragraph.join('\n')) });
    paragraph = [];
  };
  const closeList = () => {
    if (list) blocks.push({ t: 'list', ordered: list.ordered, items: list.items });
    list = null;
  };
  const closeQuote = () => {
    if (quote) blocks.push({ t: 'quote', children: parseInline(quote.join('\n')) });
    quote = null;
  };
  const closeAll = () => {
    flush();
    closeList();
    closeQuote();
  };

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i] ?? '';
    const trimmed = line.trimStart();

    if (trimmed.startsWith('```') || trimmed.startsWith('~~~')) {
      closeAll();
      const fence = trimmed.slice(0, 3);
      const code: string[] = [];
      for (i++; i < lines.length && !(lines[i] ?? '').trimStart().startsWith(fence); i++) code.push(lines[i] ?? '');
      blocks.push({ t: 'code', text: code.map((l) => l + '\n').join('') });
      continue;
    }
    if (!line.trim()) {
      closeAll();
      continue;
    }
    const heading = HEADING.exec(line);
    if (heading) {
      closeAll();
      blocks.push({ t: 'h', level: Math.min((heading[1] ?? '#').length + 2, 6), children: parseInline(heading[2] ?? '') });
      continue;
    }
    if (RULE.test(line)) {
      closeAll();
      blocks.push({ t: 'hr' });
      continue;
    }
    const item = LIST.exec(line);
    if (item) {
      flush();
      closeQuote();
      const ordered = /\d/.test((item[2] ?? '')[0] ?? '');
      if (list && list.ordered !== ordered) closeList();
      list ??= { ordered, items: [] };
      list.items.push(parseInline(item[3] ?? ''));
      continue;
    }
    if (trimmed.startsWith('>')) {
      flush();
      closeList();
      quote ??= [];
      quote.push(trimmed.replace(/^>+\s*/, ''));
      continue;
    }
    closeList();
    closeQuote();
    paragraph.push(line.trim());
  }
  closeAll();
  return blocks;
}
