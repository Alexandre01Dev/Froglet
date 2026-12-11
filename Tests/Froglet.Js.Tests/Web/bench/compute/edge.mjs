// The compute bench in Edge (or Chrome): node edge.mjs <folder holding bench.js> [n] [rounds] [browser.exe]
// Builds nothing: run `frog build --target web bench.flet -o out` first. Serves the folder, opens a headless
// browser over the DevTools protocol, imports bench.js and prints what run(n, rounds) prints.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
const [dir, n = '2000', rounds = '10', exe = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'] = process.argv.slice(2);
const server = http.createServer((req, res) => {
  const file = path.join(dir, decodeURIComponent(new URL(req.url, 'http://x').pathname));
  if (!fs.existsSync(file) || fs.statSync(file).isDirectory()) { res.writeHead(200, { 'content-type': 'text/html' }); res.end('<!doctype html><title>bench</title>'); return; }
  res.writeHead(200, { 'content-type': file.endsWith('.js') ? 'text/javascript' : 'application/octet-stream' });
  fs.createReadStream(file).pipe(res);
}).listen(0);
const port = server.address().port;
const debug = 9400 + Math.floor(Math.random() * 400);
const profile = fs.mkdtempSync(path.join(process.env.FROG_BENCH_TMP || dir, 'edge-'));
const browser = spawn(exe, ['--headless=new', `--remote-debugging-port=${debug}`, `--user-data-dir=${profile}`, '--no-first-run', 'about:blank'], { stdio: 'ignore' });
// Close Edge and its children on every exit (normal end, error, Ctrl+C): kill() alone leaves the children running.
{ const { spawnSync } = await import('node:child_process');
  // Edge's spawned process is a launcher that exits at once: the browser is found by its profile, not by its parent.
  const killTree = () => { try { spawnSync('powershell', ['-NoProfile', '-Command', `Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -like '*${profile}*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }`], { stdio: 'ignore' }); } catch {} };
  globalThis.killEdge = killTree; process.on('exit', killTree); process.on('SIGINT', () => process.exit(130)); process.on('SIGTERM', () => process.exit(143));
  process.on('uncaughtException', e => { console.error(e); process.exit(1); }); process.on('unhandledRejection', e => { console.error(e); process.exit(1); }); }

const sleep = ms => new Promise(r => setTimeout(r, ms));
let targets = [];
for (let i = 0; i < 100 && !targets.length; i++) { try { targets = (await (await fetch(`http://127.0.0.1:${debug}/json`)).json()).filter(t => t.type === 'page'); } catch {} await sleep(100); }
const ws = new WebSocket(targets[0].webSocketDebuggerUrl);
await new Promise(r => ws.onopen = r);
let id = 0; const pending = new Map(); const lines = [];
ws.onmessage = m => { const d = JSON.parse(m.data); if (d.id && pending.has(d.id)) { pending.get(d.id)(d); pending.delete(d.id); }
  else if (d.method === 'Runtime.consoleAPICalled') lines.push(d.params.args.map(a => a.value ?? a.description).join(' ')); };
const send = (method, params = {}) => new Promise(r => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });
await send('Runtime.enable'); await send('Page.enable');
await send('Page.navigate', { url: `http://127.0.0.1:${port}/` }); await sleep(500);
const version = (await send('Runtime.evaluate', { expression: 'navigator.userAgent', returnByValue: true })).result.result.value;
const r = await send('Runtime.evaluate', { expression: `import('/bench.js').then(m => { m.run(${+n}, ${+rounds}); return 'ok'; }, e => String(e))`, awaitPromise: true, returnByValue: true, timeout: 600000 });
console.log(version.match(/Edg\/[\d.]+|Chrome\/[\d.]+/)?.[0] ?? version);
console.log(lines.join('\n') || JSON.stringify(r));
ws.close(); killEdge(); server.close();
await sleep(500); try { fs.rmSync(profile, { recursive: true, force: true }); } catch {}
