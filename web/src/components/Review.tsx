import type { CSSProperties } from 'react';
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { describeError, postEdit, postReview } from '../lib/api';
import { captureAnchor, restoreDelta, type Anchor } from '../lib/anchor';
import { changedFromBase, describeOp, isStoryFileName, readSaved, reclassify, reorder, savedQuery, type Built } from '../lib/edit';
import { navigate } from '../lib/nav';
import { commandFor, type Command } from '../lib/keys';
import { applyMark, buildModel, nextUnreviewed, progressOf, resolveScope, rollback } from '../lib/model';
import { clampWidth, initialCollapsed, KEY_COLLAPSED, KEY_WIDTH, KEY_WRAP, parseFlag, parseWidth, readPref, writePref } from '../lib/prefs';
import { buildQuery, parseQuery, type ViewName } from '../lib/query';
import type { Scope, StoryPayload, StoryRef } from '../lib/types';
import { ActionsContext, type Actions } from './context';
import { DraftPanel, type EditFailure } from './DraftPanel';
import { useDraftPreview } from './useDraftPreview';
import { EditDialog } from './EditDialog';
import { EditContext, type DialogSpec, type EditActions } from './editContext';
import { SelectionBar } from './SelectionBar';
import { Header } from './Header';
import { Help } from './Help';
import { RailResizer } from './RailResizer';
import { CategoryRail, FilesRail, StoryRail } from './Rails';
import { CategoryView, FilesView, StoryView, type ViewProps } from './views';

const AUTO_EXPAND_LIMIT = 60;

function cardElements(): HTMLElement[] {
  return Array.from(document.querySelectorAll<HTMLElement>('[data-card]'));
}

function focusElement(el: HTMLElement): void {
  el.focus({ preventScroll: true });
  el.scrollIntoView({ block: 'nearest' });
}

