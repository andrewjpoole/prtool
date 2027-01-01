import type { CSSProperties } from 'react';
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { describeError, postReview } from '../lib/api';
import { captureAnchor, restoreDelta, type Anchor } from '../lib/anchor';
import { commandFor, type Command } from '../lib/keys';
import { applyMark, buildModel, nextUnreviewed, progressOf, resolveScope, rollback } from '../lib/model';
import { clampWidth, initialCollapsed, KEY_COLLAPSED, KEY_HEADER, KEY_HL, KEY_MARKERS, KEY_OPEN, KEY_TRAIL_NOTE, KEY_WIDTH, KEY_WRAP, parseFlag, parseHeaderMode, parseHl, parseOpenState, readWholeStops, writeWholeStops, type HeaderMode, type HlStyle, parseWidth, readPref, serializeOpenState, writePref } from '../lib/prefs';
import { navigate } from '../lib/nav';
import { buildQuery, parseQuery, type ViewName } from '../lib/query';
import { storyPath, type Route } from '../lib/route';
import { fileTargetOf, findUnitForAnchor, stepLabel, stopTarget, type StopTarget } from '../lib/trail';
import type { Scope, StoryComment, StoryPayload, StoryRef, Tour } from '../lib/types';
import { ActionsContext, BannerContext, HighlightContext, type Actions, type LineHighlight, type StopBannerInfo } from './context';
import { BookmarksProvider } from './Bookmarks';
import { InlineFileContext, type InlineFileInfo } from './InlineFile';
import { resolveBookmark, jumpedText } from '../lib/bookmarkTarget';
import { hrefOf, parseBookmarks, type Bookmark } from '../lib/bookmarks';
import { setJumpNote } from '../lib/jumpNote';
import type { Reveal } from '../lib/expand';
import { ExpandContext, type ExpandInfo } from './context';
import { Header } from './Header';
import { GutterTips } from './GutterTips';
import { PrStats } from './PrStats';
import { CommentsProvider } from './Comments';
import { ConversationSection } from './CommentsPanel';
import { Help } from './Help';
import { RangesProvider, useRangesStore } from './Ranges';
import { changedOf, clearOps, coveredUnits, unitFiles } from '../lib/coverage';
import { MarkersContext, type MarkersInfo } from './Markers';
import { buildMarkers } from '../lib/markers';
import type { CodeFile } from '../lib/ranges';
import { RailHeader, RailStrip } from './RailControls';
import { RailResizer } from './RailResizer';
import { FilePage } from './FilePage';
import { CategoryRail, FilesRail, StoryRail } from './Rails';
import { TrailBar, TrailMissing } from './TrailBar';
import { CategoryView, FilesView, StoryView, type ViewProps } from './views';

const AUTO_EXPAND_LIMIT = 60;

function cardElements(): HTMLElement[] {
  return Array.from(document.querySelectorAll<HTMLElement>('[data-card]'));
}

const NO_TOURS: readonly Tour[] = [];

function focusElement(el: HTMLElement): void {
  el.focus({ preventScroll: true });
  el.scrollIntoView({ block: 'nearest' });
}

