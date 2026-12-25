import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { useEdit } from './editContext';

/** A "⋯" popover menu for one group. Escape closes it and returns focus to the button. */
export function GroupMenu({ groupId, title }: { groupId: string; title: string }) {
  const edit = useEdit();
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    menu.current?.querySelector<HTMLElement>('[role="menuitem"]')?.focus();
    const onDown = (e: PointerEvent) => {
      if (!menu.current?.contains(e.target as Node) && !button.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('pointerdown', onDown);
    return () => document.removeEventListener('pointerdown', onDown);
  }, [open]);

  const close = (focusButton: boolean) => {
    setOpen(false);
    if (focusButton) button.current?.focus();
  };
  const choose = (fn: () => void) => () => {
    close(true);
    fn();
  };
  const onKeyDown = (e: KeyboardEvent) => {
    const items = [...(menu.current?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? [])];
    const at = items.indexOf(document.activeElement as HTMLElement);
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
      close(true);
    } else if (e.key === 'ArrowDown') {
      e.preventDefault();
      items[(at + 1) % items.length]?.focus();
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      items[(at - 1 + items.length) % items.length]?.focus();
    }
  };

  return (
    <span className="menu-wrap" onKeyDown={onKeyDown}>
      <button
        ref={button}
        type="button"
        className="icon-btn"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-label={`Group actions for ${title}`}
        onClick={() => setOpen((o) => !o)}
      >
        ⋯
      </button>
      {open && (
        <div ref={menu} role="menu" aria-label={`Actions for ${title}`} className="menu">
          <button type="button" role="menuitem" onClick={choose(() => edit.openDialog({ kind: 'rename', groupId }))}>
            Rename…
          </button>
          <button type="button" role="menuitem" onClick={choose(() => edit.moveGroup(groupId, -1))}>
            Move up
          </button>
          <button type="button" role="menuitem" onClick={choose(() => edit.moveGroup(groupId, 1))}>
            Move down
          </button>
          <button type="button" role="menuitem" onClick={choose(() => edit.openDialog({ kind: 'merge', groupId }))}>
            Merge into…
          </button>
          <button type="button" role="menuitem" onClick={choose(() => edit.openDialog({ kind: 'delete', groupId }))}>
            Delete…
          </button>
          <button type="button" role="menuitem" onClick={choose(() => edit.openDialog({ kind: 'newGroup', parentId: groupId }))}>
            Add child group…
          </button>
        </div>
      )}
    </span>
  );
}
