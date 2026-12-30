import type { MouseEvent, ReactNode } from 'react';
import { navigate } from '../lib/nav';

/** A same-origin link handled by the history API; modified clicks still open normally. */
export function Link({ to, children, className, role, 'aria-current': ariaCurrent }: { to: string; children: ReactNode; className?: string; role?: 'menuitem'; 'aria-current'?: 'page' | 'step' | undefined }) {
  const onClick = (e: MouseEvent<HTMLAnchorElement>) => {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    navigate(to);
  };
  return (
    <a href={to} onClick={onClick} className={className} role={role} aria-current={ariaCurrent}>
      {children}
    </a>
  );
}
