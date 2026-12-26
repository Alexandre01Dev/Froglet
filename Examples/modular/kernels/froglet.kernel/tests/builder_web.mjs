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
const modules = ["sum", "predicate", "capacity", "nested", "maximum"];
assert.equal(parts.length, modules.length + 1);
const status = parts.pop();
assert.equal(status, "builder checks passed");
console.log(status);
for (const [index, name] of modules.entries()) {
    writeFileSync(join(work, `${name}.flet`), parts[index]);
}
writeFileSync(join(work, "use.flet"), `include "sum.flet" as sum;
include "predicate.flet" as predicate;
include "capacity.flet" as capacity;
include "nested.flet" as nested;
include "maximum.flet" as maximum;
for (n in [-2, -1, 0, 1, 5, 10]) {
    assert(capacity.built(n) == 32 * n - 1, "boundary graph");
    assert(maximum.built(n) == n, "boundary unit");
    print(n, sum.built(n), predicate.built(n), nested.built(n));
}
`);
const output = run("use.flet", "consumer");
assert.equal(output, `-2 0 false 108
-1 0 true 109
0 0 true 100
1 1 true 101
5 15 true 105
10 55 true 110`);
console.log(output);
