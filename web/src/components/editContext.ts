import { createContext, useContext } from 'react';

export type DialogSpec =
  | { kind: 'rename'; groupId: string }
  | { kind: 'merge'; groupId: string }
  | { kind: 'delete'; groupId: string }
  | { kind: 'move' }
  | { kind: 'newGroup'; parentId?: string }
  | { kind: 'split' }
  | { kind: 'change'; changeId: string };

export interface EditActions {
  toggleSelect: (changeId: string) => void;
  reclassifyOne: (changeId: string, cls: string) => void;
  openDialog: (d: DialogSpec) => void;
  moveGroup: (groupId: string, dir: -1 | 1) => void;
}

export const EditContext = createContext<EditActions | null>(null);

export function useEdit(): EditActions {
  const a = useContext(EditContext);
  if (!a) throw new Error('EditContext missing');
  return a;
}
