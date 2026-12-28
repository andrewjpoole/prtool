import type { ReactNode } from 'react';
import { buildFileTree, CLASS_ORDER, CLASS_TITLES, progressOf, type FileTreeDir, type GroupNode, type Model } from '../lib/model';
import { useMemo } from 'react';
import { trailPath } from '../lib/route';
import { seenCount, toursByGroup } from '../lib/trail';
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
  seen: ReadonlyMap<string, ReadonlySet<number>>;
  /** The trail being viewed, if any. */
  currentTourId: string | null;
}

function TourItem({ tour, tr }: { tour: Tour; tr: TourRailProps }) {
  const n = tour.steps.length;
  const done = seenCount(tr.seen.get(tour.id), n);
  return (
    <li>
      <Row>
        <Link to={trailPath(tr.storyRef, tour.id, 0)} className="rail-link" aria-current={tr.currentTourId === tour.id ? 'page' : undefined}>
          {tour.title}
        </Link>
        <span className="badge">{n} {n === 1 ? 'stop' : 'stops'}</span>
        <span className={`n ${n > 0 && done === n ? 'n-done' : ''}`} title={`${done} of ${n} stops seen`}>
          {done}/{n}
        </span>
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

function GroupItem({ node, reviewed, tr, byGroup }: { node: GroupNode; reviewed: ReadonlySet<string>; tr: TourRailProps; byGroup: Map<string, Tour[]> }) {
  const p = progressOf(node.unitIds, reviewed);
  const label = (
    <Row>
      <RailLink target={`g-${node.index}`} label={node.group.title} />
      <Counts done={p.done} total={p.total} />
    </Row>
  );
  const holes = byGroup.get(node.group.id) ?? [];
  if (node.children.length === 0 && holes.length === 0) return <li>{label}</li>;
  return (
    <li>
      <details open>
        <summary>{label}</summary>
        <ul>
          {node.children.map((c) => (
            <GroupItem key={c.group.id} node={c} reviewed={reviewed} tr={tr} byGroup={byGroup} />
          ))}
          <RabbitHoles tours={holes} tr={tr} />
        </ul>
      </details>
    </li>
  );
}

export function StoryRail({ model, reviewed, tr }: RailProps & { tr: TourRailProps }) {
  const { byGroup, top } = useMemo(() => toursByGroup(tr.tours, new Set(model.groupsInOrder.map((n) => n.group.id))), [tr.tours, model.groupsInOrder]);
  return (
    <ul>
      {model.roots.map((n) => (
        <GroupItem key={n.group.id} node={n} reviewed={reviewed} tr={tr} byGroup={byGroup} />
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
