// Feed the web program fresh documentation as strings. Only this test driver runs tools.
import { strict as assert } from "node:assert";
import { execFileSync } from "node:child_process";
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const kernels = fileURLToPath(new URL("../../", import.meta.url));
const runtime = resolve(process.env.RUNTIME || join(kernels, "../../.."));
const work = mkdtempSync(join(tmpdir(), "kernel-inspect-"));
console.log(`Scratch: ${work}`);
const options = { cwd: work, env: { ...process.env, HOME: work, USERPROFILE: work }, encoding: "utf8" };
const frog = (...args) => execFileSync(process.env.FROG || "frog", [...args, "--runtime", runtime], options);
const doc = file => frog("doc", file, "--json");
const documents = ["minic", "minigo", "classroom", "algebra"].map(id => doc(join(kernels, id + ".fgram")));

mkdirSync(join(work, "froglet.kernel/tests"), { recursive: true });
for (const name of ["inspect.flet", "compare.flet", "tests/verify.flet", "sum.fgram", "capped.fgram", "capped.flet"]) {
    copyFileSync(join(kernels, "froglet.kernel", name), join(work, "froglet.kernel", name));
}
writeFileSync(join(work, "project.pad"), "project inspect {\n    include std\n}\n");
writeFileSync(join(work, "classroom.fgram"), readFileSync(join(kernels, "classroom.fgram"), "utf8") + `
operations extra {
    add(left: Expression, right: Expression): Expression = from "extra.flet"
    double(value: Expression): Expression = from "double.classe"
}
`);
writeFileSync(join(work, "double.classe"), "fonction double de n renvoie n + n fin\n");
writeFileSync(join(work, "extra.flet"), `target native, jvm
throw "Do not execute the inspected library.";
@platform(linux)
@target(jvm)
export fun add(left: Int, right: Int): Int { return left + right; }
`);
const text = doc("classroom.fgram");
function change(edit) {
    const page = JSON.parse(text);
    const file = page.libraries.find(lib => lib.file === "extra.flet");
    edit(page, file);
    return JSON.stringify(page);
}
const invalid = [
    change(page => page.operations.push(page.operations.find(op => op.name === "kernel.add"))),
    change((page, file) => page.libraries.push(file)),
    change((page, file) => file.functions.push(file.functions[0])),
    change(page => { page.operations.find(op => op.name === "extra.add").from.file = "lost.flet"; }),
];
const literal = data => JSON.stringify(data).replaceAll("${", () => "\\${");
writeFileSync(join(work, "verify.flet"), `include "froglet.kernel/tests/verify.flet" as verify;
verify.kernels(${literal(documents)});
verify.bindings(${literal(text)}, ${literal(invalid)});
print("checks passed");
`);
frog("check", "--no-fix", "--target", "web", "verify.flet");
frog("build", "--target", "web", "verify.flet", "-o", "web");
const runner = join(runtime, "Tools/FrogCliSelfHost/tests/page_values.mjs");
const output = execFileSync(process.execPath, [runner, "web/inspect.js"], options);
assert.equal(output.trim(), `minic.kernel.add -> froglet.kernel/int32.flet: add(left: Int, right: Int): Int
minigo.kernel.add -> core.add(left, right)
classroom.kernel.add -> froglet.kernel/capped.flet: add(left: Int, right: Int): Int
algebra.kernel.add -> froglet.kernel/symbolic.flet: add(left: Term, right: Term): Term
checks passed`);
process.stdout.write(output);
if (process.argv.includes("--native")) {
    const binary = join(work, process.platform === "win32" ? "verify.exe" : "verify");
    frog("build", "--native", "--no-cache", "verify.flet", "-o", binary);
    const native = execFileSync(binary, [], options);
    assert.equal(native.replaceAll("\r\n", "\n"), output.replaceAll("\r\n", "\n"));
    console.log("Native and web outputs match.");
}
