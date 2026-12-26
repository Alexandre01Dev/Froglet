import { strict as assert } from "node:assert";
import { execFileSync } from "node:child_process";
import { copyFileSync, mkdirSync, mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const kernel = fileURLToPath(new URL("../", import.meta.url));
const runtime = resolve(process.env.RUNTIME || join(kernel, "../../../.."));
const work = mkdtempSync(join(tmpdir(), "kernel-builder-"));
console.log(`Scratch: ${work}`);
const options = { cwd: work, env: { ...process.env, HOME: work }, encoding: "utf8", timeout: 30000 };
const frog = (...args) => execFileSync(process.env.FROG || "frog", ["--runtime", runtime, ...args], options);
function run(file, output) {
    frog("check", "--no-fix", "--target", "web", file);
    frog("build", "--target", "web", file, "-o", output);
    const runner = join(runtime, "Tools/FrogCliSelfHost/tests/page_values.mjs");
    return execFileSync(process.execPath, [runner, `${output}/builder.js`], options).trim();
}

mkdirSync(join(work, "tests"));
for (const name of ["builder.flet", "tests/verify_builder.flet"]) {
    copyFileSync(join(kernel, name), join(work, name));
}
writeFileSync(join(work, "project.pad"), "project builder {\n    include std\n}\n");
const parts = run("tests/verify_builder.flet", "generator").split("\n---\n");
assert.equal(parts.length, 4);
assert.equal(parts[3], "builder checks passed");
console.log(parts[3]);
writeFileSync(join(work, "sum.flet"), parts[0]);
writeFileSync(join(work, "predicate.flet"), parts[1]);
writeFileSync(join(work, "capacity.flet"), parts[2]);
writeFileSync(join(work, "use.flet"), `include "sum.flet" as sum;
include "predicate.flet" as predicate;
include "capacity.flet" as capacity;
for (n in [-2, -1, 0, 1, 5, 10]) {
    assert(capacity.built(n) == 32 * n - 1, "boundary graph");
    print(n, sum.built(n), predicate.built(n));
}
`);
const output = run("use.flet", "consumer");
assert.equal(output, `-2 0 false
-1 0 true
0 0 true
1 1 true
5 15 true
10 55 true`);
console.log(output);
