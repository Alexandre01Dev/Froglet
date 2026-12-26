// Only the test driver invokes tools. The web consumer receives strings in a separate project.
import { strict as assert } from "node:assert";
import { execFileSync } from "node:child_process";
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const kernels = fileURLToPath(new URL("../../", import.meta.url));
const runtime = resolve(process.env.RUNTIME || join(kernels, "../../.."));
const work = mkdtempSync(join(tmpdir(), "kernel-targets-"));
console.log(`Scratch: ${work}`);
const options = { cwd: work, env: { ...process.env, HOME: work }, encoding: "utf8" };
const frog = (...args) => execFileSync(process.env.FROG || "frog", [...args, "--runtime", runtime], options);
const doc = file => frog("doc", file, "--json");
const original = doc(join(kernels, "classroom.fgram"));
const go = doc(join(kernels, "minigo.fgram"));
const notice = JSON.parse(doc(join(kernels, "../kernel-targets/notice.fgram")));
function change(edit) {
    const copy = structuredClone(notice);
    edit(copy.libraries[0].functions);
    return JSON.stringify(copy);
}
const messages = [
    JSON.stringify(notice),
    change(items => items.reverse()),
    change(items => items.push(items[1])),
    change(items => { items[2].signature = "message(id: Int): Int"; }),
    change(items => { items[0].declaredAvailability = null; }),
    change(items => items.shift()),
    change(items => { items[2].parameters[0].type = "Bool"; }),
    change(items => { items[2].result = "Int"; }),
    change(items => { items[2].parameters[0].name = "other"; }),
    change(items => { for (const fn of items) fn.signature = "other(id: Int): String"; })
];

const example = join(work, "example");
mkdirSync(join(example, "froglet.kernel"), { recursive: true });
copyFileSync(join(kernels, "froglet.kernel/sum.fgram"), join(example, "froglet.kernel/sum.fgram"));
let grammar = readFileSync(join(kernels, "classroom.fgram"), "utf8").replace('include "froglet.kernel/capped.fgram"', "");
function variant(name, header, annotations = "", signature = "add(left: Int, right: Int): Int", kind = "Expression") {
    grammar += `\noperations ${name} {
    add(left: Expression, right: ${kind}): Expression = from "${name}.flet"
}\n`;
    writeFileSync(join(example, name + ".flet"), `${header}
throw "The inspected file must never run.";
${annotations}
export fun ${signature} { throw "No body is invoked."; }
`);
}
variant("kernel", "target native, web, jvm");
variant("machine", "target native", "@platform(desktop)");
variant("browser", "target web");
variant("vm", "target jvm");
variant("server", "target native, jvm", "@platform(linux)\n@target(jvm)");
variant("penguin", "", "@platform(linux)");
variant("alsoWeb", "", "@target(web)");
variant("unclear", "target native", "@target(web)");
variant("wrongType", "target web", "", "add(left: Int, right: Int): String");
variant("wrongKind", "target web", "", undefined, "Name");
variant("inferred", "target web", "", "add(left: Int, right: Int)");
variant("untyped", "target web", "", "add(left, right): Int");
writeFileSync(join(example, "variants.fgram"), grammar);
const variants = doc(join(example, "variants.fgram"));

// Damage a copy of the metadata to exercise inconsistent and future slot declarations.
const damaged = JSON.parse(variants);
const library = name => damaged.libraries.find(lib => lib.file === name + ".flet");
library("machine").functions[0].declaredAvailability = ["web"];
library("vm").functions[0].declaredAvailability = ["jvm:future"];
library("browser").functions[0].declaredAvailability = ["web", "web"];
library("server").functions[0].declaredAvailability = [];

mkdirSync(join(work, "froglet.kernel/tests"), { recursive: true });
for (const name of ["inspect.flet", "targets.flet", "tests/verify_targets.flet"]) {
    copyFileSync(join(kernels, "froglet.kernel", name), join(work, "froglet.kernel", name));
}
writeFileSync(join(work, "project.pad"), "project choices {\n    include std\n}\n");
const data = JSON.stringify([variants, original, go, JSON.stringify(damaged)]).replaceAll("${", () => "\\${");
writeFileSync(join(work, "verify.flet"), `include "froglet.kernel/tests/verify_targets.flet" as verify;
verify.run(${data});
verify.messages(${JSON.stringify(messages).replaceAll("${", () => "\\${")});
print("target checks passed");
`);
frog("check", "--target", "web", "--no-fix", "verify.flet");
frog("build", "--target", "web", "verify.flet", "-o", "web");
const runner = join(runtime, "Tools/FrogCliSelfHost/tests/page_values.mjs");
const output = execFileSync(process.execPath, [runner, "web/choices.js"], options);
assert.equal(output.trim(), `native/linux -> machine.flet
web/web -> browser.flet
jvm/linux -> server.flet
jvm/macos -> vm.flet
native/ios -> kernel.flet (portable)
target checks passed`);
process.stdout.write(output);
