import { Fragment, memo, useMemo, type ReactNode } from 'react';
import { parseMarkdown, type Block, type Inline } from '../lib/markdown';

function inline(nodes: Inline[]): ReactNode[] {
  return nodes.map((n, i) => {
    switch (n.t) {
      case 'text':
        return <Fragment key={i}>{n.text}</Fragment>;
      case 'br':
        return <br key={i} />;
      case 'code':
        return <code key={i}>{n.text}</code>;
      case 'strong':
        return <strong key={i}>{inline(n.children)}</strong>;
      case 'em':
        return <em key={i}>{inline(n.children)}</em>;
      case 'link':
        return (
          <a key={i} href={n.href} rel="noreferrer noopener" target="_blank">
            {inline(n.children)}
          </a>
        );
    }
  });
}

function block(b: Block, i: number): ReactNode {
  switch (b.t) {
    case 'p':
      return <p key={i}>{inline(b.children)}</p>;
    case 'h': {
      const Tag = `h${b.level}` as 'h3' | 'h4' | 'h5' | 'h6';
      return <Tag key={i}>{inline(b.children)}</Tag>;
    }
    case 'list': {
      const items = b.items.map((it, j) => <li key={j}>{inline(it)}</li>);
      return b.ordered ? <ol key={i}>{items}</ol> : <ul key={i}>{items}</ul>;
    }
    case 'quote':
      return <blockquote key={i}>{inline(b.children)}</blockquote>;
    case 'code':
      return (
        <pre key={i} className="code">
          {b.text}
        </pre>
      );
    case 'hr':
      return <hr key={i} />;
  }
}

export const Markdown = memo(function Markdown({ source, className }: { source: string | null | undefined; className?: string }) {
  const blocks = useMemo(() => parseMarkdown(source), [source]);
  if (blocks.length === 0) return null;
  return <div className={className ? `md ${className}` : 'md'}>{blocks.map(block)}</div>;
});
