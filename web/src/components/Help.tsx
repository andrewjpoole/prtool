import { useEffect, useRef } from 'react';

const KEYS: [string, string][] = [
  ['j / k', 'Next / previous card'],
  ['r', 'Toggle reviewed on the focused card, then move to the next unreviewed one'],
  ['Enter / o', 'Expand or collapse the focused card'],
  ['h', 'Hide or show reviewed cards'],
  ['b', 'Hide or show the tree panel'],
  ['e', 'Turn group editing on or off'],
  ['1 / 2 / 3', 'Story / Files / Category view'],
  ['?', 'Show or hide this help'],
  ['Esc', 'Close this help'],
];

export function Help({ onClose }: { onClose: () => void }) {
  const close = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null;
    close.current?.focus();
    return () => previous?.focus?.({ preventScroll: true });
  }, []);
  return (
    <div className="overlay" onClick={onClose}>
      <div role="dialog" aria-modal="true" aria-labelledby="help-title" className="dialog" onClick={(e) => e.stopPropagation()}>
        <div className="dialog-head">
          <h2 id="help-title">Keyboard shortcuts</h2>
          <button type="button" ref={close} onClick={onClose}>
            Close
          </button>
        </div>
        <dl className="keys">
          {KEYS.map(([k, d]) => (
            <div key={k}>
              <dt>
                <kbd>{k}</kbd>
              </dt>
              <dd>{d}</dd>
            </div>
          ))}
        </dl>
        <p className="muted">Shortcuts are off while you type in a field.</p>
      </div>
    </div>
  );
}
