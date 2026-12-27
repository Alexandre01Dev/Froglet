// The page compiler against the examples of the site: each is compiled in this process by the compiler's module, on its
// page runtime, as a page does it; the program is then run and what it prints compared with the page's expected text.
//
//   node --stack-size=4000 tests/examples.mjs --compiler <module.json> --vm <runtime.mjs> --program-vm <runtime.mjs>
//        [--frog <frog>] [--home <folder>] [--out <results.jsonl>] [--limit <seconds>] <example folder>...
//
// With --frog, the module is also compared byte for byte with what that frog writes (frog build --target web), and a
// refusal with what it prints. A folder that holds folders stands for every example below it.
import { appendFileSync, existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { spawnSync } from "node:child_process";
import { Worker } from "node:worker_threads";
import path from "node:path";
import { pathToFileURL } from "node:url";
const options = { limit: "20" }, roots = [];
for (let i = 2; i < process.argv.length; i++) process.argv[i].startsWith("--") ? (options[process.argv[i].slice(2)] = process.argv[++i]) : roots.push(process.argv[i]);
const url = (p) => pathToFileURL(path.resolve(p)).href;
const cpu = () => { const u = process.cpuUsage(); return (u.user + u.system) / 1000; };
const { run } = await import(url(options.vm));
const { call } = run(JSON.parse(readFileSync(options.compiler, "utf8")));
const examples = (dir) => existsSync(path.join(dir, "example.json")) ? [dir] : readdirSync(dir, { withFileTypes: true }).filter((e) => e.isDirectory()).sort((a, b) => a.name < b.name ? -1 : 1).flatMap((e) => examples(path.join(dir, e.name)));
const files = (dir, at = "") => readdirSync(path.join(dir, at), { withFileTypes: true }).flatMap((e) => e.isDirectory() ? files(dir, path.join(at, e.name)) : [path.join(at, e.name)]);
const norm = (t) => t.replace(/\r\n?/g, "\n").split("\n").map((l) => l.trimEnd()).join("\n").trim();
const runProgram = (module) => new Promise((done) => {
  const out = [], err = []; let threw = null;
  const worker = new Worker(new URL("./program.mjs", import.meta.url), { workerData: { module, runtime: url(options["program-vm"] ?? options.vm) }, stdout: true, stderr: true, resourceLimits: { stackSizeMb: 8 } });
  const timer = setTimeout(() => { worker.terminate(); done({ out, err, end: "still running" }); }, options.limit * 1000);
  worker.on("message", ([k, t]) => { if (k == "out") { if (out.length < 5000) out.push(t); } else if (k == "err") err.push(t); else threw = t; });
  worker.on("error", (e) => { threw ??= String(e?.message ?? e); });
  worker.on("exit", () => { clearTimeout(timer); done({ out, err, end: threw ? "threw" : "ended", threw }); });
});
const count = {}; const add = (k) => (count[k] = (count[k] ?? 0) + 1);
if (options.out) writeFileSync(options.out, "");
for (const folder of roots.flatMap(examples)) {
  const meta = JSON.parse(readFileSync(path.join(folder, "example.json"), "utf8"));
  const expected = existsSync(path.join(folder, "expected.txt")) ? readFileSync(path.join(folder, "expected.txt"), "utf8") : "";
  const sources = files(folder).filter((f) => f != "example.json" && f != "expected.txt");
  const entry = ["main.flet", "main.fletx", "app.fletx"].find((f) => sources.includes(f)) ?? sources.find((f) => /\.fletx?$/.test(f));
  const row = { id: meta.id ?? folder, codes: meta.expectCodes };
  for (const f of sources) call("pageAddFile", "/" + f, readFileSync(path.join(folder, f), "utf8"));
  const t = cpu();
  let answer = null;
  try { answer = call("pageCompile", "/" + entry); } catch (e) { row.stopped = `${e.code ?? ""} ${e.message ?? e.v?.m ?? e}`.slice(0, 300) + " in " + (e.fl ?? []).slice(0, 4).join(" < "); }
  row.ms = Math.round(cpu() - t);
  for (const f of sources) call("pageRemoveFile", "/" + f);
  if (answer) {
    const r = JSON.parse(answer);
    const errors = r.diagnostics.filter((d) => d.severity == "error");
    const shown = (d, at) => `error ${d.code}: ${d.message}\n  --> ${at}${d.file.slice(1)}:${d.line}:${d.column}`;
    if (r.module == null) {
      row.compile = "refused"; row.got = errors.map((d) => d.code);
      row.asPage = errors.length > 0 && expected.includes(shown(errors[0], "")) ? "same" : (meta.expectCodes ?? []).includes(errors[0]?.code) ? "same code" : "other";
    } else {
      row.compile = "built";
      if (meta.run !== false) {
        const p = await runProgram(JSON.stringify(r.module));
        row.end = p.end;
        const got = norm(p.out.join("\n"));
        row.asPage = p.end == "ended" && got == norm(expected) ? "same" : p.end == "threw" && meta.expectCodes?.some((c) => p.threw.includes(c)) ? "same code" : p.end;
        if (row.asPage == "ended") row.asPage = "other";
        if (row.asPage != "same") { row.printed = got.slice(0, 400); row.said = (p.threw ?? p.err.join(" ")).slice(0, 300); }
      } else row.asPage = "not run by the site";
    }
    if (options.frog) {
      const out = mkdtempSync("/private/tmp/claude-501/s/111398923007/scratchpad/page-compiler/x-");
      const native = spawnSync(options.frog, ["build", "--target", "web", path.join(folder, entry), "-o", out, "--no-direct-js"], { encoding: "utf8", env: { ...process.env, USERPROFILE: options.home ?? process.env.USERPROFILE, FROG_NO_CACHE: "1" } });
      if (native.status === 0) {
        const js = readdirSync(out).filter((f) => f.endsWith(".js") && f != "froglet-vm.js").map((f) => readFileSync(path.join(out, f), "utf8"))[0] ?? "";
        row.frog = answer.slice(10, answer.indexOf(',"screen":')) === js.slice(js.indexOf("run(") + 4, js.lastIndexOf(");")) ? "same" : r.module ? "other bytes" : "frog builds it";
      } else {
        const his = [...native.stderr.matchAll(/^error (\S+): (.*)\n  --> (.*)$/gm)].map((m) => m[0]);
        row.frog = JSON.stringify(his) == JSON.stringify(errors.map((d) => shown(d, folder + "/"))) ? "same" : "other refusal";
        if (row.frog != "same") { row.his = his.slice(0, 4); row.mine = errors.slice(0, 4).map((d) => shown(d, "")); row.hisText = his.length ? undefined : native.stderr.slice(0, 300); }
      }
      rmSync(out, { recursive: true, force: true });
      add("frog: " + row.frog);
    }
  } else { row.compile = "stopped"; }
  add("compile: " + row.compile); if (row.asPage) add(`page: ${row.compile}, ${row.asPage}`);
  if (options.out) appendFileSync(options.out, JSON.stringify(row) + "\n");
  if (process.env.SHOW) console.log(row.id.padEnd(52), String(row.ms).padStart(5) + " ms ", row.compile, "|", row.asPage ?? "", "|", row.frog ?? "", row.stopped ?? "");
}
console.log(Object.entries(count).sort().map(([k, v]) => `${String(v).padStart(5)}  ${k}`).join("\n"));
