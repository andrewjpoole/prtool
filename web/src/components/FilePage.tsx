import { useEffect, useMemo, useRef } from 'react';
import { filePath, storyPath, type FileTarget } from '../lib/route';
import { shortSha } from '../lib/trail';
import type { StoryRef } from '../lib/types';
import { CodeSnippet } from './CodeSnippet';
import { Link } from './Link';

/** A whole file (any file the snapshot has), with an optional highlighted line range. */
export function FilePage({ storyRef, target }: { storyRef: StoryRef; target: FileTarget }) {
  const headingRef = useRef<HTMLHeadingElement>(null);
  const key = filePath(storyRef, target);
  useEffect(() => headingRef.current?.focus({ preventScroll: true }), [key]);
  const highlight = useMemo(() => (target.from !== undefined ? { from: target.from, to: target.to ?? target.from } : null), [target.from, target.to]);
  return (
    <section className="file-page" aria-labelledby="file-h">
      <p>
        <Link to={storyPath(storyRef)}>← Back to the story</Link>
      </p>
      <h2 id="file-h" ref={headingRef} tabIndex={-1}>
        <code className="path">{target.path}</code>
      </h2>
      <p className="stop-meta">
        {highlight && <span className="rng">lines {highlight.from === highlight.to ? highlight.from : `${highlight.from}-${highlight.to}`}</span>}
        {target.side === 'base' && <span className="badge">before the change</span>}
        {target.repo && target.sha && (
          <span className="badge" title={`${target.repo} at ${target.sha}`}>
            {target.repo.split('/')[1]}@{shortSha(target.sha)}
          </span>
        )}
      </p>
      <CodeSnippet storyRef={storyRef} target={target} window={null} highlight={highlight} scrollToHighlight />
    </section>
  );
}
