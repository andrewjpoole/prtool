import { createContext, useContext } from 'react';
import type { CodeFile } from '../lib/ranges';
import type { Scope } from '../lib/types';

export interface Actions {
  mark: (scope: Scope, key: string, to: boolean) => void;
  toggleExpand: (changeId: string, unitId: string) => void;
  focusIn: (cardKey: string) => void;
  scrollTo: (id: string) => void;
}

export const ActionsContext = createContext<Actions | null>(null);

export function useActions(): Actions {
  const a = useContext(ActionsContext);
  if (!a) throw new Error('ActionsContext missing');
  return a;
}

/** Lines of one diff unit to mark (a rabbit-hole stop inside a hunk). */
export interface LineHighlight {
  unitId: string;
  side: 'head' | 'base';
  from: number;
  to: number;
}

export const HighlightContext = createContext<LineHighlight | null>(null);

/** The current stop's note as an inline banner above the first marked line (the "inline" header mode). */
export interface StopBannerInfo {
  /** The diff unit it belongs to, or null for a whole-file view. */
  unitId: string | null;
  label: string;
  note: string;
  open: boolean;
  toggle: () => void;
  /** The code could not be shown (not fetched, error): the note goes back under the header. */
  unavailable: () => void;
  /** The lines the stop points at, for the one-click "Mark this range reviewed". */
  range: { file: CodeFile; from: number; to: number } | null;
}

export const BannerContext = createContext<StopBannerInfo | null>(null);

/** What a diff card needs to show more of its file: all the units (for the room between hunks), the story, and a jump asking for lines. */
export interface ExpandInfo {
  units: readonly import('../lib/types').Unit[];
  storyRef: import('../lib/types').StoryRef;
  /** A bookmark jump into unchanged lines: the card of this hunk reveals them. Each request is a new object. */
  reveal: import('../lib/expand').Reveal | null;
}

export const ExpandContext = createContext<ExpandInfo | null>(null);
