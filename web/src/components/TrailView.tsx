import { useEffect, useMemo, useRef, useState, type CSSProperties } from 'react';
import { navigate } from '../lib/nav';
import type { Model } from '../lib/model';
import { filePath, trailPath } from '../lib/route';
import { anchorWindow, breadcrumb, depthOf, effectiveAnchor, fileTargetOf, findUnitForAnchor, rangeLabel, seenCount, shortSha, stepKind, stepLabel, upTarget } from '../lib/trail';
import type { StoryAnchor, StoryComment, StoryPayload, StoryRef, Tour } from '../lib/types';
import { CodeSnippet } from './CodeSnippet';
import { Link } from './Link';
import { Markdown } from './Markdown';

export interface TrailActions {
  /** Go to where the trail started (its origin, else its group, else the top of the story). */
  backToStart: (tour: Tour) => void;
  showInDiff: (anchor: StoryAnchor) => void;
  showGroup: (groupId: string) => void;
}

interface Props {
  story: StoryPayload;
  storyRef: StoryRef;
  model: Model;
  tour: Tour;
  step: number;
  seen: ReadonlySet<number>;
  onSeen: (index: number, to: boolean) => void;
  actions: TrailActions;
}

/** A message for a route that names no trail or no stop, inside the app frame (the tree stays usable). */
export function TrailMissing({ storyRef, what, tour }: { storyRef: StoryRef; what: 'tour' | 'step'; tour?: Tour }) {
  const headingRef = useRef<HTMLHeadingElement>(null);
  useEffect(() => headingRef.current?.focus({ preventScroll: true }), []);
  return (
    <div role="alert" className="notice notice-error trail-missing">
      <h2 ref={headingRef} tabIndex={-1}>{what === 'tour' ? 'Rabbit hole not found' : 'No such stop'}</h2>
      <p>{what === 'tour' ? 'This story has no rabbit hole with that id.' : `That stop is not in “${tour?.title ?? ''}”.`}</p>
      <p>
        {tour && <><Link to={trailPath(storyRef, tour.id, 0)}>Go to the first stop</Link> · </>}
        <Link to={`/s/${storyRef.owner}/${storyRef.repo}/${storyRef.number}/${storyRef.file}`}>Back to the story</Link>
      </p>
    </div>
  );
}

