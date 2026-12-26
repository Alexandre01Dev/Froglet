// Build a standalone consumer. No grammar or implementation file enters its project.
import { strict as assert } from "node:assert";
import { execFileSync } from "node:child_process";
import { copyFileSync, mkdirSync, mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const kernels = fileURLToPath(new URL("../../", import.meta.url));
const runtime = resolve(process.env.RUNTIME || join(kernels, "../../.."));
const work = mkdtempSync(join(tmpdir(), "kernel-jvm-"));
console.log(`Scratch: ${work}`);
const options = { cwd: work, env: { ...process.env, HOME: work }, encoding: "utf8" };
const frog = (...args) => execFileSync(process.env.FROG || "frog", [...args, "--runtime", runtime], options);
const documents = ["minic", "minigo", "classroom", "algebra"].map(id =>
    frog("doc", join(kernels, id + ".fgram"), "--json"));
mkdirSync(join(work, "froglet.kernel/tests"), { recursive: true });
for (const name of ["inspect.flet", "compare.flet", "tests/verify.flet", "tests/verify_json.flet"]) {
    copyFileSync(join(kernels, "froglet.kernel", name), join(work, "froglet.kernel", name));
}
const change = edit => {
    const page = JSON.parse(documents[2]);
    edit(page, page.operations.find(op => op.name === "kernel.add"), page.libraries[0]);
    return JSON.stringify(page);
};
const invalid = [
    change(page => { delete page.doc; }),
    change((page, op) => { op.parameters[0].optional = "false"; }),
    change((page, op) => { op.from = []; }),
    change((page, op) => { op.calls = [null]; }),
    change((page, op, lib) => { lib.functions[0].result = 42; }),
    change((page, op, lib) => { lib.declaredAvailability = "web"; }),
    change((page, op, lib) => { lib.functions[0].parameters[0].type = false; }),
    change((page, op) => { op.from.file = "missing.flet"; }),
];
const duplicate = change((page, op) => page.operations.push(op));
const literal = data => JSON.stringify(data).replaceAll("${", () => "\\${");
writeFileSync(join(work, "project.pad"), "project inspection {\n    include std\n}\n");
writeFileSync(join(work, "check.flet"), `include "froglet.kernel/tests/verify.flet" as verify;
include "froglet.kernel/tests/verify_json.flet" as reader;
List<String> documents = ${literal(documents)};
verify.kernels(documents);
reader.check(documents[2], ${literal(invalid)}, ${literal(duplicate)});
print("JVM checks passed");
`);
frog("build", "--target", "jvm", "--java-release", "8", "check.flet", "-o", "check.jar");
const output = execFileSync(process.env.JAVA || "java", ["-jar", "check.jar"], options);
assert.equal(output.trim().split(/\r?\n/).at(-1), "JVM checks passed");
process.stdout.write(output);
