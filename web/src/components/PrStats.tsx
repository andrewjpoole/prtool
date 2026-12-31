import { useId, useMemo, useState } from 'react';
import { CLASS_TITLES, type Model } from '../lib/model';
import { KEY_STATS_DEPTH, KEY_STATS_OPEN, readPref, writePref } from '../lib/prefs';
import { computeStats, parseStatDepth, sortRows, STAT_CLASSES, STAT_DEPTHS, type SortKey, type StatDepth, type StatRow } from '../lib/stats';

const nf = new Intl.NumberFormat('en-GB');

/** Where the change is: lines changed per directory and class. Worked out here from the story payload, nothing new from the server. */
export function PrStats({ model }: { model: Model }) {
  const id = useId();
  const [open, setOpen] = useState(() => readPref(KEY_STATS_OPEN) !== '0');
  const [depth, setDepth] = useState<StatDepth>(() => parseStatDepth(readPref(KEY_STATS_DEPTH)));
  const [sort, setSort] = useState<{ key: SortKey; dir: 'asc' | 'desc' }>({ key: 'total', dir: 'desc' });
  const stats = useMemo(() => computeStats(model.units, model.changesByUnit, depth), [model, depth]);
  const rows = useMemo(() => sortRows(stats.rows, sort.key, sort.dir), [stats, sort]);

  const toggle = () => {
    setOpen(!open);
    writePref(KEY_STATS_OPEN, open ? '0' : '1');
  };
  const changeDepth = (d: StatDepth) => {
    setDepth(d);
    writePref(KEY_STATS_DEPTH, String(d));
  };
  const sortBy = (key: SortKey) => setSort((s) => (s.key === key ? { key, dir: s.dir === 'desc' ? 'asc' : 'desc' } : { key, dir: key === 'dir' ? 'asc' : 'desc' }));
  const head = (key: SortKey, label: string, cls?: string, numeric = true) => (
    <th scope="col" className={`${numeric ? 'num' : ''} ${cls ?? ''}`.trim()} aria-sort={sort.key === key ? (sort.dir === 'asc' ? 'ascending' : 'descending') : 'none'}>
      <button type="button" className="stats-sort" onClick={() => sortBy(key)}>
        {cls && <span className={`stats-chip ${cls}`} aria-hidden="true" />}
        {label}
        <span aria-hidden="true" className="stats-arrow">{sort.key === key ? (sort.dir === 'asc' ? ' ▲' : ' ▼') : ''}</span>
      </button>
    </th>
  );
  const cells = (r: StatRow) => (
    <>
      {STAT_CLASSES.map((c) => (
        <td key={c} className="num">{nf.format(r.lines[c])}</td>
      ))}
      {stats.hasUnclassed && <td className="num">{nf.format(r.unclassed)}</td>}
      <td className="num">{nf.format(r.total)}</td>
      <td className="num">{nf.format(r.files)}</td>
    </>
  );

  return (
    <section className="stats" aria-label="PR stats">
      <div className="stats-head">
        <button type="button" className="stats-toggle" aria-expanded={open} aria-controls={id} onClick={toggle}>
          <span aria-hidden="true">{open ? '▾' : '▸'}</span> PR stats
        </button>
        <span className="muted stats-sum">
          {nf.format(stats.totalRow.total)} lines changed in {nf.format(stats.totalRow.files)} {stats.totalRow.files === 1 ? 'file' : 'files'}
        </span>
        {open && (
          <label className="stats-depth">
            Depth{' '}
            <select value={depth} onChange={(e) => changeDepth(parseStatDepth(e.target.value))}>
              {STAT_DEPTHS.map((d) => (
                <option key={d} value={d}>
                  {d}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
      <div id={id} hidden={!open}>
        {rows.length === 0 ? (
          <p className="muted">No changed files.</p>
        ) : (
          <div className="stats-scroll" tabIndex={0} role="group" aria-label="PR stats table (scrollable)">
          <table className="stats-table">
            <caption className="sr-only">Lines changed per directory, by class of change</caption>
            <thead>
              <tr>
                {head('dir', 'Dir', undefined, false)}
                {STAT_CLASSES.map((c) => head(c, CLASS_TITLES[c], c))}
                {stats.hasUnclassed && head('unclassed', 'Unclassed')}
                {head('total', 'Lines')}
                {head('files', 'Files')}
                <th scope="col" className="num">
                  Share
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.dir}>
                  <th scope="row" className="dir">
                    <code>{r.dir === '(root)' ? r.dir : `${r.dir}/`}</code>
                  </th>
                  {cells(r)}
                  <td className="num">
                    <div className="share-in">
                      <span className="stats-bar" aria-hidden="true" ref={(el) => el?.style.setProperty('--w', `${r.share}%`)} />
                      <span>{r.pct}</span>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th scope="row">Total</th>
                {cells(stats.totalRow)}
                <td className="num">{stats.totalRow.pct}</td>
              </tr>
            </tfoot>
          </table>
          </div>
        )}
      </div>
    </section>
  );
}
