#!/usr/bin/env node
// Throwaway LSP spike harness (docs/experiments/lsp-spike.md). Not part of the solution, CI or the shipped tool.
// Usage: node spike.mjs --server roslyn|csharp-ls|tsls --root <dir> --sites <sites.json> [--solution <file>] [--out <file>] [--passes 2]
// Drives one language server over stdio JSON-RPC with a scrubbed environment, against public code only.
import { spawn, execFileSync } from "node:child_process";
import { readFileSync, writeFileSync, mkdtempSync, existsSync } from "node:fs";
import { tmpdir, homedir } from "node:os";
import { join, basename, resolve, dirname } from "node:path";
import { pathToFileURL, fileURLToPath } from "node:url";

const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => (v.startsWith("--") ? [...a, [v.slice(2), all[i + 1]]] : a), []));
const here = dirname(fileURLToPath(import.meta.url));
const lspHome = resolve(here, "../lsp");
const root = resolve(args.root);
const sites = JSON.parse(readFileSync(resolve(args.sites), "utf8"));
const passes = Number(args.passes ?? 2);
const server = args.server;
const coldLimitMs = Number(args["cold-limit-ms"] ?? 600000);
const sandboxHome = mkdtempSync(join(tmpdir(), "lsp-spike-home-"));

// Scrubbed environment: no tokens, HOME is empty. NuGet packages are read from the real cache (no network use is intended).
const dotnetRoot = process.env.DOTNET_ROOT ?? join(homedir(), ".dotnet");
const env = {
  PATH: [dirname(process.execPath), dotnetRoot, "/usr/bin", "/bin", "/usr/sbin", "/sbin"].join(":"),
  HOME: sandboxHome,
  TMPDIR: sandboxHome,
  DOTNET_ROOT: dotnetRoot,
  DOTNET_CLI_TELEMETRY_OPTOUT: "1",
  DOTNET_NOLOGO: "1",
  DOTNET_ROLL_FORWARD: "Major",
  NUGET_PACKAGES: join(homedir(), ".nuget", "packages"),
};

function command() {
  switch (server) {
    case "roslyn":
    case "roslyn-new": {
      const dir = join(lspHome, `${server}/content/LanguageServer/osx-arm64`);
      return { file: join(dotnetRoot, "dotnet"), argv: [join(dir, "Microsoft.CodeAnalysis.LanguageServer.dll"), "--logLevel", "Information", "--extensionLogDirectory", join(sandboxHome, "logs"), "--stdio"] };
    }
    case "csharp-ls":
      return { file: join(lspHome, "csharp-ls/csharp-ls"), argv: args.solution ? ["--solution", resolve(args.solution)] : [] };
    case "tsls":
      return { file: process.execPath, argv: [join(lspHome, "ts/node_modules/typescript-language-server/lib/cli.mjs"), "--stdio"] };
    default:
      throw new Error("unknown --server");
  }
}

const cmd = command();
const started = performance.now();
const child = spawn(cmd.file, cmd.argv, { cwd: root, env, stdio: ["pipe", "pipe", "pipe"] });
let stderrTail = "";
child.stderr.on("data", (d) => (stderrTail = (stderrTail + d.toString()).slice(-4000)));
child.on("error", (e) => { console.error("spawn failed:", e.message); process.exit(3); });

let buffer = Buffer.alloc(0);
let nextId = 1;
const pending = new Map();
const notifications = [];
child.stdout.on("data", (chunk) => {
  buffer = Buffer.concat([buffer, chunk]);
  for (;;) {
    const headerEnd = buffer.indexOf("\r\n\r\n");
    if (headerEnd < 0) return;
    const m = /Content-Length: (\d+)/i.exec(buffer.subarray(0, headerEnd).toString());
    const length = Number(m[1]);
    if (buffer.length < headerEnd + 4 + length) return;
    const message = JSON.parse(buffer.subarray(headerEnd + 4, headerEnd + 4 + length).toString("utf8"));
    buffer = buffer.subarray(headerEnd + 4 + length);
    onMessage(message);
  }
});

function send(message) {
  const body = Buffer.from(JSON.stringify({ jsonrpc: "2.0", ...message }), "utf8");
  child.stdin.write(`Content-Length: ${body.length}\r\n\r\n`);
  child.stdin.write(body);
}

