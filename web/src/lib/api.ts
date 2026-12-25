import { apiEditPath, apiEditPreviewPath, apiReviewPath, apiStoryPath } from './route';
import type { ReviewResponse, Scope, StoryPayload, StoryRef } from './types';

export type ApiError =
  | { kind: 'not-found' }
  | { kind: 'forbidden' }
  | { kind: 'invalid'; violations: string[] }
  | { kind: 'refused'; message: string; violations: string[] }
  | { kind: 'server'; status: number; message: string }
  | { kind: 'network'; message: string };

export type ApiResult<T> = { ok: true; data: T } | { ok: false; error: ApiError };

async function readJson(response: Response): Promise<unknown> {
  try {
    return await response.json();
  } catch {
    return undefined;
  }
}

function field(body: unknown, name: string): unknown {
  return body && typeof body === 'object' ? (body as Record<string, unknown>)[name] : undefined;
}

export function classify(status: number, body: unknown): ApiError {
  if (status === 404) return { kind: 'not-found' };
  if (status === 403) return { kind: 'forbidden' };
  if (status === 422 && field(body, 'error') === 'refused') {
    const v = field(body, 'violations');
    const m = field(body, 'message');
    return {
      kind: 'refused',
      message: typeof m === 'string' && m ? m : 'The edit was refused.',
      violations: Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : [],
    };
  }
  if (status === 422 && field(body, 'error') === 'invalid') {
    const v = field(body, 'violations');
    const violations = Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : [];
    const message = field(body, 'message');
    if (violations.length === 0 && typeof message === 'string') violations.push(message);
    return { kind: 'invalid', violations };
  }
  const message = field(body, 'message');
  const error = field(body, 'error');
  return {
    kind: 'server',
    status,
    message: typeof message === 'string' ? message : typeof error === 'string' ? error : `HTTP ${status}`,
  };
}

async function request<T>(url: string, init?: RequestInit): Promise<ApiResult<T>> {
  let response: Response;
  try {
    response = await fetch(url, { credentials: 'same-origin', cache: 'no-store', ...init });
  } catch (e) {
    return { ok: false, error: { kind: 'network', message: e instanceof Error ? e.message : 'request failed' } };
  }
  const body = await readJson(response);
  if (!response.ok) return { ok: false, error: classify(response.status, body) };
  if (body === undefined) return { ok: false, error: { kind: 'server', status: response.status, message: 'the response was not JSON' } };
  return { ok: true, data: body as T };
}

export function fetchStories(): Promise<ApiResult<{ stories: StoryRef[] }>> {
  return request('/api/stories');
}

export function fetchStory(ref: StoryRef): Promise<ApiResult<StoryPayload>> {
  return request(apiStoryPath(ref));
}

export function postReview(ref: StoryRef, scope: Scope, key: string, to: boolean): Promise<ApiResult<ReviewResponse>> {
  return request(apiReviewPath(ref), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ scope, key, to }),
  });
}

export function postEdit(ref: StoryRef, ops: readonly unknown[]): Promise<ApiResult<{ file: string; note?: string }>> {
  return request(apiEditPath(ref), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ ops }),
  });
}

export function postEditPreview(ref: StoryRef, ops: readonly unknown[], signal?: AbortSignal): Promise<ApiResult<StoryPayload>> {
  return request(apiEditPreviewPath(ref), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ ops }),
    ...(signal ? { signal } : {}),
  });
}

export function describeError(error: ApiError): string {
  switch (error.kind) {
    case 'not-found':
      return 'Not found.';
    case 'forbidden':
      return 'Access refused. Open the login URL that `prtool serve` printed in this browser, then reload.';
    case 'invalid':
      return 'The story does not validate.';
    case 'refused':
      return error.message;
    case 'server':
      return `The server reported an error (${error.status}): ${error.message}`;
    case 'network':
      return `Could not reach the server: ${error.message}`;
  }
}
