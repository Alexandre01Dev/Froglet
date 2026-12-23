// BROWSER=<program> node speed.mjs <folder> [runs]
// Measures every <name>.vert, <name>.frag of <folder> against hand.vert, hand.frag there, in a browser of its own (a new
// profile, no window), and prints the table. BROWSER is a browser that takes Chromium's options.
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';

const folder = path.resolve(process.argv[2]), runs = Number(process.argv[3] ?? 5), here = import.meta.dirname;
const programs = fs.readdirSync(folder).filter(name => name.endsWith('.frag')).map(name => name.slice(0, -5)).sort();
if (!programs.includes('hand') || !process.env.BROWSER) {
  console.error('BROWSER=<program> node speed.mjs <folder with hand.vert, hand.frag> [runs]');
  process.exit(2);
}
const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'dew-speed-'));
const kinds = { '.html': 'text/html', '.json': 'application/json' };
let browser;

function end(code) {
  browser?.kill();
  server.close();
  setTimeout(() => {
    fs.rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    if (code === 0) table();
    process.exit(code);
  }, 800);
}

const server = http.createServer((request, answer) => {
  const name = path.basename(decodeURIComponent(request.url.split('?')[0]));
  if (request.url === '/done') {
    answer.end();
    end(0);
  } else if (request.url === '/programs') {
    answer.end(JSON.stringify(programs));
  } else if (request.url.startsWith('/save/')) {
    const parts = [];
    request.on('data', part => parts.push(part));
    request.on('end', () => {
      fs.writeFileSync(path.join(folder, name), Buffer.concat(parts));
      answer.end();
    });
  } else {
    const file = path.join(name === 'speed.html' ? here : folder, name);
    answer.statusCode = fs.existsSync(file) ? 200 : 404;
    answer.setHeader('content-type', kinds[path.extname(file)] ?? 'text/plain');
    answer.end(answer.statusCode === 200 ? fs.readFileSync(file) : '');
  }
}).listen(0, '127.0.0.1', () => {
  const page = `http://127.0.0.1:${server.address().port}/speed.html?run=0&runs=${runs}&salt=${Math.floor(Date.now() / 1000) % 900 + 50}`;
  const options = ['--headless=new', '--user-data-dir=' + profile, '--no-first-run', '--enable-gpu', '--ignore-gpu-blocklist',
    '--enable-webgl-draft-extensions', '--window-size=1400,1400'];
  browser = spawn(process.env.BROWSER, [...options, page], { stdio: 'ignore', env: { ...process.env, HOME: os.userInfo().homedir } });
});
setTimeout(() => {
  console.error('no answer after 10 minutes');
  end(1);
}, 600000).unref();

function middle(values) {
  return values.toSorted((x, y) => x - y)[values.length >> 1];
}

function table() {
  const said = Array.from({ length: runs }, (_, run) => JSON.parse(fs.readFileSync(path.join(folder, `run${run}.json`))));
  const wrong = said.find(run => run.error);
  if (wrong) {
    console.error(wrong.error);
    process.exitCode = 1;
    return;
  }
  console.log(`${os.cpus()[0].model}, ${os.type()} ${os.release()}; ${said[0].card}`);
  console.log(`${said[0].browser}`);
  console.log(`${said[0].triangles} triangles, ${said[0].pixels} pixels, ${runs} runs\n`);
  console.log('| Text | Most a channel differs | Compile and link | First picture | Card, one frame |');
  console.log('|---|---:|---:|---:|---:|');
  const rows = [['text', 'measure', 'median_ms', 'against_hand_percent', 'smallest_percent', 'largest_percent']];
  for (const name of [...programs, 'again']) {
    const cells = ['link', 'first', 'card_ms'].map(what => {
      const ratios = said.map(run => 100 * (run[what][name] / run[what].hand - 1)), time = middle(said.map(run => run[what][name]));
      const [low, high] = [Math.min(...ratios), Math.max(...ratios)], signed = x => (x < 0 ? '' : '+') + x.toFixed(1);
      rows.push([name, what === 'card_ms' ? 'card' : what, time.toFixed(4), middle(ratios).toFixed(2), low.toFixed(2), high.toFixed(2)]);
      const shown = `${time.toFixed(what === 'card_ms' ? 4 : 1)} ms`;
      return name === 'hand' ? shown : `${shown}, ${signed(middle(ratios))} % [${signed(low)} to ${signed(high)}]`;
    });
    console.log(`| ${name} | ${Math.max(...said.map(run => run.difference[name]))} | ${cells.join(' | ')} |`);
  }
  fs.writeFileSync(path.join(folder, 'speed.csv'), rows.map(row => row.join(',')).join('\n') + '\n');
}