function onMessage(m) {
  if (m.id !== undefined && m.method) {
    // Server-to-client request: minimal answers.
    const result = m.method === "workspace/configuration" ? (m.params.items ?? []).map(() => null) : null;
    send({ id: m.id, result });
  } else if (m.id !== undefined) {
    const p = pending.get(m.id);
    pending.delete(m.id);
    if (p) m.error ? p.reject(Object.assign(new Error(m.error.message), { code: m.error.code })) : p.resolve(m.result);
  } else if (m.method) {
    notifications.push({ method: m.method, at: performance.now() - started });
    if (m.method === "workspace/projectInitializationComplete") projectsReady = performance.now() - started;
  }
}
let projectsReady = null;

function request(method, params, timeoutMs = 60000) {
  const id = nextId++;
  return new Promise((resolveRequest, reject) => {
    const timer = setTimeout(() => { pending.delete(id); reject(new Error(`timeout ${method}`)); }, timeoutMs);
    pending.set(id, { resolve: (v) => { clearTimeout(timer); resolveRequest(v); }, reject: (e) => { clearTimeout(timer); reject(e); } });
    send({ id, method, params });
  });
}
const notify = (method, params) => send({ method, params });

function percentile(sorted, p) {
  if (sorted.length === 0) return null;
  return Math.round(sorted[Math.min(sorted.length - 1, Math.ceil((p / 100) * sorted.length) - 1)] * 10) / 10;
}

function languageId(path) { return path.endsWith(".ts") ? "typescript" : "csharp"; }

function locate(site) {
  const path = resolve(root, site.file);
  const lines = readFileSync(path, "utf8").split("\n");
  let seen = 0;
  for (let i = 0; i < lines.length; i++) {
    if (lines[i].includes(site.needle) && ++seen === (site.occurrence ?? 1)) {
      const at = lines[i].indexOf(site.needle) + site.needle.indexOf(site.token ?? site.needle);
      return { path, line: i, character: at };
    }
  }
  throw new Error(`needle not found: ${site.id}`);
}

function flatten(result) {
  if (!result) return [];
  const list = Array.isArray(result) ? result : [result];
  return list.map((r) => r.uri ?? r.targetUri ?? r.from?.uri ?? r.to?.uri).filter(Boolean);
}

let fallbackUsed = false;
async function query(site, position) {
  const textDocument = { uri: pathToFileURL(position.path).href };
  const p = { textDocument, position: { line: position.line, character: position.character } };
  switch (site.kind) {
    case "definition": return flatten(await request("textDocument/definition", p));
    case "references": return flatten(await request("textDocument/references", { ...p, context: { includeDeclaration: false } }));
    case "implementation": return flatten(await request("textDocument/implementation", p));
    case "incoming": {
      let items;
      try {
        items = await request("textDocument/prepareCallHierarchy", p);
      } catch (e) {
        if (!args["fallback-refs"] || !/No method by the name/.test(e.message)) throw e;
        fallbackUsed = true;
        return flatten(await request("textDocument/references", { ...p, context: { includeDeclaration: false } }));
      }
      if (!items || items.length === 0) return [];
      return flatten(await request("callHierarchy/incomingCalls", { item: items[0] }));
    }
    default: throw new Error("bad kind");
  }
}

