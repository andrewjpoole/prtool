import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';

/* One tooltip for every gutter icon (bookmark, rabbit hole, comment thread, add comment). An icon opts in with data attributes:
   data-gtip (the label), and optionally data-gtip-text (clamped), data-gtip-where and data-gtip-hint.
   One delegated listener set serves every line, so a re-render under a resting pointer, an SVG child or a huge file changes nothing. */

interface Tip {
  id: string;
  label: string;
  text: string | null;
  where: string | null;
  hint: string | null;
  top: number;
  left: number;
}

/** What a tooltip says, read from an icon's data attributes. */
export function tipProps(label: string, extra?: { text?: string | undefined; where?: string | undefined; hint?: string | undefined }): Record<string, string> {
  const p: Record<string, string> = { 'data-gtip': label };
  if (extra?.text) p['data-gtip-text'] = extra.text;
  if (extra?.where) p['data-gtip-where'] = extra.where;
  if (extra?.hint) p['data-gtip-hint'] = extra.hint;
  return p;
}

const targetOf = (n: EventTarget | null): HTMLElement | null => (n instanceof Element ? n.closest<HTMLElement>('[data-gtip]') : null);

let counter = 0;

export function GutterTips() {
  const [tip, setTip] = useState<Tip | null>(null);
  const current = useRef<HTMLElement | null>(null);
  const dismissed = useRef<HTMLElement | null>(null);
  const [id] = useState(() => `gtip-${++counter}`);

  useEffect(() => {
    const hide = () => {
      current.current?.removeAttribute('aria-describedby');
      current.current = null;
      setTip(null);
    };
    const show = (el: HTMLElement) => {
      if (current.current === el) return;
      current.current?.removeAttribute('aria-describedby');
      current.current = el;
      el.setAttribute('aria-describedby', id);
      const r = el.getBoundingClientRect();
      setTip({
        id,
        label: el.dataset['gtip'] ?? '',
        text: el.dataset['gtipText'] ?? null,
        where: el.dataset['gtipWhere'] ?? null,
        hint: el.dataset['gtipHint'] ?? null,
        top: r.top + window.scrollY,
        left: r.right + window.scrollX + 6,
      });
    };
    const over = (e: PointerEvent) => {
      const el = targetOf(e.target);
      if (!el) return;
      if (el === dismissed.current) return;
      show(el);
    };
    const out = (e: PointerEvent) => {
      const el = targetOf(e.target);
      if (!el) return;
      if (targetOf(e.relatedTarget) === el) return;
      if (dismissed.current === el) dismissed.current = null;
      if (current.current === el) hide();
    };
    const focusIn = (e: FocusEvent) => {
      const el = targetOf(e.target);
      if (el?.matches(':focus-visible')) show(el);
    };
    const focusOut = (e: FocusEvent) => {
      const el = targetOf(e.target);
      if (el && current.current === el) hide();
    };
    const key = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || !current.current) return;
      dismissed.current = current.current;
      hide();
    };
    document.addEventListener('pointerover', over);
    document.addEventListener('pointermove', over);
    document.addEventListener('pointerout', out);
    document.addEventListener('focusin', focusIn);
    document.addEventListener('focusout', focusOut);
    document.addEventListener('keydown', key, true);
    return () => {
      document.removeEventListener('pointerover', over);
      document.removeEventListener('pointermove', over);
      document.removeEventListener('pointerout', out);
      document.removeEventListener('focusin', focusIn);
      document.removeEventListener('focusout', focusOut);
      document.removeEventListener('keydown', key, true);
    };
  }, [id]);

  // The icon can leave the page (a re-render that drops it): drop the tip with it.
  useEffect(() => {
    if (!tip) return;
    const t = window.setInterval(() => {
      if (current.current && !current.current.isConnected) {
        current.current = null;
        setTip(null);
      }
    }, 500);
    return () => window.clearInterval(t);
  }, [tip]);

  if (!tip) return null;
  return createPortal(<TipBox tip={tip} />, document.body);
}

function TipBox({ tip }: { tip: Tip }) {
  const root = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    root.current?.style.setProperty('--bm-top', `${tip.top}px`);
    root.current?.style.setProperty('--bm-left', `${tip.left}px`);
  }, [tip.top, tip.left]);
  return (
    <div ref={root} id={tip.id} role="tooltip" className="bm-tip">
      <strong className="bm-tip-label">{tip.label}</strong>
      {tip.text && <span className="bm-tip-text">{tip.text}</span>}
      {tip.where && <span className="bm-tip-where">{tip.where}</span>}
      {tip.hint && <span className="bm-tip-hint">{tip.hint}</span>}
    </div>
  );
}
