import type { CSSProperties } from 'react';
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { describeError, postReview } from '../lib/api';
import { captureAnchor, restoreDelta, type Anchor } from '../lib/anchor';
import { commandFor, type Command } from '../lib/keys';
import { applyMark, buildModel, nextUnreviewed, progressOf, resolveScope, rollback } from '../lib/model';
import { clampWidth, initialCollapsed, KEY_COLLAPSED, KEY_WIDTH, KEY_WRAP, parseFlag, parseWidth, readPref, writePref } from '../lib/prefs';
import { navigate } from '../lib/nav';
import { buildQuery, parseQuery, type ViewName } from '../lib/query';
import { storyPath, type Route } from '../lib/route';
import { readSeen, seenKey, withSeen, writeSeen } from '../lib/seen';
import { findUnitForAnchor } from '../lib/trail';
import type { Scope, StoryAnchor, StoryPayload, StoryRef, Tour } from '../lib/types';
import { ActionsContext, type Actions } from './context';
import { Header } from './Header';
import { Help } from './Help';
import { RailHeader, RailStrip } from './RailControls';
import { RailResizer } from './RailResizer';
import { FilePage } from './FilePage';
import { CategoryRail, FilesRail, StoryRail } from './Rails';
import { TrailMissing, TrailView, type TrailActions } from './TrailView';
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

  const [reviewed, setReviewed] = useState<ReadonlySet<string>>(() => new Set(story.reviewed));
  const reviewedRef = useRef(reviewed);
  const [stale, setStale] = useState(story.stale);
  const [errors, setErrors] = useState<{ id: number; message: string }[]>([]);
  const errorId = useRef(0);

  const [{ view, hide }, setViewState] = useState(() => parseQuery(window.location.search));
  const [helpOpen, setHelpOpen] = useState(false);

  // Back and Forward between story entries restore the view and the hide flag that entry carried.
  useEffect(() => {
    if (route.kind !== 'story') return;
    const q = parseQuery(window.location.search);
    setViewState((s) => (s.view === q.view && s.hide === q.hide ? s : q));
  }, [route]);

  // Seen marks for rabbit-hole stops: step indexes in this browser's storage, one entry per trail. They never touch hunk review state.
  const seenKeys = useMemo(() => new Map(tours.map((t) => [t.id, seenKey(story.pr, story.fingerprint, t.id)])), [tours, story.pr, story.fingerprint]);
  const loadSeen = useCallback(() => new Map(tours.map((t) => [t.id, readSeen(seenKeys.get(t.id) ?? '', t.steps.length)] as const)), [tours, seenKeys]);
  const [seen, setSeen] = useState<ReadonlyMap<string, ReadonlySet<number>>>(loadSeen);
  useEffect(() => {
    const onStorage = () => setSeen(loadSeen());
    window.addEventListener('storage', onStorage);
    return () => window.removeEventListener('storage', onStorage);
  }, [loadSeen]);
  const setStopSeen = useCallback(
    (tourId: string, index: number, to: boolean) => {
      setSeen((m) => {
        const next = withSeen(m.get(tourId) ?? new Set<number>(), index, to);
        writeSeen(seenKeys.get(tourId) ?? '', next);
        return new Map(m).set(tourId, next);
      });
    },
    [seenKeys],
  );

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
    return () => ro.disconnect();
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
    [model, storyRef, defaultExpanded, pushError],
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

  const scrollTo = useCallback(
    (id: string) => {
      if (routeKind !== 'story') return toStory({ id }, view);
      reveal(document.getElementById(id));
    },
    [routeKind, toStory, view, reveal],
  );

  const trailActions = useMemo<TrailActions>(() => {
    const showGroup = (groupId: string) => {
      const g = model.groupById.get(groupId);
      toStory(g ? { id: `g-${g.index}` } : null, 'story');
    };
    return {
      showGroup,
      showInDiff: (a: StoryAnchor) => {
        const u = findUnitForAnchor(model.units, a);
        toStory(u ? { unit: u.id } : null, 'story');
      },
      backToStart: (tour) => {
        const u = tour.origin ? findUnitForAnchor(model.units, tour.origin) : null;
        if (u) return toStory({ unit: u.id }, 'story');
        showGroup(tour.groupId ?? '');
      },
    };
  }, [model, toStory]);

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
        const to = !reviewedRef.current.has(unitId);
        const order = cards.map((c) => ({ key: c.dataset['card'] ?? '', unitId: c.dataset['unit'] ?? '' }));
        const next = to ? nextUnreviewed(order, focusKey ?? '', reviewedRef.current) : null;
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
  const viewProps: ViewProps = { model, reviewed, hide, expandedOf, focusKey };
  // The tree shows the story's groups and rabbit holes while a trail or a file is open.
  const shownView: ViewName = route.kind === 'story' ? view : 'story';
  const tourRail = { storyRef, tours, seen, currentTourId: route.kind === 'trail' ? route.tourId : null };

  return (
    <ActionsContext.Provider value={actions}>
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
        <main className="main" aria-label={route.kind === 'story' ? 'Changes' : route.kind === 'trail' ? 'Rabbit hole' : 'File'}>
          {route.kind === 'story' && view === 'story' && <StoryView {...viewProps} />}
          {route.kind === 'story' && view === 'files' && <FilesView {...viewProps} />}
          {route.kind === 'story' && view === 'cat' && <CategoryView {...viewProps} />}
          {route.kind === 'trail' &&
            (activeTour ? (
              <TrailView
                story={story}
                storyRef={storyRef}
                model={model}
                tour={activeTour}
                step={route.step}
                seen={seen.get(activeTour.id) ?? new Set<number>()}
                onSeen={(i, to) => setStopSeen(activeTour.id, i, to)}
                actions={trailActions}
              />
            ) : (
              <TrailMissing storyRef={storyRef} what="tour" />
            ))}
          {route.kind === 'file' && <FilePage storyRef={storyRef} target={route.target} />}
        </main>
      </div>
      {helpOpen && <Help onClose={() => setHelpOpen(false)} />}
    </ActionsContext.Provider>
  );
}
