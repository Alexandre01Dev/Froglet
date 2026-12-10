// A static server for the demo folder: node serve.mjs <folder> [port]
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
const [dir = '.', port = '7895'] = process.argv.slice(2);
const types = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.mjs': 'text/javascript', '.flet': 'text/plain; charset=utf-8', '.wasm': 'application/wasm' };
http.createServer((req, res) => {
  let p = decodeURIComponent(new URL(req.url, 'http://x').pathname);
  if (p === '/') p = '/index.html';
  const root = path.resolve(dir), file = path.join(root, p);
  if (!file.startsWith(root) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) { res.writeHead(404); res.end(); return; }
  res.writeHead(200, { 'content-type': types[path.extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' });
  fs.createReadStream(file).pipe(res);
}).listen(+port, '127.0.0.1', () => console.log(`http://127.0.0.1:${port}/`));
