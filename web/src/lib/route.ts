import type { StoryRef } from './types';

export type Route = { kind: 'index' } | { kind: 'story'; ref: StoryRef } | { kind: 'unknown' };

const STORY = /^\/s\/([A-Za-z0-9][A-Za-z0-9._-]{0,99})\/([A-Za-z0-9][A-Za-z0-9._-]{0,99})\/([0-9]{1,9})\/([A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$/;

export function parseRoute(pathname: string): Route {
  if (pathname === '/' || pathname === '') return { kind: 'index' };
  const m = STORY.exec(pathname);
  if (m) {
    const [, owner, repo, number, file] = m;
    if (owner && repo && number && file) return { kind: 'story', ref: { owner, repo, number: Number(number), file } };
  }
  return { kind: 'unknown' };
}

export function storyPath(ref: StoryRef): string {
  return `/s/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}

export function apiStoryPath(ref: StoryRef): string {
  return `/api/story/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}

export function apiReviewPath(ref: StoryRef): string {
  return `/api/review/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}

export function apiEditPath(ref: StoryRef): string {
  return `/api/edit/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}

export function apiEditPreviewPath(ref: StoryRef): string {
  return `/api/edit-preview/${ref.owner}/${ref.repo}/${ref.number}/${ref.file}`;
}
