import { useRef, type KeyboardEvent, type PointerEvent } from 'react';
import { clampWidth, railMax, RAIL_DEFAULT, RAIL_MIN, RAIL_STEP } from '../lib/prefs';

interface Props {
  width: number;
  onChange: (width: number, commit: boolean) => void;
  onDragging: (dragging: boolean) => void;
}

/** A vertical separator on the rail's right edge: drag, arrow keys, Home/End, double-click to reset. */
export function RailResizer({ width, onChange, onDragging }: Props) {
  const drag = useRef<{ startX: number; startWidth: number } | null>(null);
  const vw = () => window.innerWidth;

  const onPointerDown = (e: PointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;
    e.currentTarget.setPointerCapture(e.pointerId);
    drag.current = { startX: e.clientX, startWidth: width };
    onDragging(true);
    e.preventDefault();
  };
  const onPointerMove = (e: PointerEvent<HTMLDivElement>) => {
    const d = drag.current;
    if (d) onChange(clampWidth(d.startWidth + e.clientX - d.startX, vw()), false);
  };
  const end = (e: PointerEvent<HTMLDivElement>) => {
    const d = drag.current;
    if (!d) return;
    drag.current = null;
    if (e.currentTarget.hasPointerCapture(e.pointerId)) e.currentTarget.releasePointerCapture(e.pointerId);
    onDragging(false);
    onChange(clampWidth(d.startWidth + e.clientX - d.startX, vw()), true);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const next =
      e.key === 'ArrowLeft' ? width - RAIL_STEP : e.key === 'ArrowRight' ? width + RAIL_STEP : e.key === 'Home' ? RAIL_MIN : e.key === 'End' ? railMax(vw()) : null;
    if (next === null) return;
    e.preventDefault();
    e.stopPropagation();
    onChange(clampWidth(next, vw()), true);
  };

  return (
    <div
      className="rail-resizer"
      role="separator"
      aria-orientation="vertical"
      aria-label="Resize tree panel"
      aria-valuenow={width}
      aria-valuemin={RAIL_MIN}
      aria-valuemax={railMax(vw())}
      tabIndex={0}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={end}
      onPointerCancel={end}
      onKeyDown={onKeyDown}
      onDoubleClick={() => onChange(clampWidth(RAIL_DEFAULT, vw()), true)}
    />
  );
}
