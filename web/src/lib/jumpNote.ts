/** A one-off note for the next whole-file page (set just before navigating to it; kept for a few seconds so a double render still sees it). */
let note: { text: string; at: number } | null = null;
export const setJumpNote = (text: string): void => {
  note = { text, at: Date.now() };
};
export function takeJumpNote(): string | null {
  const n = note && Date.now() - note.at < 5000 ? note.text : null;
  if (!n) note = null;
  return n;
}
