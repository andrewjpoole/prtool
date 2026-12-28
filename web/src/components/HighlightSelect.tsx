import { HL_NAMES, HL_STYLES, type HlStyle } from '../lib/prefs';

/** Chooses how the marked range of a rabbit hole is drawn (kept in this browser). */
export function HighlightSelect({ value, onChange }: { value: HlStyle; onChange: (v: HlStyle) => void }) {
  return (
    <label className="hl-select">
      Highlight{' '}
      <select value={value} onChange={(e) => onChange(HL_STYLES.find((x) => x === e.target.value) ?? value)}>
        {HL_STYLES.map((x) => (
          <option key={x} value={x}>
            {HL_NAMES[x]}
          </option>
        ))}
      </select>
    </label>
  );
}
