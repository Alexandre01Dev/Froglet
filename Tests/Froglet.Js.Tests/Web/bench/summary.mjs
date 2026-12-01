import fs from "node:fs"; import zlib from "node:zlib";
const r = JSON.parse(fs.readFileSync("results.json", "utf8"));
const med = a => { const s = [...a].sort((x, y) => x - y), m = s.length >> 1; return s.length % 2 ? s[m] : (s[m - 1] + s[m]) / 2; };
const gz = f => zlib.gzipSync(fs.readFileSync("site/" + f), { level: 9 }).length;
const files = { froglet: ["froglet.html", "froglet-page.js", "logic.js"], "froglet-min": ["min/froglet.html", "min/froglet-page.js", "min/logic.js"], vue: ["vue.html", "vue.js"], preact: ["preact.html", "preact.js"], svelte: ["svelte.html", "svelte.js"] };
console.log(r.ua, "isolated:", r.isolated, "rounds:", r.rounds, "clicks:", r.clicks);
const blankHeap = med(r.heap.blank), blankMem = r.memory.blank ? med(r.memory.blank) : 0;
const rows = {};
for (const k in files) {
  const js = files[k].filter(f => f.endsWith(".js"));
  rows[k] = {
    "JS raw B": js.reduce((a, f) => a + fs.statSync("site/" + f).size, 0), "JS gz B": js.reduce((a, f) => a + gz(f), 0),
    "page+JS gz B": files[k].reduce((a, f) => a + gz(f), 0),
    "TTI med ms": +med(r.tti[k]).toFixed(1), "TTI min ms": +Math.min(...r.tti[k]).toFixed(1),
    "click ms": +med(r.click[k].map(c => c.perClickMs)).toFixed(4), "click sync ms": +med(r.click[k].map(c => c.syncMs)).toFixed(4),
    "heap +KB": +((med(r.heap[k]) - blankHeap) / 1024).toFixed(1), "frame +KB": r.memory[k] ? +((med(r.memory[k]) - blankMem) / 1024).toFixed(1) : null,
    ok: r.click[k].every(c => c.ok)
  };
}
console.table(rows);
