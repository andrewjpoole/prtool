export interface KeyLike {
  key: string;
  ctrlKey: boolean;
  metaKey: boolean;
  altKey: boolean;
  target: unknown;
}

interface ElementLike {
  tagName?: string;
  isContentEditable?: boolean;
}

/** Focus is somewhere text is typed: shortcuts must not fire. */
export function isTypingTarget(target: unknown): boolean {
  if (!target || typeof target !== 'object') return false;
  const el = target as ElementLike;
  const tag = (el.tagName ?? '').toUpperCase();
  return tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || el.isContentEditable === true;
}

/** Interactive elements handle Enter themselves. */
export function isActivatable(target: unknown): boolean {
  if (!target || typeof target !== 'object') return false;
  const tag = ((target as ElementLike).tagName ?? '').toUpperCase();
  return tag === 'BUTTON' || tag === 'A' || tag === 'SUMMARY';
}

export type Command =
  | 'next'
  | 'prev'
  | 'review'
  | 'toggle'
  | 'hide'
  | 'view-story'
  | 'view-files'
  | 'view-cat'
  | 'rail'
  | 'edit'
  | 'help'
  | 'close';

export function commandFor(e: KeyLike): Command | null {
  if (e.ctrlKey || e.metaKey || e.altKey) return null;
  if (isTypingTarget(e.target)) return null;
  switch (e.key) {
    case 'j':
      return 'next';
    case 'k':
      return 'prev';
    case 'r':
      return 'review';
    case 'o':
      return 'toggle';
    case 'Enter':
      return isActivatable(e.target) ? null : 'toggle';
    case 'h':
      return 'hide';
    case 'b':
      return 'rail';
    case 'e':
      return 'edit';
    case '1':
      return 'view-story';
    case '2':
      return 'view-files';
    case '3':
      return 'view-cat';
    case '?':
      return 'help';
    case 'Escape':
      return 'close';
    default:
      return null;
  }
}
