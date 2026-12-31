import { HoleIcon } from './Icons';
import { BookmarksRail } from './Bookmarks';
import type { ReactNode } from 'react';
import { buildFileTree, CLASS_ORDER, CLASS_TITLES, groupOwnFiles, progressOf, type FileTreeDir, type GroupNode, type Model } from '../lib/model';
import { useMemo } from 'react';
import { trailPath } from '../lib/route';
import { toursByGroup, tourVisits } from '../lib/trail';
import type { StoryRef, Tour } from '../lib/types';
import { Link } from './Link';
import { Counts } from './MarkButton';
import { useActions } from './context';

interface RailProps {
  model: Model;
  reviewed: ReadonlySet<string>;
}

function RailLink({ target, label }: { target: string; label: string }) {
  const { scrollTo } = useActions();
  return (
    <button type="button" className="rail-link" title={label} onClick={() => scrollTo(target)}>
      {label}
    </button>
  );
}

/** A label that truncates with an ellipsis, then whatever must stay visible (counts, badges). */
function Row({ children }: { children: ReactNode }) {
  return <span className="rail-row">{children}</span>;
}

export interface TourRailProps {
  storyRef: StoryRef;
  tours: readonly Tour[];
  /** The trail being viewed, if any. */
  currentTourId: string | null;
  /** The open trail, if any: what it visits is marked in the tree. */
  activeTour: Tour | null;
  /** Remembered open/closed state of tree folders. */
  open: { isOpen: (key: string, dflt: boolean) => boolean; set: (key: string, open: boolean, dflt: boolean) => void };
}

/** Trails that visit each file of the PR's repository: path -> (trail, first stop on that file). */
export function toursByFile(tours: readonly Tour[]): Map<string, { tour: Tour; step: number }[]> {
  const out = new Map<string, { tour: Tour; step: number }[]>();
  for (const tour of tours) {
    const first = new Map<string, number>();
    tour.steps.forEach((st, i) => {
      if (st.anchor && !st.anchor.source && !first.has(st.anchor.path)) first.set(st.anchor.path, i);
    });
    for (const [path, step] of first) {
      const list = out.get(path) ?? [];
      list.push({ tour, step });
      out.set(path, list);
    }
  }
  return out;
}

/** Marks a tree entry the open rabbit hole visits (a shape and text as well as colour). */
function Pip() {
  return (
    <>
      <span className="trail-pip" aria-hidden="true" title="Visited by the open rabbit hole">
        <HoleIcon size={10} />
      </span>
      <span className="sr-only"> (visited by the open rabbit hole)</span>
    </>
  );
}

/** A folder of the tree whose open state is remembered. */
function Folder({ id, dflt, tr, summary, children }: { id: string; dflt: boolean; tr: TourRailProps; summary: ReactNode; children: ReactNode }) {
  const open = tr.open.isOpen(id, dflt);
  return (
    <details open={open} onToggle={(e) => tr.open.set(id, e.currentTarget.open, dflt)}>
      <summary>{summary}</summary>
      {children}
    </details>
  );
}

interface FilesCtx {
  node: GroupNode;
  firstChange: Map<string, string>;
  reviewed: ReadonlySet<string>;
  tr: TourRailProps;
  byFile: Map<string, { tour: Tour; step: number }[]>;
  dflt: boolean;
  visits: { paths: Set<string>; groups: Set<string> } | null;
}

function GroupDir({ dir, prefix, ctx }: { dir: FileTreeDir; prefix: string; ctx: FilesCtx }) {
  const p = progressOf(dir.unitIds, ctx.reviewed);
  const id = `gd:${ctx.node.group.id}:${prefix}${dir.label}`;
  return (
    <li>
      <Folder
        id={id}
        dflt={ctx.dflt}
        tr={ctx.tr}
        summary={
          <Row>
            <span className="dir" title={dir.label}>
              {dir.label}
            </span>
            <Counts done={p.done} total={p.total} />
          </Row>
        }
      >
        <GroupDirContents dir={dir} prefix={`${prefix}${dir.label}/`} ctx={ctx} />
      </Folder>
    </li>
  );
}

