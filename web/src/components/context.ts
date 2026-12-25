import { createContext, useContext } from 'react';
import type { Scope } from '../lib/types';

export interface Actions {
  mark: (scope: Scope, key: string, to: boolean) => void;
  toggleExpand: (changeId: string, unitId: string) => void;
  focusIn: (cardKey: string) => void;
  scrollTo: (id: string) => void;
  /** A draft is pending: marking is off. */
  locked: boolean;
}

export const ActionsContext = createContext<Actions | null>(null);

export function useActions(): Actions {
  const a = useContext(ActionsContext);
  if (!a) throw new Error('ActionsContext missing');
  return a;
}
