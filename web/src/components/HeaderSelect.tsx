import { HEADER_MODES, HEADER_NAMES, type HeaderMode } from '../lib/prefs';

/** Chooses how the rabbit-hole header looks (kept in this browser). */
export function HeaderSelect({ value, onChange }: { value: HeaderMode; onChange: (v: HeaderMode) => void }) {
  return (
    <label className="hl-select">
      Header{' '}
      <select value={value} onChange={(e) => onChange(HEADER_MODES.find((x) => x === e.target.value) ?? value)}>
        {HEADER_MODES.map((x) => (
          <option key={x} value={x}>
            {HEADER_NAMES[x]}
          </option>
        ))}
      </select>
    </label>
  );
}
