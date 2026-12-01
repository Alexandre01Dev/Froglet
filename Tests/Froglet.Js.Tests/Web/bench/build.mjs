// Builds the counter bench in site/: the same counter in Vue, Preact and Svelte (esbuild --minify, production builds),
// next to the Froglet counter as frog build --target web wrote it (the folder given, default ../out) and the same
// Froglet files minified by esbuild. Run it from a copy of this folder outside the repository (npm install there).
//   node build.mjs <froglet web build folder>; node serve.mjs site 8766;
//   open http://localhost:8766/harness.html in Chromium started with --enable-precise-memory-info --js-flags=--expose-gc;
//   node summary.mjs
import * as esbuild from "esbuild";
import { compile } from "svelte/compiler";
import fs from "node:fs";
import zlib from "node:zlib";

const froglet = process.argv[2] || "../out";
const page = fs.readFileSync(`${froglet}/index.html`, "utf8");
const style = page.match(/<style>[\s\S]*?<\/style>/)[0];
// The same probe in every page: when the first state shows (Count: 0), in ms since the page's navigation started.
const probe = `<script>new MutationObserver((m,o)=>{const c=document.getElementById("count");if(c&&c.textContent==="Count: 0"){window.__tti=performance.now();o.disconnect()}}).observe(document,{subtree:true,childList:true,characterData:true});</script>`;

fs.mkdirSync("site/min", { recursive: true });
fs.copyFileSync("harness.html", "site/harness.html");
const svelte = { name: "svelte", setup(b) { b.onLoad({ filter: /\.svelte$/ }, a => ({ contents: compile(fs.readFileSync(a.path, "utf8"), { filename: a.path, css: "external" }).js.code, loader: "js" })); } };
const shell = (title, body) => `<!doctype html>\n<html lang="en">\n<head>\n<meta charset="utf-8">\n<title>${title}</title>\n${style}\n${body.head}\n</head>\n<body>\n${body.body}\n</body>\n</html>\n`;
for (const name of ["vue", "preact", "svelte"]) {
  await esbuild.build({
    entryPoints: [`src/${name}.js`], bundle: true, minify: true, format: "esm", outfile: `site/${name}.js`, plugins: [svelte],
    conditions: ["browser", "production"], legalComments: "none",
    define: { "process.env.NODE_ENV": '"production"', __VUE_OPTIONS_API__: "false", __VUE_PROD_DEVTOOLS__: "false", __VUE_PROD_HYDRATION_MISMATCH_DETAILS__: "false" }
  });
  fs.writeFileSync(`site/${name}.html`, shell(`${name} counter`, { head: probe, body: `<main id="app"></main>\n<script type="module" src="${name}.js"></script>` }));
}
// The memory baseline: the same page with no script.
fs.writeFileSync("site/blank.html", shell("blank", { head: "", body: `<main id="app"></main>` }));
const withProbe = page.replace("</head>", probe + "\n</head>");
fs.writeFileSync("site/froglet.html", withProbe);
fs.writeFileSync("site/min/froglet.html", withProbe);
for (const f of ["froglet-page.js", "logic.js"]) {
  fs.copyFileSync(`${froglet}/${f}`, `site/${f}`);
  await esbuild.build({ entryPoints: [`site/${f}`], minify: true, format: "esm", outfile: `site/min/${f}`, legalComments: "none", target: "es2022" });
}

// Each file compressed alone, as a server sends them, then summed.
const size = f => { const b = fs.readFileSync("site/" + f); return { raw: b.length, gzip: zlib.gzipSync(b, { level: 9 }).length, brotli: zlib.brotliCompressSync(b).length }; };
const sum = files => files.map(size).reduce((a, s) => ({ raw: a.raw + s.raw, gzip: a.gzip + s.gzip, brotli: a.brotli + s.brotli }), { raw: 0, gzip: 0, brotli: 0 });
const report = {
  "froglet (frog build)": sum(["froglet-page.js", "logic.js"]),
  "froglet (frog build + esbuild --minify)": sum(["min/froglet-page.js", "min/logic.js"]),
  "froglet page runtime only": sum(["froglet-page.js"]),
  "froglet logic.js only": sum(["logic.js"]),
  vue: sum(["vue.js"]), preact: sum(["preact.js"]), svelte: sum(["svelte.js"])
};
console.table(report);
fs.writeFileSync("sizes.json", JSON.stringify(report, null, 1));