export function TrailView({ story, storyRef, model, tour, step, seen, onSeen, actions }: Props) {
  const steps = tour.steps;
  const current = steps[step];
  const comments = useMemo(() => new Map<string, StoryComment>((story.comments ?? []).map((c) => [c.id, c])), [story.comments]);
  const headingRef = useRef<HTMLHeadingElement>(null);
  const [whole, setWhole] = useState(false);

  // After a move, the stop's heading takes focus (and the page is already at the top), so a screen reader starts at the new stop.
  useEffect(() => {
    setWhole(false);
    headingRef.current?.focus({ preventScroll: true });
  }, [tour.id, step]);

  if (!current) return <TrailMissing storyRef={storyRef} what="step" tour={tour} />;

  const go = (i: number) => navigate(trailPath(storyRef, tour.id, i));
  const up = upTarget(steps, step);
  const chain = breadcrumb(steps, step);
  const last = step === steps.length - 1;
  const isSeen = seen.has(step);
  const anchor = effectiveAnchor(current, comments);
  const comment = current.commentId !== undefined ? comments.get(current.commentId) : undefined;
  const group = current.groupId !== undefined ? model.groupById.get(current.groupId) : undefined;
  const kind = stepKind(current);
  const target = anchor ? fileTargetOf(anchor) : null;
  const win = anchor ? anchorWindow(anchor.startLine, anchor.endLine) : null;
  const highlight = win && win.hlFrom !== null && win.hlTo !== null ? { from: win.hlFrom, to: win.hlTo } : null;
  const unit = anchor ? findUnitForAnchor(model.units, anchor) : null;
  const groupTitles = new Map(story.groups.map((g) => [g.id, g]));
  const label = (i: number) => stepLabel(steps[i] ?? {}, comments, groupTitles);

  return (
    <section className="trail" aria-labelledby="trail-h">
      <header className="trail-head">
        <h2 id="trail-h">{tour.title}</h2>
        {tour.summary && <Markdown source={tour.summary} className="why" />}
        <div className="trail-nav" role="group" aria-label="Move through the rabbit hole">
          <button type="button" onClick={() => actions.backToStart(tour)}>
            Back to start
          </button>
          <button type="button" disabled={up === null} onClick={() => up !== null && go(up)}>
            Up
          </button>
          <button type="button" disabled={step === 0} onClick={() => go(step - 1)}>
            Previous stop
          </button>
          <button type="button" disabled={last} onClick={() => go(step + 1)}>
            Next stop
          </button>
          <span className="n trail-count" role="status" aria-live="polite">
            Stop {step + 1} of {steps.length} · {seenCount(seen, steps.length)}/{steps.length} seen
          </span>
        </div>
        <nav className="crumbs" aria-label="Path from the start of this rabbit hole to this stop">
          <ol>
            {chain.map((i) => (
              <li key={i}>
                {i === step ? (
                  <span aria-current="step">{label(i)}</span>
                ) : (
                  <Link to={trailPath(storyRef, tour.id, i)}>{label(i)}</Link>
                )}
              </li>
            ))}
          </ol>
        </nav>
      </header>

      <div className="trail-body">
        <nav className="stops" aria-label="Stops">
          <ol>
            {steps.map((s, i) => (
              <li key={i} className={`stop-item${i === step ? ' current' : ''}${seen.has(i) ? ' seen' : ''}`} style={{ '--depth': depthOf(s) } as CSSProperties}>
                <Link to={trailPath(storyRef, tour.id, i)} className="stop-link" aria-current={i === step ? 'step' : undefined}>
                  <span className="stop-no">{i + 1}.</span> <span className="stop-text">{label(i)}</span>
                  {seen.has(i) && <span className="stop-seen"> <span aria-hidden="true">✓</span><span className="sr-only"> (seen)</span></span>}
                </Link>
              </li>
            ))}
          </ol>
        </nav>

        <article className="stop" aria-labelledby="stop-h">
          <h3 id="stop-h" ref={headingRef} tabIndex={-1}>
            Stop {step + 1}: {label(step)}
          </h3>
          {anchor && (
            <p className="stop-meta">
              <code className="path">{anchor.path}</code>
              {rangeLabel(anchor) && <span className="rng"> {rangeLabel(anchor)}</span>}
              {anchor.side === 'base' && !anchor.source && <span className="badge">before the change</span>}
              {anchor.source && (
                <span className="badge" title={`${anchor.source.owner}/${anchor.source.repo} at ${anchor.source.sha}`}>
                  {anchor.source.repo}@{shortSha(anchor.source.sha)}
                </span>
              )}
              {depthOf(current) > 0 && <span className="badge">depth {depthOf(current)}</span>}
            </p>
          )}
          {current.note && <Markdown source={current.note} className="note" />}
          {kind === 'comment' &&
            (comment?.bodyMarkdown ? (
              <blockquote className="stop-comment">
                <p className="muted">Comment {comment.id}{comment.author?.name ? ` by ${comment.author.name}` : ''}</p>
                <Markdown source={comment.bodyMarkdown} />
              </blockquote>
            ) : (
              <p className="muted">Comment {current.commentId} (its text is not in this view).</p>
            ))}
          {kind === 'group' && (
            <p>
              Group: {group ? group.group.title : current.groupId}{' '}
              {group && (
                <button type="button" onClick={() => actions.showGroup(current.groupId ?? '')}>
                  Open group in the story
                </button>
              )}
            </p>
          )}
          {anchor && target && win && (
            <>
              <CodeSnippet storyRef={storyRef} target={target} window={whole ? null : { from: win.from, to: win.to }} highlight={highlight} />
              <p className="stop-tools">
                <button type="button" className="toggle-btn" aria-pressed={whole} onClick={() => setWhole((w) => !w)}>
                  Show whole file
                </button>{' '}
                <Link to={filePath(storyRef, { ...target, ...(highlight ? highlight : {}) })}>Open file view</Link>
                {unit && (
                  <>
                    {' · '}
                    <button type="button" className="linkish" onClick={() => actions.showInDiff(anchor)}>
                      Show in the diff
                    </button>
                  </>
                )}
              </p>
            </>
          )}
          <div className="stop-actions">
            <button type="button" className="toggle-btn" aria-pressed={isSeen} onClick={() => onSeen(step, !isSeen)}>
              {isSeen && <span aria-hidden="true">✓ </span>}
              Seen
            </button>
            <button
              type="button"
              onClick={() => {
                onSeen(step, true);
                if (!last) go(step + 1);
              }}
            >
              {last ? 'Mark stop seen' : 'Mark stop seen and go next'}
            </button>
          </div>
        </article>
      </div>
    </section>
  );
}
