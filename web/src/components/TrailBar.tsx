import { useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import { navigate } from '../lib/nav';
import type { HeaderMode, HlStyle } from '../lib/prefs';
import type { CodeFile } from '../lib/ranges';
import { StopRangeButton } from './Ranges';
import { MarkersToggle } from './Markers';
import { HeaderSelect } from './HeaderSelect';
import { HighlightSelect } from './HighlightSelect';
import { trailPath, storyPath } from '../lib/route';
import { breadcrumb, depthOf, stepLabel, upTarget } from '../lib/trail';
import type { StoryComment, StoryPayload, StoryRef, Tour } from '../lib/types';
import { Link } from './Link';
import { Markdown } from './Markdown';

interface Props {
  story: StoryPayload;
  storyRef: StoryRef;
  tour: Tour;
  step: number;
  onBackToStart: () => void;
  onClose: () => void;
  hl: { value: HlStyle; onChange: (v: HlStyle) => void };
  header: { value: HeaderMode; onChange: (v: HeaderMode) => void };
  /** The stop's note: shown or hidden (remembered in this browser). */
  note: { open: boolean; toggle: () => void };
  /** Inline mode only: the note could not go into the code, so it is shown under the bar instead. */
  noteFallback: boolean;
  /** The lines this stop points at (null when there is no code to mark). */
  stopRange: { file: CodeFile; from: number; to: number } | null;
  markers: { show: boolean; onToggle: () => void };
  /** A stop inside a hunk can switch between the diff and the whole file. */
  whole: { available: boolean; on: boolean; toggle: () => void };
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
        <Link to={storyPath(storyRef)}>Back to the story</Link>
      </p>
    </div>
  );
}

/**
 * The header of a rabbit hole, sticky above the normal viewer. Its height does not depend on the stop.
 * Full: the accent band (summary always visible) with the stop's note in a block under it.
 * Slim and inline: one line; a chevron opens a dropdown with the summary (and, in slim, the note).
 */
