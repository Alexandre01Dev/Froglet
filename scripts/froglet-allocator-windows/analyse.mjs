// Compares the native column of suite-r<N>-malloc.md with suite-r<N>-<other>.md (suite.ps1), with the hand-written C
// as the noise floor, and the peak working sets of their logs. node analyse.mjs <out> [other] [rounds]
import fs from "node:fs";
import path from "node:path";

const dir = process.argv[2];
const rounds = Array.from({ length: Number.parseInt(process.argv[4] ?? "3", 10) }, (_, i) => i + 1);
const other = process.argv[3] ?? "mimalloc";
const allocs = ["malloc", other];

function parseReport(file) {
  const text = fs.readFileSync(file, "utf8");
  const kernels = {};
  let current = null;
  for (const line of text.split(/\r?\n/)) {
    const h = line.match(/^#### (\S+)/);
    if (h) { current = h[1]; kernels[current] = {}; continue; }
    if (!current || !line.startsWith("| ")) continue;
    const cells = line.split("|").map((c) => c.trim());
    const column = cells[1];
    const time = cells[2]?.match(/^([\d.,]+) \(([\d.,]+)–([\d.,]+)\)/);
    if (!time) continue;
    const num = (s) => Number.parseFloat(s.replace(/,/g, ""));
    const entry = { median: num(time[1]), lo: num(time[2]), hi: num(time[3]), allocated: cells[5] ?? "" };
    if (column === "Froglet native C") kernels[current].native = entry;
    else if (column.startsWith("C by hand") && !kernels[current].hand) kernels[current].hand = { ...entry, label: column };
  }
  return kernels;
}

function parseRss(file) {
  const out = {};
  if (!fs.existsSync(file)) return out;
  for (const line of fs.readFileSync(file, "utf8").split(/\r?\n/)) {
    const [label, column, kib] = line.split("\t");
    if (!kib) continue;
    const key = `${label}\t${column}`;
    (out[key] ??= []).push(Number.parseInt(kib, 10));
  }
  return out;
}

const median = (a) => { const s = [...a].sort((x, y) => x - y); const n = s.length; return n % 2 ? s[(n - 1) / 2] : (s[n / 2 - 1] + s[n / 2]) / 2; };
const geomean = (a) => Math.exp(a.reduce((s, x) => s + Math.log(x), 0) / a.length);
const f3 = (x) => x.toFixed(3);

const data = {};
const rss = {};
for (const r of rounds) for (const a of allocs) {
  data[`${r}-${a}`] = parseReport(path.join(dir, `suite-r${r}-${a}.md`));
  rss[`${r}-${a}`] = parseRss(path.join(dir, `suite-r${r}-${a}-rss.log`));
}

const names = Object.keys(data["1-malloc"]).filter((k) => data["1-malloc"][k].native);
const rows = [];
const nativeRatios = [], handRatios = [], vsCRatios = [], peakRatios = [];
for (const k of names) {
  const nr = [], hr = [], vr = [], pr = [];
  let ok = true;
  for (const r of rounds) {
    const m = data[`${r}-malloc`][k], mi = data[`${r}-${other}`][k];
    if (!m?.native || !mi?.native) { ok = false; break; }
    nr.push(mi.native.median / m.native.median);
    if (m.hand && mi.hand) {
      hr.push(mi.hand.median / m.hand.median);
      vr.push((mi.native.median / mi.hand.median) / (m.native.median / m.hand.median));
    }
    const pm = rss[`${r}-malloc`][`${k}\tFroglet native C`], pmi = rss[`${r}-${other}`][`${k}\tFroglet native C`];
    if (pm && pmi) pr.push(median(pmi) / median(pm));
  }
  if (!ok) continue;
  const mT = rounds.map((r) => data[`${r}-malloc`][k].native.median);
  const miT = rounds.map((r) => data[`${r}-${other}`][k].native.median);
  const pM = rounds.flatMap((r) => rss[`${r}-malloc`][`${k}\tFroglet native C`] ?? []);
  const pMi = rounds.flatMap((r) => rss[`${r}-${other}`][`${k}\tFroglet native C`] ?? []);
  nativeRatios.push(median(nr));
  if (hr.length) handRatios.push(median(hr));
  if (vr.length) vsCRatios.push(median(vr));
  if (pr.length) peakRatios.push(median(pr));
  rows.push({
    k, mT: median(mT), miT: median(miT), nr, hr, vr,
    allocM: data["1-malloc"][k].native.allocated, allocMi: data[`1-${other}`][k].native.allocated,
    pM: pM.length ? median(pM) : null, pMi: pMi.length ? median(pMi) : null,
  });
}

const lines = [];
lines.push(`| Kernel | malloc (ms) | ${other} (ms) | ${other} / malloc (3 rounds) | hand C, same ratio (noise) | Allocated / pass (malloc · ${other}) | Peak WS KiB (malloc · ${other}) |`);
lines.push("|---|---:|---:|---:|---:|---|---:|");
for (const r of rows) {
  const span = (a) => a.length ? `${f3(median(a))} (${f3(Math.min(...a))}–${f3(Math.max(...a))})` : "—";
  lines.push(`| \`${r.k}\` | ${r.mT.toPrecision(3)} | ${r.miT.toPrecision(3)} | ${span(r.nr)} | ${span(r.hr)} | ${r.allocM} · ${r.allocMi} | ${r.pM ?? "—"} · ${r.pMi ?? "—"} |`);
}
lines.push("");
lines.push(`Kernels: ${rows.length}. Geometric mean of the per-kernel medians, ${other} / malloc: native **${f3(geomean(nativeRatios))}**; ` +
  `hand-written C (does not use the runtime's allocator: the noise floor) ${f3(geomean(handRatios))}; ` +
  `native relative to hand C (each run against its own hand C) ${f3(geomean(vsCRatios))}; peak working set ${peakRatios.length ? f3(geomean(peakRatios)) : "—"}.`);
const faster = rows.filter((r) => median(r.nr) < 0.95).map((r) => `${r.k} ${f3(median(r.nr))}`);
const slower = rows.filter((r) => median(r.nr) > 1.05).map((r) => `${r.k} ${f3(median(r.nr))}`);
lines.push("");
lines.push(`${other} faster by more than 5 %: ${faster.join(", ") || "none"}.`);
lines.push(`${other} slower by more than 5 %: ${slower.join(", ") || "none"}.`);
console.log(lines.join("\n"));