function GroupDirContents({ dir, prefix, ctx }: { dir: FileTreeDir; prefix: string; ctx: FilesCtx }) {
  const { storyRef } = ctx.tr;
  return (
    <ul>
      {dir.dirs.map((d) => (
        <GroupDir key={d.label} dir={d} prefix={prefix} ctx={ctx} />
      ))}
      {dir.files.map(({ name, file }) => {
        const p = progressOf(file.unitIds, ctx.reviewed);
        const first = ctx.firstChange.get(file.fileId);
        const trails = ctx.byFile.get(file.path) ?? [];
        return (
          <li key={file.fileId}>
            <Row>
              {first ? <RailLink target={`card-${ctx.node.group.id}/${first}`} label={name} /> : <span className="dir">{name}</span>}
              {ctx.visits?.paths.has(file.path) && <Pip />}
              <span className="badge">{file.kind}</span>
              <Counts done={p.done} total={p.total} />
            </Row>
            {trails.length > 0 && (
              <ul className="rail-file-trails" aria-label={`Rabbit holes through ${name}`}>
                {trails.map(({ tour, step }) => (
                  <li key={tour.id}>
                    <Link to={trailPath(storyRef, tour.id, step)} className="rail-link" aria-current={ctx.tr.currentTourId === tour.id ? 'page' : undefined}>
                      <span aria-hidden="true">↪ </span>
                      {tour.title}
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </li>
        );
      })}
    </ul>
  );
}

/** The files a group's own changes touch, as a path tree. Each file leads to its change in the story. */
function GroupFiles({ node, model, reviewed, tr, byFile }: { node: GroupNode; model: Model; reviewed: ReadonlySet<string>; tr: TourRailProps; byFile: Map<string, { tour: Tour; step: number }[]> }) {
  const own = useMemo(() => groupOwnFiles(model, node), [model, node]);
  const tree = useMemo(() => buildFileTree(own.files), [own.files]);
  const visits = useMemo(() => (tr.activeTour ? tourVisits(tr.activeTour) : null), [tr.activeTour]);
  if (own.files.length === 0) return null;
  const ctx: FilesCtx = { node, firstChange: own.firstChange, reviewed, tr, byFile, dflt: own.files.length <= 30, visits };
  const p = progressOf(tree.unitIds, reviewed);
  return (
    <li className="rail-files">
      <Folder
        id={`gf:${node.group.id}`}
        dflt={ctx.dflt}
        tr={tr}
        summary={
          <Row>
            <span className="dir">Files</span>
            <Counts done={p.done} total={p.total} />
          </Row>
        }
      >
        <GroupDirContents dir={tree} prefix="" ctx={ctx} />
      </Folder>
    </li>
  );
}

function TourItem({ tour, tr }: { tour: Tour; tr: TourRailProps }) {
  const n = tour.steps.length;
  return (
    <li>
      <Row>
        <Link to={trailPath(tr.storyRef, tour.id, 0)} className="rail-link" aria-current={tr.currentTourId === tour.id ? 'page' : undefined}>
          {tour.title}
        </Link>
        <span className="badge">{n} {n === 1 ? 'stop' : 'stops'}</span>
      </Row>
    </li>
  );
}

function RabbitHoles({ tours, tr }: { tours: readonly Tour[]; tr: TourRailProps }) {
  if (tours.length === 0) return null;
  return (
    <li className="rail-holes">
      <details open>
        <summary>
          <Row>
            <span className="dir">Rabbit holes</span>
            <span className="n">{tours.length}</span>
          </Row>
        </summary>
        <ul aria-label="Rabbit holes">
          {tours.map((t) => (
            <TourItem key={t.id} tour={t} tr={tr} />
          ))}
        </ul>
      </details>
    </li>
  );
}

function GroupItem({ node, model, reviewed, tr, byGroup, byFile }: { node: GroupNode; model: Model; reviewed: ReadonlySet<string>; tr: TourRailProps; byGroup: Map<string, Tour[]>; byFile: Map<string, { tour: Tour; step: number }[]> }) {
  const p = progressOf(node.unitIds, reviewed);
  const label = (
    <Row>
      <RailLink target={`g-${node.index}`} label={node.group.title} />
      {tr.activeTour && tourVisits(tr.activeTour).groups.has(node.group.id) && <Pip />}
      <Counts done={p.done} total={p.total} />
    </Row>
  );
  const holes = byGroup.get(node.group.id) ?? [];
  const hasFiles = node.group.changeIds.length > 0;
  if (node.children.length === 0 && holes.length === 0 && !hasFiles) return <li>{label}</li>;
  return (
    <li>
      <details open>
        <summary>{label}</summary>
        <ul>
          {node.children.map((c) => (
            <GroupItem key={c.group.id} node={c} model={model} reviewed={reviewed} tr={tr} byGroup={byGroup} byFile={byFile} />
          ))}
          <GroupFiles node={node} model={model} reviewed={reviewed} tr={tr} byFile={byFile} />
          <RabbitHoles tours={holes} tr={tr} />
        </ul>
      </details>
    </li>
  );
}

export function StoryRail({ model, reviewed, tr }: RailProps & { tr: TourRailProps }) {
  const { byGroup, top } = useMemo(() => toursByGroup(tr.tours, new Set(model.groupsInOrder.map((n) => n.group.id))), [tr.tours, model.groupsInOrder]);
  const byFile = useMemo(() => toursByFile(tr.tours), [tr.tours]);
  return (
    <ul>
      <BookmarksRail open={tr.open} />
      {model.roots.map((n) => (
        <GroupItem key={n.group.id} node={n} model={model} reviewed={reviewed} tr={tr} byGroup={byGroup} byFile={byFile} />
      ))}
      {model.ungrouped.length > 0 && (
        <li>
          <Row>
            <RailLink target="g-ungrouped" label="Not in any group" />
            <span className="n">{model.ungrouped.length}</span>
          </Row>
        </li>
      )}
      <RabbitHoles tours={top} tr={tr} />
    </ul>
  );
}

function DirItem({ dir, reviewed, openAll, depth }: { dir: FileTreeDir; reviewed: ReadonlySet<string>; openAll: boolean; depth: number }) {
  const p = progressOf(dir.unitIds, reviewed);
  return (
    <li>
      <details open={openAll || depth < 1}>
        <summary>
          <Row>
            <span className="dir" title={dir.label}>
              {dir.label}
            </span>
            <Counts done={p.done} total={p.total} />
          </Row>
        </summary>
        <DirContents dir={dir} reviewed={reviewed} openAll={openAll} depth={depth + 1} />
      </details>
    </li>
  );
}

function DirContents({ dir, reviewed, openAll, depth }: { dir: FileTreeDir; reviewed: ReadonlySet<string>; openAll: boolean; depth: number }) {
  return (
    <ul>
      {dir.dirs.map((d) => (
        <DirItem key={d.label} dir={d} reviewed={reviewed} openAll={openAll} depth={depth} />
      ))}
      {dir.files.map(({ name, file }) => {
        const p = progressOf(file.unitIds, reviewed);
        return (
          <li key={file.fileId}>
            <Row>
              <RailLink target={`f-${file.index}`} label={name} />
              <span className="badge">{file.kind}</span>
              <Counts done={p.done} total={p.total} />
            </Row>
          </li>
        );
      })}
    </ul>
  );
}

export function FilesRail({ model, reviewed }: RailProps) {
  const tree = useMemo(() => buildFileTree(model.files), [model.files]);
  const openAll = model.files.length <= 40;
  return <DirContents dir={tree} reviewed={reviewed} openAll={openAll} depth={0} />;
}

export function CategoryRail({ model, reviewed }: RailProps) {
  return (
    <ul>
      {CLASS_ORDER.map((cls, rank) => {
        const ids = model.classUnits[rank] ?? [];
        const inClass = new Set(ids);
        const p = progressOf(ids, reviewed);
        const files = model.files.filter((f) => f.unitIds.some((u) => inClass.has(u)));
        return (
          <li key={cls}>
            <details open>
              <summary>
                <Row>
                  <RailLink target={`c-${cls}`} label={CLASS_TITLES[cls]} />
                  <Counts done={p.done} total={p.total} />
                </Row>
              </summary>
              <ul>
                {files.map((f) => {
                  const fp = progressOf(
                    f.unitIds.filter((u) => inClass.has(u)),
                    reviewed,
                  );
                  return (
                    <li key={f.fileId}>
                      <Row>
                        <RailLink target={`c-${cls}-${f.index}`} label={f.shownPath} />
                        <Counts done={fp.done} total={fp.total} />
                      </Row>
                    </li>
                  );
                })}
              </ul>
            </details>
          </li>
        );
      })}
    </ul>
  );
}