const result = { server, root, cmd: [basename(cmd.file), ...cmd.argv.map((a) => (a.startsWith("/") ? basename(a) : a))], sites: sites.length, passes: [] };
let exitCode = 0;
try {
  const init = await request("initialize", {
    processId: process.pid,
    rootUri: pathToFileURL(root).href,
    workspaceFolders: [{ uri: pathToFileURL(root).href, name: basename(root) }],
    capabilities: {
      general: { positionEncodings: ["utf-16"] },
      workspace: { configuration: true, workspaceFolders: true },
      textDocument: {
        synchronization: {},
        definition: { linkSupport: true },
        references: {},
        implementation: { linkSupport: true },
        callHierarchy: { dynamicRegistration: false },
      },
      window: { workDoneProgress: true },
    },
  }, 120000);
  result.initializeMs = Math.round(performance.now() - started);
  result.capabilities = Object.fromEntries(["definitionProvider", "referencesProvider", "implementationProvider", "callHierarchyProvider"].map((k) => [k, Boolean(init.capabilities?.[k])]));
  result.serverInfo = init.serverInfo ?? null;
  notify("initialized", {});
  if (server.startsWith("roslyn") && args.solution) notify("solution/open", { solution: pathToFileURL(resolve(args.solution)).href });
  if (server.startsWith("roslyn") && !args.solution) notify("project/open", { projects: [] });

  const opened = new Set();
  const open = (path) => {
    if (opened.has(path)) return;
    opened.add(path);
    notify("textDocument/didOpen", { textDocument: { uri: pathToFileURL(path).href, languageId: languageId(path), version: 1, text: readFileSync(path, "utf8") } });
  };

  // Cold start: spawn until the first site answers with its expected result (polled once a second).
  const first = sites[0];
  const firstPos = locate(first);
  open(firstPos.path);
  let coldMs = null;
  while (performance.now() - started < coldLimitMs) {
    try {
      const r = await query(first, firstPos);
      if (r.length > 0 && (first.expect ?? []).every((e) => r.some((u) => decodeURIComponent(basename(u)) === e))) { coldMs = Math.round(performance.now() - started); break; }
    } catch (e) { /* not ready */ }
    await new Promise((r) => setTimeout(r, 1000));
  }
  result.coldStartMs = coldMs;
  result.projectsReadyMs = projectsReady === null ? null : Math.round(projectsReady);
  if (coldMs === null) throw new Error("cold start limit reached without an answer");

  for (let pass = 1; pass <= passes; pass++) {
    const timings = [];
    const rows = [];
    for (const site of sites) {
      const pos = locate(site);
      open(pos.path);
      const t0 = performance.now();
      let hits = [];
      let error = null;
      fallbackUsed = false;
      try { hits = await query(site, pos); } catch (e) { error = e.message; }
      const ms = performance.now() - t0;
      timings.push(ms);
      const names = [...new Set(hits.map((u) => decodeURIComponent(basename(u))))];
      const expected = site.expect ?? [];
      const ok = !error && expected.every((e) => names.includes(e)) && (expected.length > 0 || hits.length > 0);
      rows.push({ id: site.id, kind: site.kind, ms: Math.round(ms), hits: hits.length, files: names.slice(0, 8), ok, error, di: Boolean(site.di), fallback: fallbackUsed });
    }
    const sorted = [...timings].sort((a, b) => a - b);
    result.passes.push({ pass, p50: percentile(sorted, 50), p95: percentile(sorted, 95), max: Math.round(sorted.at(-1)), resolved: rows.filter((r) => r.ok).length, resolvedDi: rows.filter((r) => r.ok && r.di).length, di: rows.filter((r) => r.di).length, rows });
  }
  const rss = treeRssMb(child.pid);
  result.rssMb = rss;
  await request("shutdown", null, 20000).catch(() => {});
  notify("exit", null);
} catch (e) {
  result.error = e.message;
  result.stderrTail = stderrTail.slice(-800);
  exitCode = 1;
}
setTimeout(() => child.kill("SIGKILL"), 3000).unref();
if (args.out) writeFileSync(resolve(args.out), JSON.stringify(result, null, 2));
console.log(JSON.stringify({ server, coldStartMs: result.coldStartMs, initializeMs: result.initializeMs, projectsReadyMs: result.projectsReadyMs, rssMb: result.rssMb, passes: result.passes.map(({ rows, ...p }) => p), error: result.error }, null, 1));
process.exit(exitCode);

function treeRssMb(pid) {
  try {
    // Sum of the server's process tree (the roslyn host starts build hosts).
    const out = execFileSync("ps", ["-A", "-o", "pid=,ppid=,rss="], { encoding: "utf8" });
    const rows = out.trim().split("\n").map((l) => l.trim().split(/\s+/).map(Number));
    const tree = new Set([pid]);
    for (let grew = true; grew;) { grew = false; for (const [p, pp] of rows) if (tree.has(pp) && !tree.has(p)) { tree.add(p); grew = true; } }
    return Math.round(rows.filter(([p]) => tree.has(p)).reduce((s, [, , r]) => s + r, 0) / 1024);
  } catch { return null; }
}
