import { useMemo, useSyncExternalStore } from 'react';
import { IndexPage } from './components/IndexPage';
import { ReviewPage } from './components/ReviewPage';
import { Link } from './components/Link';
import { subscribeLocation, locationSnapshot } from './lib/nav';
import { parseRoute, storyPath } from './lib/route';

export function App() {
  const location = useSyncExternalStore(subscribeLocation, locationSnapshot, () => '/');
  const route = useMemo(() => {
    const q = location.indexOf('?');
    return q < 0 ? parseRoute(location) : parseRoute(location.slice(0, q), location.slice(q));
  }, [location]);
  if (route.kind === 'index') return <IndexPage />;
  if (route.kind === 'story' || route.kind === 'trail' || route.kind === 'file') {
    // One page per story: moving between its story, trail and file views keeps the loaded story and the tree.
    return <ReviewPage key={storyPath(route.ref)} storyRef={route.ref} route={route} />;
  }
  return (
    <main className="page-message">
      <h1>Page not found</h1>
      <p role="alert">{route.reason}</p>
      <p>
        <Link to="/">Back to the story list</Link>
      </p>
    </main>
  );
}
