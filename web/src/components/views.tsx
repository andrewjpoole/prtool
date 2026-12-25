import type { ReactNode } from 'react';
import { CLASS_ORDER, CLASS_TITLES, progressOf, type GroupNode, type Model } from '../lib/model';
import type { Change } from '../lib/types';
import { Card } from './Card';
import { useActions } from './context';
import { Markdown } from './Markdown';
import { GroupMenu } from './GroupMenu';
import { Counts, MarkButton } from './MarkButton';

export interface ViewProps {
  model: Model;
  reviewed: ReadonlySet<string>;
  hide: boolean;
  expandedOf: (changeId: string, unitId: string) => boolean;
  focusKey: string | null;
  editing: boolean;
  selected: ReadonlySet<string>;
  pending: ReadonlySet<string>;
}

function cardsFor(props: ViewProps, scope: string, changes: Iterable<Change>): ReactNode[] {
  const { model, reviewed, hide, expandedOf, focusKey, editing, selected, pending } = props;
  const out: ReactNode[] = [];
  for (const change of changes) {
    const unit = model.unitById.get(change.hunkRef);
    if (!unit) continue;
    const isReviewed = reviewed.has(unit.id);
    if (hide && isReviewed) continue;
    const cardKey = `${scope}/${change.id}`;
    out.push(
      <Card
        key={cardKey}
        cardKey={cardKey}
        change={change}
        unit={unit}
        reviewed={isReviewed}
        expanded={expandedOf(change.id, unit.id)}
        focused={focusKey === cardKey}
        editing={editing}
        selected={selected.has(change.id)}
        pending={pending.has(change.id)}
      />,
    );
  }
  return out;
}

function changesOfUnits(model: Model, unitIds: readonly string[]): Change[] {
  return unitIds.flatMap((id) => model.changesByUnit.get(id) ?? []);
}

export function Empty({ hide, children }: { hide: boolean; children?: ReactNode }) {
  return <p className="muted empty">{hide ? 'Everything here is reviewed (hidden).' : (children ?? 'Nothing to show.')}</p>;
}

/* ---------- Story ---------- */

function GroupSection({ node, props }: { node: GroupNode; props: ViewProps }) {
  const actions = useActions();
  const { model, reviewed, hide } = props;
  const g = node.group;
  const p = progressOf(node.unitIds, reviewed);
  if (hide && p.complete) return null;
  const level = Math.min(node.depth, 3) + 2;
  const Tag = `h${level}` as 'h2' | 'h3' | 'h4' | 'h5';
  const why = g.rationale ?? g.summary;
  const own = (g.changeIds ?? []).flatMap((id) => {
    const c = model.changeById.get(id);
    return c ? [c] : [];
  });
  return (
    <section className="group" id={`g-${node.index}`} tabIndex={-1} aria-labelledby={`g-${node.index}-h`}>
      <div className="section-head">
        <Tag id={`g-${node.index}-h`}>{g.title}</Tag>
        <Counts done={p.done} total={p.total} />
        <span className="spacer" />
        {props.editing && <GroupMenu groupId={g.id} title={g.title} />}
        <MarkButton complete={p.complete} empty={p.total === 0} locked={actions.locked} what="group" onToggle={(to) => actions.mark('group', g.id, to)} />
      </div>
      {why && <Markdown source={why} className="why" />}
      {cardsFor(props, g.id, own)}
    </section>
  );
}

export function StoryView(props: ViewProps) {
  const { model, hide } = props;
  return (
    <>
      {model.groupsInOrder.map((n) => (
        <GroupSection key={n.group.id} node={n} props={props} />
      ))}
      {model.ungrouped.length > 0 && (
        <section className="group" id="g-ungrouped" tabIndex={-1} aria-labelledby="g-ungrouped-h">
          <div className="section-head">
            <h2 id="g-ungrouped-h">Not in any group</h2>
          </div>
          {cardsFor(props, 'ungrouped', model.ungrouped)}
        </section>
      )}
      {model.groupsInOrder.length === 0 && model.ungrouped.length === 0 && <Empty hide={hide}>This story has no groups.</Empty>}
    </>
  );
}

/* ---------- Files ---------- */

export function FilesView(props: ViewProps) {
  const actions = useActions();
  const { model, reviewed, hide } = props;
  return (
    <>
      {model.files.map((f) => {
        const p = progressOf(f.unitIds, reviewed);
        if (hide && p.complete) return null;
        return (
          <section className="file" id={`f-${f.index}`} key={f.fileId} tabIndex={-1} aria-label={f.shownPath}>
            <div className="section-head file-head">
              <h2 className="path">{f.shownPath}</h2>
              <span className="badge">{f.kind}</span>
              <Counts done={p.done} total={p.total} />
              <span className="spacer" />
              <MarkButton complete={p.complete} locked={actions.locked} what="file" onToggle={(to) => actions.mark('file', f.fileId, to)} />
            </div>
            {cardsFor(props, 'f', changesOfUnits(model, f.unitIds))}
          </section>
        );
      })}
      {model.files.length === 0 && <Empty hide={hide}>This story has no changes.</Empty>}
    </>
  );
}

/* ---------- Category ---------- */

export function CategoryView(props: ViewProps) {
  const actions = useActions();
  const { model, reviewed, hide } = props;
  return (
    <>
      {CLASS_ORDER.map((cls, rank) => {
        const ids = model.classUnits[rank] ?? [];
        const inClass = new Set(ids);
        const p = progressOf(ids, reviewed);
        const files = model.files.filter((f) => f.unitIds.some((u) => inClass.has(u)));
        return (
          <section className="category" id={`c-${cls}`} key={cls} tabIndex={-1} aria-labelledby={`c-${cls}-h`}>
            <div className="section-head">
              <h2 id={`c-${cls}-h`}>
                <span className={`cls ${cls}`}>{CLASS_TITLES[cls]}</span>
              </h2>
              <Counts done={p.done} total={p.total} />
              <span className="spacer" />
              <MarkButton complete={p.complete} empty={p.total === 0} locked={actions.locked} what={CLASS_TITLES[cls]} onToggle={(to) => actions.mark('class', cls, to)} />
            </div>
            {hide && p.complete && <Empty hide />}
            {files.map((f) => {
              const fileUnits = f.unitIds.filter((u) => inClass.has(u));
              if (hide && progressOf(fileUnits, reviewed).complete) return null;
              return (
                <div className="cat-file" id={`c-${cls}-${f.index}`} key={f.fileId} tabIndex={-1}>
                  <div className="cat-file-head path">{f.shownPath}</div>
                  {cardsFor(props, `c-${cls}`, changesOfUnits(model, fileUnits))}
                </div>
              );
            })}
            {ids.length === 0 && <p className="muted empty">No changes in this category.</p>}
          </section>
        );
      })}
    </>
  );
}
