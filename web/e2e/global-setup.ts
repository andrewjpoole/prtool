import { spawn, spawnSync, type ChildProcess } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const webDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const reviewsDir = path.resolve(webDir, '../fixtures/synthetic/viewer/reviews');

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

export default async function globalSetup(): Promise<() => Promise<void>> {
  if (!fs.existsSync(path.join(webDir, 'dist', 'index.html'))) {
    const r = spawnSync('npm', ['run', 'build'], { cwd: webDir, stdio: 'inherit' });
    if (r.status !== 0) throw new Error('npm run build failed');
  }
  fs.rmSync(reviewsDir, { recursive: true, force: true });

  const port = await freePort();
  // Own process group, so teardown can stop `dotnet run` and the app it starts, and nothing else.
  const child: ChildProcess = spawn(
    'dotnet',
    ['run', '--no-build', '--project', '../src/PrTooling.Cli', '--', 'serve', '--root', '../fixtures/synthetic/viewer', '--port', String(port)],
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
    fs.rmSync(reviewsDir, { recursive: true, force: true });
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

  process.env['PRTOOL_LOGIN_URL'] = url;
  return stop;
}