export function TrailBar({ story, storyRef, tour, step, onBackToStart, onClose, hl, header, note, noteFallback, stopRange, markers, whole }: Props) {
  const steps = tour.steps;
  const current = steps[step];
  const ref = useRef<HTMLDivElement>(null);
  const headingRef = useRef<HTMLHeadingElement>(null);
  const comments = useMemo(() => new Map<string, StoryComment>((story.comments ?? []).map((c) => [c.id, c])), [story.comments]);
  const groups = useMemo(() => new Map(story.groups.map((g) => [g.id, g])), [story.groups]);
  const summaryRef = useRef<HTMLDivElement>(null);
  const [summaryOpen, setSummaryOpen] = useState(false);
  const [summaryLong, setSummaryLong] = useState(false);
  const [panelOpen, setPanelOpen] = useState(false);
  const mode = header.value;
  const full = mode === 'full';

  // Sticky offsets of the cards below follow the bar's real height (the dropdown floats and does not count).
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    const set = () => document.documentElement.style.setProperty('--trail-h', `${el.offsetHeight}px`);
    set();
    const ro = new ResizeObserver(set);
    ro.observe(el);
    return () => {
      ro.disconnect();
      document.documentElement.style.removeProperty('--trail-h');
    };
  }, []);

  // After a move, the stop heading takes focus so a screen reader starts at the new stop; the dropdown closes.
  useEffect(() => {
    headingRef.current?.focus({ preventScroll: true });
    setPanelOpen(false);
  }, [tour.id, step]);
  useEffect(() => setPanelOpen(false), [mode]);

  // "more" is offered only when the clamped summary is actually cut off.
  useLayoutEffect(() => {
    const el = summaryRef.current;
    if (el && !summaryOpen) setSummaryLong(el.scrollHeight > el.clientHeight + 1);
  }, [tour.summary, summaryOpen, mode]);

  if (!current) return null;
  const go = (i: number) => navigate(trailPath(storyRef, tour.id, i));
  const up = upTarget(steps, step);
  const chain = breadcrumb(steps, step);
  const last = step === steps.length - 1;
  const label = (i: number) => stepLabel(steps[i] ?? {}, comments, groups);
  const body = current.note;
  const closePanelOnEscape = (e: KeyboardEvent<HTMLElement>) => {
    if (e.key === 'Escape' && panelOpen) {
      e.stopPropagation();
      setPanelOpen(false);
    }
  };

  // The one-line bars keep to "Stop n of N" (the stop's label is in the tooltip, the list and the note's heading).
  const heading = (
    <h3 id="stop-h" ref={headingRef} tabIndex={-1} className="stop-heading" title={`Stop ${step + 1} of ${steps.length}: ${label(step)}`}>
      Stop {step + 1} of {steps.length}
      {full ? `: ${label(step)}` : ''}
    </h3>
  );
  const nav = (
    <div className="trail-nav" role="group" aria-label="Move through the rabbit hole">
      <button type="button" onClick={onBackToStart}>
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
    </div>
  );
  const closeBtn = (
    <button type="button" className="icon-btn" aria-label="Close rabbit hole" title="Close rabbit hole" onClick={onClose}>
      <span aria-hidden="true">✕</span>
    </button>
  );
  const settings = (
    <>
      {stopRange && <StopRangeButton file={stopRange.file} from={stopRange.from} to={stopRange.to} />}
      {whole.available && (
        <button type="button" className="toggle-btn" aria-pressed={whole.on} onClick={whole.toggle}>
          View whole file
        </button>
      )}
      <HighlightSelect value={hl.value} onChange={hl.onChange} />
      <HeaderSelect value={header.value} onChange={header.onChange} />
      <MarkersToggle show={markers.show} onToggle={markers.onToggle} name="Markers" />
    </>
  );
  const noteLabel = `Note for stop ${step + 1}: ${label(step)}`;
  const stopsList = (
    <nav className="stops" aria-label="Stops">
      <ol>
        {steps.map((s, i) => (
          <li key={i} className={`stop-item${i === step ? ' current' : ''}`} style={{ '--depth': depthOf(s) } as CSSProperties}>
            <Link to={trailPath(storyRef, tour.id, i)} className="stop-link" aria-current={i === step ? 'step' : undefined}>
              <span className="stop-no">{i + 1}.</span> <span className="stop-text">{label(i)}</span>
            </Link>
          </li>
        ))}
      </ol>
    </nav>
  );
  const noteBlock = (
    <div className="trail-notebox-body">
      <div id="trail-note" className="trail-note" tabIndex={0} aria-label={`Note for stop ${step + 1}`}>
        {body ? <Markdown source={body} /> : <p className="muted">No note for this stop.</p>}
      </div>
    </div>
  );

  if (!full) {
    return (
      <>
        <div ref={ref} className={`trail-sticky mode-${mode}`} onKeyDown={closePanelOnEscape}>
          <section className="trail-bar trail-slim" aria-label={`Rabbit hole: ${tour.title}`}>
            <div className="trail-row slim-row">
              <h2 id="trail-h" className="trail-title" title={tour.title}>
                {tour.title}
              </h2>
              {heading}
              <span className="spacer" />
              {nav}
              <button
                type="button"
                className="chevron"
                aria-expanded={panelOpen}
                aria-controls="trail-panel"
                aria-label="Rabbit hole details"
                title="Summary and settings"
                onClick={() => setPanelOpen((o) => !o)}
              >
                <span aria-hidden="true">Details {panelOpen ? '▴' : '▾'}</span>
              </button>
              {closeBtn}
            </div>
            {panelOpen && (
              <div id="trail-panel" className="trail-panel" role="region" aria-label="Rabbit hole details">
                {tour.summary && (
                  <div id="trail-summary" className="trail-summary open" aria-label="About this rabbit hole">
                    <Markdown source={tour.summary} />
                  </div>
                )}
                {mode === 'slim' && (
                  <div className="panel-note">
                    <h4 className="panel-h">{noteLabel}</h4>
                    {noteBlock}
                  </div>
                )}
                <details className="panel-stops">
                  <summary>Stops</summary>
                  {stopsList}
                </details>
                <div className="panel-settings">{settings}</div>
              </div>
            )}
          </section>
        </div>
        {mode === 'inline' && noteFallback && (
          <div className="trail-notebox static">
            <div className="trail-note-row">
              <button type="button" className="linkish" aria-expanded={note.open} aria-controls="trail-note" onClick={note.toggle}>
                {note.open ? 'Hide note' : 'Show note'}
              </button>
              <span className="trail-note-label">{noteLabel}</span>
            </div>
            {note.open && noteBlock}
          </div>
        )}
      </>
    );
  }

  return (
    <div ref={ref} className="trail-sticky mode-full">
      <section className="trail-bar" aria-label={`Rabbit hole: ${tour.title}`}>
        <div className="trail-row">
          <h2 id="trail-h" className="trail-title" title={tour.title}>
            {tour.title}
          </h2>
          <details className="stops-menu" key={step}>
            <summary>Stops</summary>
            {stopsList}
          </details>
          <span className="spacer" />
          {closeBtn}
        </div>
        {tour.summary && (
          <div className="trail-summary-wrap">
            <div ref={summaryRef} id="trail-summary" className={`trail-summary${summaryOpen ? ' open' : ''}`} aria-label="About this rabbit hole" tabIndex={summaryOpen ? 0 : undefined}>
              <Markdown source={tour.summary} />
            </div>
            {(summaryLong || summaryOpen) && (
              <button type="button" className="linkish" aria-expanded={summaryOpen} aria-controls="trail-summary" onClick={() => setSummaryOpen((o) => !o)}>
                {summaryOpen ? 'less' : 'more'}
              </button>
            )}
          </div>
        )}
        <div className="trail-row">
          {heading}
          <span className="spacer" />
          {nav}
        </div>
        <nav className="crumbs" aria-label="Path from the start of this rabbit hole to this stop">
          <ol>
            {chain.map((i) => (
              <li key={i}>{i === step ? <span aria-current="step">{label(i)}</span> : <Link to={trailPath(storyRef, tour.id, i)}>{label(i)}</Link>}</li>
            ))}
          </ol>
        </nav>
      </section>
      <div className="trail-notebox">
        <div className="trail-note-row">
          <button type="button" className="linkish" aria-expanded={note.open} aria-controls="trail-note" onClick={note.toggle}>
            {note.open ? 'Hide note' : 'Show note'}
          </button>
          <span className="trail-note-label">{noteLabel}</span>
          <span className="spacer" />
          {settings}
        </div>
        {note.open && noteBlock}
      </div>
    </div>
  );
}
