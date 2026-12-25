export type ViewName = 'story' | 'files' | 'cat';

export interface ViewState {
  view: ViewName;
  hide: boolean;
}

export const VIEWS: readonly ViewName[] = ['story', 'files', 'cat'];

export function parseQuery(search: string): ViewState {
  const params = new URLSearchParams(search);
  const v = params.get('view');
  const view = VIEWS.find((x) => x === v) ?? 'story';
  return { view, hide: params.get('hide') === '1' };
}

/** Only non-default values are written, so the plain URL stays the story view with nothing hidden. */
export function buildQuery(state: ViewState): string {
  const params = new URLSearchParams();
  if (state.view !== 'story') params.set('view', state.view);
  if (state.hide) params.set('hide', '1');
  const s = params.toString();
  return s ? `?${s}` : '';
}
