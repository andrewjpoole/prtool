import type { ReactNode } from 'react';
import { buildFileTree, CLASS_ORDER, CLASS_TITLES, progressOf, type FileTreeDir, type GroupNode, type Model } from '../lib/model';
import { useMemo } from 'react';
import { Counts } from './MarkButton';
import { useActions } from './context';

interface RailProps {
  model: Model;
  reviewed: ReadonlySet<string>;
}

function RailLink({ target, children }: { target: string; children: ReactNode }) {
  const { scrollTo } = useActions();
  return (
    <button type="button" className="rail-link" onClick={() => scrollTo(target)}>
      {children}
    </button>
  );
}

function GroupItem({ node, reviewed }: { node: GroupNode; reviewed: ReadonlySet<string> }) {
  const p = progressOf(node.unitIds, reviewed);
  const label = (
    <>
      <RailLink target={`g-${node.index}`}>{node.group.title}</RailLink> <Counts done={p.done} total={p.total} />
    </>
  );
  if (node.children.length === 0) return <li>{label}</li>;
  return (
    <li>
      <details open>
        <summary>{label}</summary>
        <ul>
          {node.children.map((c) => (
            <GroupItem key={c.group.id} node={c} reviewed={reviewed} />
          ))}
        </ul>
      </details>
    </li>
  );
}

export function StoryRail({ model, reviewed }: RailProps) {
  return (
    <ul>
      {model.roots.map((n) => (
        <GroupItem key={n.group.id} node={n} reviewed={reviewed} />
      ))}
      {model.ungrouped.length > 0 && (
        <li>
          <RailLink target="g-ungrouped">Not in any group</RailLink> <span className="n">{model.ungrouped.length}</span>
        </li>
      )}
    </ul>
  );
}

function DirItem({ dir, reviewed, openAll, depth }: { dir: FileTreeDir; reviewed: ReadonlySet<string>; openAll: boolean; depth: number }) {
  const p = progressOf(dir.unitIds, reviewed);
  return (
    <li>
      <details open={openAll || depth < 1}>
        <summary>
          <span className="dir">{dir.label}</span> <Counts done={p.done} total={p.total} />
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
            <RailLink target={`f-${file.index}`}>{name}</RailLink> <span className="badge">{file.kind}</span> <Counts done={p.done} total={p.total} />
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
                <RailLink target={`c-${cls}`}>{CLASS_TITLES[cls]}</RailLink> <Counts done={p.done} total={p.total} />
              </summary>
              <ul>
                {files.map((f) => {
                  const fp = progressOf(
                    f.unitIds.filter((u) => inClass.has(u)),
                    reviewed,
                  );
                  return (
                    <li key={f.fileId}>
                      <RailLink target={`c-${cls}-${f.index}`}>{f.shownPath}</RailLink> <Counts done={fp.done} total={fp.total} />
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