export function Review({ story, storyRef, route }: { story: StoryPayload; storyRef: StoryRef; route: Extract<Route, { kind: 'story' | 'trail' | 'file' }> }) {
  const model = useMemo(() => buildModel(story), [story]);
  const tours = story.tours ?? NO_TOURS;
  const total = model.units.length;

  // `explicit` is what the server holds (hunk marks). `reviewed` adds the hunks whose changed lines are all covered by marked ranges.
  const [explicit, setReviewed] = useState<ReadonlySet<string>>(() => new Set(story.reviewed));
  const reviewedRef = useRef(explicit);
  const routeKey = useMemo(() => JSON.stringify(route), [route]);
  const ranges = useRangesStore(storyRef, story.reviewedRanges, routeKey);
  const changed = useMemo(() => changedOf(model.units), [model]);
  const covered = useMemo(() => coveredUnits(model.units, changed, ranges.state.spansOf), [model, changed, ranges.state]);
  const effective = useRef<ReadonlySet<string>>(explicit);
  const coveredRef = useRef(covered);
  coveredRef.current = covered;
  const reviewed = useMemo<ReadonlySet<string>>(() => {
    const all = new Set(explicit);
    for (const id of covered) all.add(id);
    const prev = effective.current;
    // Keep the same set while nothing changed, so a selection change does not redraw every card.
    if (prev.size === all.size && [...all].every((id) => prev.has(id))) return prev;
    return all;
  }, [explicit, covered]);
  effective.current = reviewed;
  const [stale, setStale] = useState(story.stale);
  const [errors, setErrors] = useState<{ id: number; message: string }[]>([]);
  const errorId = useRef(0);

  const [{ view, hide }, setViewState] = useState(() => parseQuery(window.location.search));
  const [helpOpen, setHelpOpen] = useState(false);

  // How the marked range of a rabbit hole is drawn (this browser), and the stops switched to the whole file (this session).
  const [hlStyle, setHlStyle] = useState<HlStyle>(() => parseHl(readPref(KEY_HL)));
  const changeHl = useCallback((v: HlStyle) => {
    setHlStyle(v);
    writePref(KEY_HL, v);
  }, []);
  const [headerMode, setHeaderMode] = useState<HeaderMode>(() => parseHeaderMode(readPref(KEY_HEADER)));
  const changeHeader = useCallback((v: HeaderMode) => {
    setHeaderMode(v);
    writePref(KEY_HEADER, v);
  }, []);
  // The stop's note is shown or hidden (the header's block and the inline banner share this choice).
  const [noteOpen, setNoteOpen] = useState(() => parseFlag(readPref(KEY_TRAIL_NOTE)) ?? true);
  const toggleNote = useCallback(() => {
    setNoteOpen((o) => {
      writePref(KEY_TRAIL_NOTE, o ? '0' : '1');
      return !o;
    });
  }, []);
  // Where rabbit holes start, marked in the code (on unless the reader hides them).
  const [showMarkers, setShowMarkers] = useState(() => parseFlag(readPref(KEY_MARKERS)) ?? true);
  const toggleMarkers = useCallback(() => {
    setShowMarkers((v) => {
      writePref(KEY_MARKERS, v ? '0' : '1');
      return !v;
    });
  }, []);
  const [wholeStops, setWholeStops] = useState<ReadonlySet<string>>(readWholeStops);
  const toggleWhole = useCallback((key: string) => {
    setWholeStops((s) => {
      const next = new Set(s);
      if (!next.delete(key)) next.add(key);
      writeWholeStops(next);
      return next;
    });
  }, []);

  // Tree folders (group files, directories): explicit open/closed choices, kept in this browser like the other panel preferences.
  const [openState, setOpenState] = useState(() => parseOpenState(readPref(KEY_OPEN)));
  // The choice is written when it is made (not inside a state updater, which React may run later), so a quick reload keeps it.
  const openRef = useRef(openState);
  const railOpen = useMemo(
    () => ({
      isOpen: (key: string, dflt: boolean) => openState.get(key) ?? dflt,
      set: (key: string, open: boolean, dflt: boolean) => {
        const m = openRef.current;
        if ((m.get(key) ?? dflt) === open) return;
        const next = new Map(m).set(key, open);
        openRef.current = next;
        writePref(KEY_OPEN, serializeOpenState(next));
        setOpenState(next);
      },
    }),
    [openState],
  );


  // Back and Forward between story entries restore the view and the hide flag that entry carried.
  useEffect(() => {
    if (route.kind !== 'story') return;
    const q = parseQuery(window.location.search);
    setViewState((s) => (s.view === q.view && s.hide === q.hide ? s : q));
  }, [route]);

  // Tree panel preferences (local to this browser; never anything from the story).
  const [railCollapsed, setRailCollapsed] = useState(() => initialCollapsed(readPref(KEY_COLLAPSED), window.innerWidth));
  const [railWidth, setRailWidth] = useState(() => parseWidth(readPref(KEY_WIDTH), window.innerWidth));
  const [resizing, setResizing] = useState(false);
  const toggleRail = useCallback(() => {
    setRailCollapsed((c) => {
      writePref(KEY_COLLAPSED, c ? '0' : '1');
      return !c;
    });
  }, []);
  const changeRailWidth = useCallback((w: number, commit: boolean) => {
    setRailWidth(w);
    if (commit) writePref(KEY_WIDTH, String(w));
  }, []);
  // A shrinking window can leave the rail wider than its limit.
  useEffect(() => {
    const onResize = () => setRailWidth((w) => clampWidth(w, window.innerWidth));
    window.addEventListener('resize', onResize);
    return () => window.removeEventListener('resize', onResize);
  }, []);
  const [wrap, setWrap] = useState(() => parseFlag(readPref(KEY_WRAP)) ?? false);
  const toggleWrap = useCallback(() => {
    setWrap((w) => {
      writePref(KEY_WRAP, w ? '0' : '1');
      return !w;
    });
  }, []);
  const [focusKey, setFocusKey] = useState<string | null>(null);
  const focusIndex = useRef(0);

  // Expansion: explicit choices per change; otherwise small stories start expanded, and cards that were already reviewed on load start collapsed.
  const [overrides, setOverrides] = useState<ReadonlyMap<string, boolean>>(() => new Map());
  const initiallyReviewed = useRef(new Set(story.reviewed));
  const defaultExpanded = total <= AUTO_EXPAND_LIMIT;
  const defaultFor = useCallback((unitId: string) => defaultExpanded && !initiallyReviewed.current.has(unitId), [defaultExpanded]);
  const expandedOf = useCallback((changeId: string, unitId: string) => overrides.get(changeId) ?? defaultFor(unitId), [overrides, defaultFor]);

  const activeTour = route.kind === 'trail' ? tours.find((t) => t.id === route.tourId) : undefined;
  useEffect(() => {
    document.title = activeTour ? `${activeTour.title} · ${story.pr.title} · prtool` : `${story.pr.title} · prtool`;
  }, [story.pr.title, activeTour]);

  // The URL carries the view and the hide flag; replaceState keeps history clean. Only the story page carries them.
  const onStory = route.kind === 'story';
  useEffect(() => {
    if (!onStory) return;
    const next = `${window.location.pathname}${buildQuery({ view, hide })}`;
    if (next !== `${window.location.pathname}${window.location.search}`) window.history.replaceState(null, '', next);
  }, [view, hide, onStory]);

  // Sticky offsets follow the real header height (it grows when the description panel opens).
  const headerRef = useRef<HTMLElement>(null);
  useLayoutEffect(() => {
    const el = headerRef.current;
    if (!el) return;
    const set = () => document.documentElement.style.setProperty('--header-h', `${el.offsetHeight}px`);
    set();
    const ro = new ResizeObserver(set);
    ro.observe(el);
    // A window resize re-wraps the header at once: follow it in the same frame, not one frame later.
    window.addEventListener('resize', set);
    return () => {
      ro.disconnect();
      window.removeEventListener('resize', set);
    };
  }, []);

  /* ---------- marking ---------- */

  // A mark can remove or collapse cards above the reader (Hide reviewed, bulk marks). Keep the first visible card at the same
  // distance from the header; if it was removed, the card that took its place gets that distance.
  const anchor = useRef<Anchor | null>(null);
  const cardBoxes = () =>
    cardElements().map((c) => {
      const r = c.getBoundingClientRect();
      return { key: c.dataset['card'] ?? '', top: r.top, bottom: r.bottom };
    });
  const headerBottom = () => headerRef.current?.getBoundingClientRect().bottom ?? 0;
  const rememberAnchor = () => {
    anchor.current = captureAnchor(cardBoxes(), headerBottom());
  };

  const inFlight = useRef(0);
  const queue = useRef<Promise<void>>(Promise.resolve());

  const pushError = useCallback((message: string) => {
    setErrors((e) => [...e, { id: ++errorId.current, message }]);
  }, []);

  const mark = useCallback(
    (scope: Scope, key: string, to: boolean) => {
      const ids = resolveScope(model, scope, key);
      if (ids.length === 0) return;
      rememberAnchor();
      const clicked = document.activeElement instanceof HTMLElement ? document.activeElement.closest<HTMLElement>('[data-card]') : null;
      const before = reviewedRef.current;
      const optimistic = applyMark(before, ids, to);
      reviewedRef.current = optimistic;
      setReviewed(optimistic);
      // Reviewed cards collapse; unmarked ones return to their default.
      // A single card marked by hand collapses on its own, so cards above the reader never change height.
      const only = scope === 'hunk' && clicked?.dataset['unit'] === key ? clicked.dataset['change'] : undefined;
      setOverrides((m) => {
        const next = new Map(m);
        for (const id of ids) {
          for (const c of model.changesByUnit.get(id) ?? []) {
            if (only === undefined || c.id === only) next.set(c.id, to ? false : defaultExpanded);
          }
        }
        return next;
      });

      // Un-reviewing a hunk that is reviewed by its lines clears those marked lines too.
      if (!to) {
        for (const id of ids) {
          const unit = model.units.find((u) => u.id === id);
          const ch = changed.get(id);
          if (!unit || !ch || !coveredRef.current.has(id)) continue;
          const f = unitFiles(unit);
          for (const o of clearOps(ch)) {
            void ranges.actions.mark(o.side === 'head' ? f.head : f.base, 'unmark', o.from, o.to).then((e) => {
              if (e) pushError(`Could not save that change, so it was undone. ${e.message}`);
            });
          }
        }
      }

      inFlight.current++;
      queue.current = queue.current.then(async () => {
        const r = await postReview(storyRef, scope, key, to);
        inFlight.current--;
        if (r.ok) {
          setStale(false);
          if (inFlight.current === 0) {
            const confirmed = new Set(r.data.reviewed);
            reviewedRef.current = confirmed;
            setReviewed(confirmed);
          }
          return;
        }
        const back = rollback(reviewedRef.current, before, ids);
        reviewedRef.current = back;
        setReviewed(back);
        setOverrides((m) => {
          const next = new Map(m);
          for (const id of ids) for (const c of model.changesByUnit.get(id) ?? []) next.set(c.id, to);
          return next;
        });
        pushError(`Could not save that change, so it was undone. ${describeError(r.error)}`);
      });
    },
    [model, storyRef, defaultExpanded, pushError, changed, ranges.actions],
  );

  const toggleExpand = useCallback(
    (changeId: string, unitId: string) => {
      setOverrides((m) => {
        const next = new Map(m);
        next.set(changeId, !(m.get(changeId) ?? defaultFor(unitId)));
        return next;
      });
    },
    [defaultFor],
  );

  const reveal = useCallback((el: HTMLElement | null) => {
    if (!el) return;
    el.scrollIntoView({ block: 'start' });
    el.focus({ preventScroll: true });
    // Cards skipped by content-visibility get their real height as they are passed; align again so the target stays put.
    let frames = 0;
    const settle = () => {
      if (!el.isConnected) return;
      el.scrollIntoView({ block: 'start' });
      if (++frames < 3) requestAnimationFrame(settle);
    };
    requestAnimationFrame(settle);
  }, []);

  // Moving from a trail or a file back to the story: scroll to the target once the story is on screen again.
  const pendingScroll = useRef<{ id?: string; unit?: string } | null>(null);
  const routeKind = route.kind;
  const doPending = useCallback(() => {
    const p = pendingScroll.current;
    pendingScroll.current = null;
    if (!p) return;
    if (p.id) return reveal(document.getElementById(p.id));
    if (p.unit) return reveal(cardElements().find((c) => c.dataset['unit'] === p.unit) ?? null);
  }, [reveal]);
  useEffect(() => {
    if (routeKind === 'story' && pendingScroll.current) requestAnimationFrame(doPending);
  }, [routeKind, doPending]);
  const toStory = useCallback(
    (target: { id?: string; unit?: string } | null, asView: ViewName) => {
      pendingScroll.current = target;
      navigate(`${storyPath(storyRef)}${buildQuery({ view: asView, hide })}`);
      if (routeKind === 'story') requestAnimationFrame(doPending);
    },
    [storyRef, hide, routeKind, doPending],
  );

  /* ---------- bookmarks: jump to the lines in the normal story view ---------- */

  const [jump, setJump] = useState<LineHighlight | null>(null);
  const [inline, setInline] = useState<Omit<InlineFileInfo, 'storyRef' | 'close'> | null>(null);
  const [announce, setAnnounce] = useState('');
  const [revealReq, setRevealReq] = useState<Reveal | null>(null);
  const [jumpTick, setJumpTick] = useState(0);
  const pendingJump = useRef<{ unitId: string; whole: boolean; from: number; side: 'head' | 'base' } | null>(null);
  const jumpTimer = useRef<number | undefined>(undefined);
  const goBookmark = useCallback(
    (b: Bookmark) => {
      const res = resolveBookmark(b, model.units, story.pr);
      if (res.kind === 'page') {
        setJumpNote('This file is not part of the diff.');
        navigate(hrefOf(b, storyRef));
        return;
      }
      // Whatever hides the card: the hide-reviewed filter, a collapsed card, another view or page.
      const cid = model.changesByUnit.get(res.unitId)?.[0]?.id;
      if (cid) setOverrides((m) => new Map(m).set(cid, true));
      window.clearTimeout(jumpTimer.current);
      if (res.kind === 'hunk' || res.kind === 'reveal') {
        setInline(null);
        if (res.kind === 'reveal') setRevealReq({ unitId: res.unitId, dir: res.dir, count: res.count });
        setJump({ unitId: res.unitId, side: res.side, from: res.from, to: res.to });
        jumpTimer.current = window.setTimeout(() => setJump(null), 6000);
      } else {
        setJump(null);
        setInline({ unitId: res.unitId, path: b.path, side: b.side, repo: b.repo, sha: b.sha, from: b.from, to: b.to });
      }
      pendingJump.current = { unitId: res.unitId, whole: res.kind === 'whole', from: b.from, side: b.side };
      setAnnounce(jumpedText(b.path, b.from, b.to));
      if (routeKind !== 'story' || view !== 'story' || hide) navigate(`${storyPath(storyRef)}${buildQuery({ view: 'story', hide: false })}`);
      setViewState({ view: 'story', hide: false });
      setJumpTick((t) => t + 1);
    },
    [model, story.pr, storyRef, routeKind, view, hide],
  );
  const expandInfo = useMemo<ExpandInfo>(() => ({ units: model.units, storyRef, reveal: revealReq }), [model.units, storyRef, revealReq]);
  const inlineInfo = useMemo<InlineFileInfo | null>(() => (inline ? { ...inline, storyRef, close: () => setInline(null) } : null), [inline, storyRef]);
  // Scrolls to the jump target once the layout has settled. Cards far from the viewport are skipped by the browser
  // (content-visibility) and have only an estimated height, so a target inside one has no real position until the card is drawn.
  // The target card is therefore forced to draw first, then the page is moved until the target sits in the middle of the
  // space below the sticky bars and stays there for a while. It stops at once if the reader scrolls themselves.
  useEffect(() => {
    const p = pendingJump.current;
    if (!p || routeKind !== 'story') return;
    let dead = false;
    let frames = 0;
    let stable = 0;
    let card: HTMLElement | null = null;
    let last: HTMLElement | null = null;
    const stop = () => {
      dead = true;
      if (card) delete card.dataset['jump'];
      for (const t of ['wheel', 'touchmove', 'keydown', 'mousedown'] as const) window.removeEventListener(t, stop, true);
    };
    for (const t of ['wheel', 'touchmove', 'keydown', 'mousedown'] as const) window.addEventListener(t, stop, { capture: true, once: true });
    const bars = () => (parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--header-h')) || 0) + (parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--trail-h')) || 0);
    const attempt = () => {
      if (dead) return;
      frames++;
      card = cardElements().find((c) => c.dataset['unit'] === p.unitId) ?? null;
      let el: HTMLElement | null = null;
      if (card) {
        card.dataset['jump'] = '1';
        el = p.whole ? (card.querySelector<HTMLElement>('.inline-file .l-hl') ?? card.querySelector<HTMLElement>('.inline-file')) : card.querySelector<HTMLElement>(`.gut-btn[data-n="${p.from}"][data-side="${p.side}"]`);
      }
      const r = el?.getBoundingClientRect();
      if (el && r && (r.height > 0 || r.width > 0)) {
        if (el !== last) {
          last = el;
          stable = 0;
        }
        const top = bars() + 8;
        const want = top + Math.max(0, (window.innerHeight - top - r.height) / 2);
        const delta = r.top - want;
        if (Math.abs(delta) > 1.5) {
          window.scrollTo({ top: window.scrollY + delta, behavior: 'instant' });
          stable = 0;
        } else if (++stable >= 12) {
          // Settled: focus without scrolling, and let the card go back to being skipped when off screen.
          if (!p.whole) el.focus({ preventScroll: true });
          pendingJump.current = null;
          stop();
          return;
        }
      }
      if (frames < 240) requestAnimationFrame(attempt);
      else {
        pendingJump.current = null;
        stop();
      }
    };
    requestAnimationFrame(attempt);
    return stop;
  }, [jumpTick, routeKind, view, hide]);
  // Opened from the landing page: ?bm=<id> names the bookmark to jump to.
  const initialBm = useRef(new URLSearchParams(window.location.search).get('bm'));
  useEffect(() => {
    const id = initialBm.current;
    if (!id || routeKind !== 'story') return;
    initialBm.current = null;
    const b = parseBookmarks(story.bookmarks).find((x) => x.id === id);
    if (b) goBookmark(b);
  }, [routeKind, story.bookmarks, goBookmark]);

  const scrollTo = useCallback(
    (id: string) => {
      const el = document.getElementById(id);
      if (el) return reveal(el);
      if (routeKind !== 'story') toStory({ id }, view);
    },
    [routeKind, toStory, view, reveal],
  );

  const backToStart = useCallback(
    (tour: Tour) => {
      const u = tour.origin ? findUnitForAnchor(model.units, tour.origin) : null;
      if (u) return toStory({ unit: u.id }, 'story');
      const g = tour.groupId !== undefined ? model.groupById.get(tour.groupId) : undefined;
      toStory(g ? { id: `g-${g.index}` } : null, 'story');
    },
    [model, toStory],
  );
  const closeTrail = useCallback(() => {
    navigate(`${storyPath(storyRef)}${buildQuery({ view, hide })}`);
  }, [storyRef, view, hide]);

  const focusIn = useCallback((key: string) => setFocusKey(key), []);

  const actions = useMemo<Actions>(() => ({ mark, toggleExpand, focusIn, scrollTo }), [mark, toggleExpand, focusIn, scrollTo]);

  useLayoutEffect(() => {
    const a = anchor.current;
    anchor.current = null;
    if (!a) return;
    const delta = restoreDelta(a, cardBoxes(), headerBottom());
    if (delta !== null && Math.abs(delta) > 0.5) window.scrollBy(0, delta);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [reviewed, overrides]);

  /* ---------- rabbit hole: what the viewer shows for the active stop ---------- */

  const comments = useMemo(() => new Map<string, StoryComment>((story.comments ?? []).map((c) => [c.id, c])), [story.comments]);
  const trailStep = route.kind === 'trail' && activeTour ? activeTour.steps[route.step] : undefined;
  const target: StopTarget | null = useMemo(
    () => (trailStep ? stopTarget(trailStep, comments, model.units, (id) => model.changesByUnit.has(id)) : null),
    [trailStep, comments, model],
  );
  const stopKey = route.kind === 'trail' ? `${route.tourId}/${route.step}` : '';
  const diffAsFile = target?.kind === 'diff' && wholeStops.has(stopKey);
  const highlight = useMemo<LineHighlight | null>(() => {
    if (target?.kind !== 'diff' || diffAsFile || !target.anchor.startLine) return null;
    return { unitId: target.unit.id, side: target.anchor.side === 'base' ? 'base' : 'head', from: target.anchor.startLine, to: Math.max(target.anchor.startLine, target.anchor.endLine ?? target.anchor.startLine) };
  }, [target, diffAsFile]);

  // Inline header mode: the note goes into the code above the first marked line, when there is code with a marked range to put it in.
  const [unavailableStop, setUnavailableStop] = useState('');
  const markFailed = useCallback(() => setUnavailableStop(stopKey), [stopKey]);
  const groupTitles = useMemo(() => new Map(story.groups.map((g) => [g.id, g])), [story.groups]);
  // The lines a stop points at, as a file key plus the range: known at once for a diff stop; for a whole-file view, once the file has loaded.
  const [stopFile, setStopFile] = useState<CodeFile | null>(null);
  const stopRange = useMemo(() => {
    if (!target || (target.kind !== 'diff' && target.kind !== 'file') || !target.anchor.startLine) return null;
    const from = target.anchor.startLine;
    const to = Math.max(from, target.anchor.endLine ?? from);
    if (target.kind === 'diff' && !diffAsFile) {
      const base = target.anchor.side === 'base';
      return { file: { path: base ? (target.unit.oldPath ?? target.unit.path) : (target.unit.newPath ?? target.unit.path), side: base ? 'base' : 'head', repo: null, sha: null } as CodeFile, from, to };
    }
    return stopFile ? { file: stopFile, from, to } : null;
  }, [target, diffAsFile, stopFile]);
  const markerIndex = useMemo(() => buildMarkers(tours, comments), [tours, comments]);
  const markersInfo = useMemo<MarkersInfo>(
    () => ({ show: showMarkers, index: markerIndex, storyRef, prRepo: `${story.pr.owner}/${story.pr.repo}`.toLowerCase(), active: route.kind === 'trail' && activeTour ? { tourId: activeTour.id, step: route.step } : null }),
    [showMarkers, markerIndex, storyRef, story.pr.owner, story.pr.repo, route, activeTour],
  );
  const stepText = trailStep && activeTour ? stepLabel(trailStep, comments, groupTitles) : '';
  const inCode = target?.kind === 'diff' ? (diffAsFile ? !!target.anchor.startLine : !!highlight) : target?.kind === 'file' ? !!target.anchor.startLine : false;
  const bannerWanted = headerMode === 'inline' && route.kind === 'trail' && !!trailStep?.note && inCode;
  const banner = useMemo<StopBannerInfo | null>(
    () =>
      bannerWanted && target && (target.kind === 'diff' || target.kind === 'file') && unavailableStop !== stopKey
        ? { unitId: target.kind === 'diff' && !diffAsFile ? target.unit.id : null, label: `Stop ${route.kind === 'trail' ? route.step + 1 : 0}: ${stepText}`, note: trailStep?.note ?? '', open: noteOpen, toggle: toggleNote, unavailable: markFailed, range: stopRange }
        : null,
    [bannerWanted, target, diffAsFile, route, stepText, trailStep, noteOpen, toggleNote, markFailed, unavailableStop, stopKey, stopRange],
  );

  // A stop inside a hunk opens that card and scrolls the marked lines into view; a group stop scrolls to the group.
  const targetUnit = target?.kind === 'diff' && !diffAsFile ? target.unit.id : null;
  useEffect(() => {
    if (!targetUnit) return;
    setOverrides((m) => {
      const cs = model.changesByUnit.get(targetUnit) ?? [];
      if (cs.every((c) => m.get(c.id) === true)) return m;
      const next = new Map(m);
      for (const c of cs) next.set(c.id, true);
      return next;
    });
  }, [stopKey, targetUnit, model]);
  const targetGroup = target?.kind === 'group' ? model.groupById.get(target.groupId)?.index : undefined;
  useEffect(() => {
    if (!targetUnit && targetGroup === undefined) return;
    let live = true;
    let frames = 0;
    let settled = 0;
    const attempt = () => {
      if (!live) return;
      const el = targetUnit ? document.querySelector<HTMLElement>('[data-card] .stop-banner, [data-card] .l-hl') : document.getElementById(`g-${targetGroup}`);
      if (el) {
        // Cards skipped by content-visibility get their real height as they are passed; align again so the target stays put.
        el.scrollIntoView({ block: targetUnit && !el.classList.contains('stop-banner') ? 'center' : 'start' });
        if (++settled < 4) requestAnimationFrame(attempt);
        return;
      }
      if (++frames < 30) requestAnimationFrame(attempt);
    };
    requestAnimationFrame(attempt);
    return () => {
      live = false;
    };
  }, [stopKey, targetUnit, targetGroup]);

  /* ---------- keyboard ---------- */

  const run = useRef<(c: Command) => void>(() => undefined);
  run.current = (command) => {
    if (command === 'help') return setHelpOpen((o) => !o);
    if (command === 'close') return setHelpOpen(false);
    if (helpOpen) return;
    const cards = cardElements();
    const at = focusKey ? cards.findIndex((c) => c.dataset['card'] === focusKey) : -1;
    const go = (i: number) => {
      const el = cards[Math.max(0, Math.min(cards.length - 1, i))];
      if (el) {
        focusIndex.current = cards.indexOf(el);
        setFocusKey(el.dataset['card'] ?? null);
        focusElement(el);
      }
    };
    switch (command) {
      case 'next':
        // A focused card that was hidden is replaced by the one now at its place.
        return go(at >= 0 ? at + 1 : focusKey ? focusIndex.current : 0);
      case 'prev':
        return go(at >= 0 ? at - 1 : focusKey ? focusIndex.current - 1 : 0);
      case 'rail':
        return toggleRail();
      case 'hide':
        return setViewState((s) => ({ ...s, hide: !s.hide }));
      case 'view-story':
        return changeView('story');
      case 'view-files':
        return changeView('files');
      case 'view-cat':
        return changeView('cat');
      case 'review':
      case 'toggle': {
        const el = at >= 0 ? cards[at] : undefined;
        const unitId = el?.dataset['unit'];
        const changeId = el?.dataset['change'];
        if (!el || !unitId || !changeId) return;
        if (command === 'toggle') return toggleExpand(changeId, unitId);
        const to = !effective.current.has(unitId);
        const order = cards.map((c) => ({ key: c.dataset['card'] ?? '', unitId: c.dataset['unit'] ?? '' }));
        const next = to ? nextUnreviewed(order, focusKey ?? '', effective.current) : null;
        mark('hunk', unitId, to);
        if (next) {
          const target = cards.find((c) => c.dataset['card'] === next);
          if (target) {
            focusIndex.current = cards.indexOf(target);
            setFocusKey(next);
            focusElement(target);
          }
        }
        return;
      }
    }
  };

  useLayoutEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const command = commandFor(e);
      if (!command) return;
      e.preventDefault();
      run.current(command);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);

  const changeView = (v: ViewName) => {
    setViewState((s) => ({ ...s, view: v }));
    setFocusKey(null);
    // From a trail or a file, a view button goes back to the story in that view.
    if (route.kind !== 'story') navigate(`${storyPath(storyRef)}${buildQuery({ view: v, hide })}`);
    else window.scrollTo(0, 0);
  };

  /* ---------- render ---------- */

  const done = useMemo(() => progressOf(model.allIds, reviewed).done, [model, reviewed]);
  const viewProps: ViewProps = { model, reviewed, hide: route.kind === 'trail' ? false : hide, expandedOf, focusKey };
  // The tree shows the story's groups and rabbit holes while a trail or a file is open.
  const shownView: ViewName = route.kind === 'story' ? view : 'story';
  const tourRail = { storyRef, tours, currentTourId: route.kind === 'trail' ? route.tourId : null, activeTour: activeTour ?? null, open: railOpen };

  return (
    <InlineFileContext.Provider value={inlineInfo}>
    <CommentsProvider storyRef={storyRef}>
    <ExpandContext.Provider value={expandInfo}>
    <ActionsContext.Provider value={actions}>
      <MarkersContext.Provider value={markersInfo}>
      <BookmarksProvider storyRef={storyRef} initial={story.bookmarks} onJump={goBookmark}>
      <RangesProvider store={ranges}>
      <GutterTips />
      <Header
        ref={headerRef}
        story={story}
        done={done}
        total={total}
        hide={hide}
        onHide={() => setViewState((s) => ({ ...s, hide: !s.hide }))}
        onAll={(to) => mark('all', 'all', to)}
        onHelp={() => setHelpOpen(true)}
        wrap={wrap}
        markers={tours.length > 0 ? { show: showMarkers, onToggle: toggleMarkers } : undefined}
        onWrap={toggleWrap}
      />
      {stale && (
        <div className="banner banner-warn" role="status">
          Saved review progress is for a different version of this PR (or could not be read), so it was not applied. Marking something replaces it; the old
          file is kept aside.
        </div>
      )}
      {errors.map((e) => (
        <div className="banner banner-error" role="alert" key={e.id}>
          <span>{e.message}</span>
          <button type="button" onClick={() => setErrors((list) => list.filter((x) => x.id !== e.id))}>
            Dismiss
          </button>
        </div>
      ))}
      <div
        className={`layout${railCollapsed ? ' rail-off' : ''}${resizing ? ' resizing' : ''}${wrap ? ' wrap' : ''}`}
        style={{ '--rail-w': `${railWidth}px` } as CSSProperties}
      >
        {!railCollapsed && (
          <div className="rail-wrap">
            <div className="rail-col">
              <RailHeader view={shownView} onView={changeView} onToggle={toggleRail} />
              <nav key={shownView} className="rail" aria-label={shownView === 'story' ? 'Groups' : shownView === 'files' ? 'Files' : 'Categories'}>
                {shownView === 'story' && <StoryRail model={model} reviewed={reviewed} tr={tourRail} />}
                {shownView === 'files' && <FilesRail model={model} reviewed={reviewed} />}
                {shownView === 'cat' && <CategoryRail model={model} reviewed={reviewed} />}
              </nav>
            </div>
            <RailResizer width={railWidth} onChange={changeRailWidth} onDragging={setResizing} />
          </div>
        )}
        {railCollapsed && <RailStrip view={shownView} onView={changeView} onToggle={toggleRail} />}
        <main className={`main${activeTour && trailStep ? ' trailing' : ''}`} data-hl={hlStyle} aria-label={route.kind === 'trail' ? 'Rabbit hole' : route.kind === 'file' ? 'File' : 'Changes'}>
          {route.kind === 'story' && <ConversationSection />}
          {route.kind === 'story' && <PrStats model={model} />}
          {route.kind === 'trail' && !activeTour && <TrailMissing storyRef={storyRef} what="tour" />}
          {route.kind === 'trail' && activeTour && !trailStep && <TrailMissing storyRef={storyRef} what="step" tour={activeTour} />}
          {route.kind === 'trail' && activeTour && trailStep && (
            <TrailBar
              story={story}
              storyRef={storyRef}
              tour={activeTour}
              step={route.step}
              onBackToStart={() => backToStart(activeTour)}
              onClose={closeTrail}
              hl={{ value: hlStyle, onChange: changeHl }}
              header={{ value: headerMode, onChange: changeHeader }}
              note={{ open: noteOpen, toggle: toggleNote }}
              noteFallback={!!trailStep.note && !banner}
              stopRange={stopRange}
              markers={{ show: showMarkers, onToggle: toggleMarkers }}
              whole={{ available: target?.kind === 'diff', on: diffAsFile, toggle: () => toggleWhole(stopKey) }}
            />
          )}
          <BannerContext.Provider value={banner}>
            {trailStep && (target?.kind === 'file' || diffAsFile) && (
              <FilePage
                key={stopKey}
                embedded
                onFile={setStopFile}
                storyRef={storyRef}
                target={{ ...fileTargetOf(target.anchor), ...(target.anchor.startLine ? { from: target.anchor.startLine, to: target.anchor.endLine ?? target.anchor.startLine } : {}) }}
              />
            )}
            <HighlightContext.Provider value={jump ?? highlight}>
              {((route.kind === 'story' && view === 'story') || (trailStep && target?.kind !== 'file' && !diffAsFile)) && <StoryView {...viewProps} />}
              {route.kind === 'story' && view === 'files' && <FilesView {...viewProps} />}
              {route.kind === 'story' && view === 'cat' && <CategoryView {...viewProps} />}
            </HighlightContext.Provider>
          </BannerContext.Provider>
          {route.kind === 'file' && <FilePage storyRef={storyRef} target={route.target} hl={{ value: hlStyle, onChange: changeHl }} />}
        </main>
      </div>
      <p className="sr-only" role="status" aria-live="polite">
        {announce}
      </p>
      {helpOpen && <Help onClose={() => setHelpOpen(false)} />}
      </RangesProvider>
      </BookmarksProvider>
      </MarkersContext.Provider>
    </ActionsContext.Provider>
    </ExpandContext.Provider>
    </CommentsProvider>
    </InlineFileContext.Provider>
  );
}
