import { createContext, useContext, useLayoutEffect, useMemo, useRef, useState } from 'react';
import type { StoryRef } from '../lib/types';
import { CodeSnippet } from './CodeSnippet';

/** The whole file of a changed file, shown inside its own card (a bookmark jump to lines outside every hunk). */
export interface InlineFileInfo {
  unitId: string;
  path: string;
  side: 'head' | 'base';
  repo: string | null;
  sha: string | null;
  from: number;
  to: number;
  storyRef: StoryRef;
  close: () => void;
}

export const InlineFileContext = createContext<InlineFileInfo | null>(null);

export function InlineFile({ unitId }: { unitId: string }) {
  const info = useContext(InlineFileContext);
  const probe = useRef<HTMLSpanElement>(null);
  // A hunk can sit in several cards (other groups, other views): the whole file opens in the first one only.
  const [first, setFirst] = useState(false);
  const wanted = !!info && info.unitId === unitId;
  // Stable identity: the snippet scrolls to its highlight again whenever this object changes.
  const from = info?.from ?? 0;
  const to = info?.to ?? 0;
  const highlight = useMemo(() => ({ from, to }), [from, to]);
  useLayoutEffect(() => {
    const card = probe.current?.closest('[data-card]');
    setFirst(wanted && !!card && document.querySelector(`[data-card][data-unit="${CSS.escape(unitId)}"]`) === card);
  }, [wanted, unitId]);
  if (!info || !wanted) return null;
  if (!first) return <span ref={probe} hidden />;
  const target = info.repo !== null && info.sha !== null ? { path: info.path, side: info.side, repo: info.repo, sha: info.sha } : { path: info.path, side: info.side };
  return (
    <section className="inline-file" aria-label={`Whole file ${info.path}`}>
      <p className="inline-file-head">
        <strong>Whole file</strong> <code>{info.path}</code>
        <span className="muted"> (these lines are not in a changed hunk)</span>{' '}
        <button type="button" onClick={info.close}>
          Close whole file
        </button>
      </p>
      <CodeSnippet storyRef={info.storyRef} target={target} highlight={highlight} scrollToHighlight />
    </section>
  );
}
