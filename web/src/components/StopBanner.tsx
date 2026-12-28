import type { StopBannerInfo } from './context';
import { Markdown } from './Markdown';
import { StopRangeButton } from './Ranges';

/**
 * The stop's note, drawn as a full-width row inside the code, right above the first marked line. It is not code:
 * it has no line number, cannot be selected or copied with the code, and is announced as a note.
 */
export function StopBanner({ info }: { info: StopBannerInfo }) {
  return (
    <div className={`stop-banner${info.open ? '' : ' collapsed'}`} role="note" aria-label={info.label}>
      <div className="stop-banner-head">
        <strong className="stop-banner-label">{info.label}</strong>
        {info.range && <StopRangeButton file={info.range.file} from={info.range.from} to={info.range.to} />}
        <button type="button" className="linkish" aria-expanded={info.open} onClick={info.toggle}>
          {info.open ? 'Hide' : 'Show'}
        </button>
      </div>
      {info.open && (
        <div className="stop-banner-body">
          <Markdown source={info.note} />
        </div>
      )}
    </div>
  );
}
