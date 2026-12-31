import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { filePath, storyPath, type FileTarget } from '../lib/route';
import { takeJumpNote } from '../lib/jumpNote';
import { shortSha } from '../lib/trail';
import type { StoryRef } from '../lib/types';
import type { FileData } from '../lib/api';
import type { CodeFile } from '../lib/ranges';
import { CodeSnippet } from './CodeSnippet';
import { RangesCount } from './Ranges';
import { FileBadge } from './Markers';
import type { HlStyle } from '../lib/prefs';
import { HighlightSelect } from './HighlightSelect';
import { Link } from './Link';

interface Props {
  storyRef: StoryRef;
  target: FileTarget;
  /** Inside a rabbit-hole stop: no page heading or back link. */
  embedded?: boolean;
  /** The highlight style picker, shown on the standalone view when a range is marked. */
  hl?: { value: HlStyle; onChange: (v: HlStyle) => void };
  /** Told which file (the server's key for it) is on screen once it has loaded, and null while it has not. */
  onFile?: (f: CodeFile | null) => void;
}

/** The standard file view: the whole file (any file the snapshot has), scrolled to the highlighted range if there is one. */
export function FilePage({ storyRef, target, embedded = false, hl, onFile }: Props) {
  const [arrivalNote] = useState(() => (embedded ? null : takeJumpNote()));
  const headingRef = useRef<HTMLHeadingElement>(null);
  const key = filePath(storyRef, target);
  useEffect(() => {
    if (!embedded) headingRef.current?.focus({ preventScroll: true });
  }, [key, embedded]);
  const [loaded, setLoaded] = useState<FileData | null>(null);
  const onLoaded = useCallback((f: FileData) => setLoaded(f), []);
  useEffect(() => setLoaded(null), [key]);
  const rangeFile = useMemo<CodeFile | null>(() => (loaded && (loaded.side === 'head' || loaded.side === 'base') ? { path: loaded.path, side: loaded.side, repo: loaded.repo, sha: loaded.sha } : null), [loaded]);
  useEffect(() => {
    onFile?.(rangeFile);
    return () => onFile?.(null);
  }, [rangeFile, onFile]);
  const highlight = useMemo(() => (target.from !== undefined ? { from: target.from, to: target.to ?? target.from } : null), [target.from, target.to]);
  const metaRest = (
    <>
      {highlight && <span className="rng">{highlight.from === highlight.to ? `L${highlight.from}` : `L${highlight.from}-${highlight.to}`}</span>}
      {target.side === 'base' && <span className="badge">before the change</span>}
      <FileBadge path={target.path} repo={target.repo ?? null} />
      <RangesCount file={rangeFile} total={loaded?.totalLines ?? 0} />
      {target.repo && target.sha && (
        <span className="badge" title={`${target.repo} at ${target.sha}`}>
          {target.repo.split('/')[1]}@{shortSha(target.sha)}
        </span>
      )}
    </>
  );
  const meta = (
    <>
      <code className="path">{target.path}</code>
      {metaRest}
    </>
  );
  return (
    <section className={`file-page${embedded ? ' embedded' : ''}`} aria-labelledby={embedded ? undefined : 'file-h'} aria-label={embedded ? `File ${target.path}` : undefined}>
      {!embedded && (
        <>
          <p>
            <Link to={storyPath(storyRef)}>← Back to the story</Link>
          </p>
          <h2 id="file-h" ref={headingRef} tabIndex={-1}>
            <code className="path">{target.path}</code>
          </h2>
        </>
      )}
      {arrivalNote && (
        <p className="notice jump-note" role="status">
          {arrivalNote}
        </p>
      )}
      <p className="stop-meta">
        {embedded ? meta : metaRest}
        {!embedded && highlight && hl && <HighlightSelect value={hl.value} onChange={hl.onChange} />}
      </p>
      <CodeSnippet storyRef={storyRef} target={target} highlight={highlight} scrollToHighlight onLoaded={onLoaded} />
    </section>
  );
}
