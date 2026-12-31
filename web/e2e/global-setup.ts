import { spawn, spawnSync, type ChildProcess } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const webDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const committedFixture = path.resolve(webDir, '../fixtures/synthetic/viewer');

/** The throw-away copy of the fixture tree that the server serves. Edits and review progress are written there. */
export function dataRoot(): string {
  return process.env['PRTOOL_DATA_ROOT']!;
}
export const reviewsDir = () => path.join(dataRoot(), 'reviews');

/** Back to a clean slate: no review progress and no edited story copies. */
export function resetData(): void {
  fs.rmSync(reviewsDir(), { recursive: true, force: true });
  const stories = path.join(dataRoot(), 'stories');
  for (const f of fs.globSync('**/*.edit-*.json', { cwd: stories })) fs.rmSync(path.join(stories, f), { force: true });
}

function freePort(): Promise<number> {
  return new Promise((resolve, reject) => {
    const s = net.createServer();
    s.once('error', reject);
    s.listen(0, '127.0.0.1', () => {
      const { port } = s.address() as net.AddressInfo;
      s.close(() => resolve(port));
    });
  });
}

export interface TestServer {
  root: string;
  loginUrl: string;
  stop: () => Promise<void>;
}

/** A prtool server of its own on its own temp copy of the committed fixture: nothing it does can reach another test. */
export async function startServer(): Promise<TestServer> {
  if (!fs.existsSync(path.join(webDir, 'dist', 'index.html'))) {
    const r = spawnSync('npm', ['run', 'build'], { cwd: webDir, stdio: 'inherit' });
    if (r.status !== 0) throw new Error('npm run build failed');
  }
  // Serve a copy, so edits never touch the committed fixture. realpath: the server refuses a root reached through a link.
  const root = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'prtool-e2e-')));
  fs.cpSync(committedFixture, root, { recursive: true, filter: (src) => path.basename(src) !== 'reviews' });

  const port = await freePort();
  // Own process group, so teardown can stop `dotnet run` and the app it starts, and nothing else.
  const child: ChildProcess = spawn(
    'dotnet',
    ['run', '--no-build', '--project', '../src/PrTooling.Cli', '--', 'serve', '--root', root, '--port', String(port)],
    { cwd: webDir, detached: true, stdio: ['ignore', 'pipe', 'pipe'] },
  );
  const pid = child.pid;
  if (!pid) throw new Error('could not start prtool serve');

  const stop = async () => {
    try {
      process.kill(-pid, 'SIGTERM');
    } catch {
      /* already gone */
    }
    fs.rmSync(root, { recursive: true, force: true });
  };

  const url = await new Promise<string>((resolve, reject) => {
    let out = '';
    let err = '';
    const timer = setTimeout(() => reject(new Error(`prtool serve printed no login URL in 60s.\n${out}\n${err}`)), 60_000);
    const re = new RegExp(`http://127\\.0\\.0\\.1:${port}/\\?t=[A-Za-z0-9_-]+`);
    child.stdout?.on('data', (d: Buffer) => {
      out += d.toString();
      const m = re.exec(out);
      if (m) {
        clearTimeout(timer);
        resolve(m[0]);
      }
    });
    child.stderr?.on('data', (d: Buffer) => (err += d.toString()));
    child.once('exit', (code) => {
      clearTimeout(timer);
      reject(new Error(`prtool serve exited (${code}).\n${out}\n${err}`));
    });
  }).catch(async (e) => {
    await stop();
    throw e;
  });

  return { root, loginUrl: url, stop };
}

export default async function globalSetup(): Promise<() => Promise<void>> {
  const server = await startServer();
  process.env['PRTOOL_DATA_ROOT'] = server.root;
  process.env['PRTOOL_LOGIN_URL'] = server.loginUrl;
  return server.stop;
}