export function Review({ story: base, storyRef }: { story: StoryPayload; storyRef: StoryRef }) {
  // The displayed story is the loaded one, or the server's preview of the queued edits.
  const preview = useDraftPreview(base, storyRef);
  const story = preview.displayed;
  const draft = preview.draft;
  const isPreview = draft.length > 0;
  const baseModel = useMemo(() => buildModel(base), [base]);
  const model = useMemo(() => buildModel(story), [story]);
  const total = model.units.length;

  const [reviewed, setReviewed] = useState<ReadonlySet<string>>(() => new Set(story.reviewed));
  const reviewedRef = useRef(reviewed);
  const [stale, setStale] = useState(base.stale);
  // Marking is off while edits are pending, so the reviewed set only changes in base mode. Entering or leaving a preview swaps it.
  const baseReviewed = useRef<ReadonlySet<string>>(reviewed);
  const wasPreview = useRef(false);
  useEffect(() => {
    if (!isPreview && !wasPreview.current) baseReviewed.current = reviewed;
  }, [reviewed, isPreview]);
  useEffect(() => {
    if (isPreview) {
      const next = new Set(story.reviewed);
      reviewedRef.current = next;
      setReviewed(next);
      wasPreview.current = true;
    } else if (wasPreview.current) {
      wasPreview.current = false;
      reviewedRef.current = baseReviewed.current;
      setReviewed(baseReviewed.current);
    }
  }, [story, isPreview]);
  const [errors, setErrors] = useState<{ id: number; message: string }[]>([]);
  const errorId = useRef(0);

  const [{ view, hide }, setViewState] = useState(() => parseQuery(window.location.search));
  const [helpOpen, setHelpOpen] = useState(false);

  // Group editing: edits are queued as a draft and applied in one request that writes a new story file.
  const [editing, setEditing] = useState(false);
  const [selected, setSelected] = useState<ReadonlySet<string>>(() => new Set());
  const [dialog, setDialog] = useState<DialogSpec | null>(null);
  const [posting, setPosting] = useState(false);
  const postingRef = useRef(false);
  const [failure, setFailure] = useState<EditFailure | null>(null);
  const opener = useRef<HTMLElement | null>(null);
  const [savedNotice, setSavedNotice] = useState(() => (readSaved(window.location.search) ? storyRef.file : null));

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
  const initiallyReviewed = useRef(new Set(base.reviewed));
  const defaultExpanded = total <= AUTO_EXPAND_LIMIT;
  const defaultFor = useCallback((unitId: string) => defaultExpanded && !initiallyReviewed.current.has(unitId), [defaultExpanded]);
  const expandedOf = useCallback((changeId: string, unitId: string) => overrides.get(changeId) ?? defaultFor(unitId), [overrides, defaultFor]);

  useEffect(() => {
    document.title = `${story.pr.title} · prtool`;
  }, [story.pr.title]);

  // The URL carries the view and the hide flag; replaceState keeps history clean.
  useEffect(() => {
    const next = `${window.location.pathname}${buildQuery({ view, hide })}`;
    if (next !== `${window.location.pathname}${window.location.search}`) window.history.replaceState(null, '', next);
  }, [view, hide]);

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

  const previewActive = useRef(false);
  previewActive.current = isPreview;
  const pending = useRef(0);
  const queue = useRef<Promise<void>>(Promise.resolve());

  const pushError = useCallback((message: string) => {
    setErrors((e) => [...e, { id: ++errorId.current, message }]);
  }, []);

  const mark = useCallback(
    (scope: Scope, key: string, to: boolean) => {
      if (previewActive.current) return;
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

      pending.current++;
      queue.current = queue.current.then(async () => {
        const r = await postReview(storyRef, scope, key, to);
        pending.current--;
        if (r.ok) {
          setStale(false);
          if (pending.current === 0) {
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

  const scrollTo = useCallback((id: string) => {
    const el = document.getElementById(id);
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

  const focusIn = useCallback((key: string) => setFocusKey(key), []);

  const actions = useMemo<Actions>(() => ({ mark, toggleExpand, focusIn, scrollTo, locked: isPreview }), [mark, toggleExpand, focusIn, scrollTo, isPreview]);

  useLayoutEffect(() => {
    const a = anchor.current;
    anchor.current = null;
    if (!a) return;
    const delta = restoreDelta(a, cardBoxes(), headerBottom());
    if (delta !== null && Math.abs(delta) > 0.5) window.scrollBy(0, delta);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [reviewed, overrides]);

  /* ---------- group editing ---------- */

  const selectedRef = useRef(selected);
  selectedRef.current = selected;

  const queueEdit = useCallback(
    (built: Built, clearSelection = false) => {
      if (!built.ok) {
        pushError(built.error);
        return;
      }
      preview.add({ op: built.op, text: describeOp(built.op, model) });
      setFailure(null);
      if (clearSelection) setSelected(new Set());
    },
    [pushError, preview.add, model],
  );

  const editActions = useMemo<EditActions>(
    () => ({
      toggleSelect: (id) =>
        setSelected((cur) => {
          const next = new Set(cur);
          if (next.has(id)) next.delete(id);
          else next.add(id);
          return next;
        }),
      reclassifyOne: (id, cls) => queueEdit(reclassify(model, [id], cls)),
      openDialog: (d) => {
        opener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
        setDialog(d);
      },
      moveGroup: (id, dir) => queueEdit(reorder(model, id, dir)),
    }),
    [model, queueEdit],
  );

  // After a preview swap, drop selected changes that no longer exist.
  useEffect(() => {
    setSelected((cur) => {
      const keep = [...cur].filter((id) => model.changeById.has(id));
      return keep.length === cur.size ? cur : new Set(keep);
    });
  }, [model]);

  const closeDialog = useCallback(() => {
    setDialog(null);
    const el = opener.current;
    opener.current = null;
    if (el?.isConnected) el.focus({ preventScroll: true });
  }, []);

  const toggleEditing = useCallback(() => {
    setEditing((e) => !e);
    setSelected(new Set());
  }, []);

  const draftRef = useRef(draft);
  draftRef.current = draft;
  const canApplyRef = useRef(preview.canApply);
  canApplyRef.current = preview.canApply;

  const apply = useCallback(async () => {
    if (postingRef.current || !canApplyRef.current) return;
    postingRef.current = true;
    setPosting(true);
    setFailure(null);
    const r = await postEdit(storyRef, draftRef.current.map((d) => d.op));
    if (r.ok && isStoryFileName(r.data.file)) {
      const q = parseQuery(window.location.search);
      // The new page remounts with edit mode off; this component goes away with the route.
      navigate(`/s/${storyRef.owner}/${storyRef.repo}/${storyRef.number}/${r.data.file}${savedQuery(q.view, q.hide)}`);
      return;
    }
    postingRef.current = false;
    setPosting(false);
    if (r.ok) setFailure({ message: 'The server answered with an unexpected file name.', violations: [] });
    else if (r.error.kind === 'refused') setFailure({ message: r.error.message, violations: r.error.violations });
    else setFailure({ message: describeError(r.error), violations: [] });
  }, [storyRef]);

  /* ---------- keyboard ---------- */

  const run = useRef<(c: Command) => void>(() => undefined);
  run.current = (command) => {
    if (document.querySelector('dialog[open]')) return;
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
      case 'edit':
        return toggleEditing();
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
        if (previewActive.current) return;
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
    window.scrollTo(0, 0);
  };

  /* ---------- render ---------- */

  const done = useMemo(() => progressOf(model.allIds, reviewed).done, [model, reviewed]);
  const draftTouched = useMemo(() => (isPreview ? changedFromBase(baseModel, model) : new Set<string>()), [isPreview, baseModel, model]);
  const viewProps: ViewProps = { model, reviewed, hide, expandedOf, focusKey, editing, selected, pending: draftTouched };

  return (
    <ActionsContext.Provider value={actions}>
      <EditContext.Provider value={editActions}>
      <Header
        ref={headerRef}
        story={story}
        done={done}
        total={total}
        view={view}
        hide={hide}
        onView={changeView}
        onHide={() => setViewState((s) => ({ ...s, hide: !s.hide }))}
        onAll={(to) => mark('all', 'all', to)}
        onHelp={() => setHelpOpen(true)}
        railCollapsed={railCollapsed}
        onRail={toggleRail}
        wrap={wrap}
        onWrap={toggleWrap}
        editing={editing}
        onEdit={toggleEditing}
        draftCount={draft.length}
        locked={isPreview}
      />
      {isPreview && (
        <div className="banner banner-preview" role="status">
          <span>
            Previewing {draft.length} edit{draft.length === 1 ? '' : 's'} — not saved. Apply to create a new story file. Marking is off: Apply or discard your edits first.
            {preview.state.loading ? ' Updating preview…' : ''}
          </span>
          <span className="banner-actions">
            <button type="button" className="primary" disabled={!preview.canApply || posting} onClick={() => void apply()}>
              Apply
            </button>
            <button type="button" disabled={posting} onClick={() => { setFailure(null); preview.discard(); }}>
              Discard
            </button>
          </span>
        </div>
      )}
      {stale && !isPreview && (
        <div className="banner banner-warn" role="status">
          Saved review progress is for a different version of this PR (or could not be read), so it was not applied. Marking something replaces it; the old
          file is kept aside.
        </div>
      )}
      {savedNotice && (
        <div className="banner banner-ok" role="status">
          <span>Saved as {savedNotice}; your review progress carried over.</span>
          <button type="button" onClick={() => setSavedNotice(null)}>
            Dismiss
          </button>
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
            <nav key={view} className="rail" aria-label={view === 'story' ? 'Groups' : view === 'files' ? 'Files' : 'Categories'}>
              {view === 'story' && <StoryRail model={model} reviewed={reviewed} />}
              {view === 'files' && <FilesRail model={model} reviewed={reviewed} />}
              {view === 'cat' && <CategoryRail model={model} reviewed={reviewed} />}
            </nav>
            <RailResizer width={railWidth} onChange={changeRailWidth} onDragging={setResizing} />
          </div>
        )}
        {railCollapsed && (
          <button type="button" className="rail-reopen" aria-label="Expand tree panel" title="Show tree (b)" onClick={toggleRail}>
            ›
          </button>
        )}
        <main className="main" aria-label="Changes">
          {editing && selected.size > 0 && (
            <SelectionBar model={model} selected={selected} onClear={() => setSelected(new Set())} onReclassify={(c) => queueEdit(reclassify(model, [...selectedRef.current], c), true)} />
          )}
          {view === 'story' && <StoryView {...viewProps} />}
          {view === 'files' && <FilesView {...viewProps} />}
          {view === 'cat' && <CategoryView {...viewProps} />}
        </main>
      </div>
      {editing && (
        <DraftPanel
          draft={draft}
          posting={posting}
          loading={preview.state.loading}
          canApply={preview.canApply}
          previewFailure={preview.state.failure}
          failure={failure}
          onRetry={preview.retry}
          onUndo={() => {
            setFailure(null);
            preview.undo();
          }}
          onDiscard={() => {
            setFailure(null);
            preview.discard();
          }}
          onApply={() => void apply()}
        />
      )}
      {dialog && (
        <EditDialog
          key={JSON.stringify(dialog)}
          spec={dialog}
          model={model}
          selected={selected}
          onQueue={(op) => {
            preview.add({ op, text: describeOp(op, model) });
            setFailure(null);
            if (dialog.kind === 'move' || dialog.kind === 'newGroup' || dialog.kind === 'split') setSelected(new Set());
          }}
          onClose={closeDialog}
        />
      )}
      {helpOpen && <Help onClose={() => setHelpOpen(false)} />}
      </EditContext.Provider>
    </ActionsContext.Provider>
  );
}
