import { useMemo, useSyncExternalStore } from 'react';
import { IndexPage } from './components/IndexPage';
import { ReviewPage } from './components/ReviewPage';
import { subscribeLocation, pathSnapshot } from './lib/nav';
import { parseRoute } from './lib/route';

export function App() {
  const path = useSyncExternalStore(subscribeLocation, pathSnapshot, () => '/');
  const route = useMemo(() => parseRoute(path), [path]);
  if (route.kind === 'index') return <IndexPage />;
  if (route.kind === 'story') {
    const { ref } = route;
    return <ReviewPage key={path} storyRef={ref} />;
  }
  return (
    <main className="page-message">
      <h1>Page not found</h1>
      <p>
        <a href="/">Back to the story list</a>
      </p>
    </main>
  );
}
