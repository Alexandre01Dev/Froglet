// node --test Web/FrogletWasmRoute2/tools.test.mjs
// compare.mjs runs dotnet, emcc and clang by absolute paths found in a fixed list of directories, never through PATH.
import { test } from "node:test";
import assert from "node:assert/strict";
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { isExecutableFile, resolveTool, toolDirectories } from "./tools.mjs";

const here = dirname(fileURLToPath(import.meta.url));

function scratch(t) {
    const root = mkdtempSync(join(tmpdir(), "froglet-route2-tools-"));
    t.after(() => rmSync(root, { recursive: true, force: true }));
    return root;
}

function tool(directory, name, mode = 0o755) {
    mkdirSync(directory, { recursive: true });
    const path = join(directory, name);
    writeFileSync(path, "#!/bin/sh\nexit 0\n");
    chmodSync(path, mode);
    return path;
}

test("the first listed directory holding an executable tool wins, as an absolute path", t => {
    const root = scratch(t);
    const first = join(root, "first"), second = join(root, "second");
    mkdirSync(first);
    const expected = tool(second, "emcc");
    tool(join(root, "third"), "emcc");
    assert.equal(resolveTool("emcc", { directories: [first, second, join(root, "third")] }), expected);
});

test("PATH is never consulted, and a missing tool is an error rather than a bare name", t => {
    const root = scratch(t);
    const onPath = join(root, "on-path");
    tool(onPath, "clang");
    const saved = process.env.PATH;
    process.env.PATH = onPath;
    t.after(() => { process.env.PATH = saved; });
    assert.throws(() => resolveTool("clang", { directories: [join(root, "empty")], overrideVariable: "FROG_CLANG" }),
        /clang was not found in .*; set FROG_CLANG to its absolute path/);
    assert.ok(!toolDirectories().includes(onPath), "the default directories must not come from PATH");
});

test("the default directories are absolute and fixed", () => {
    const directories = toolDirectories("/home/someone");
    assert.ok(directories.length > 0);
    for (const directory of directories) assert.ok(directory.startsWith("/"), directory);
    assert.deepEqual(directories, toolDirectories("/home/someone"));
});

test("relative directories are skipped: they would depend on the working directory", t => {
    const root = scratch(t);
    const saved = process.cwd();
    process.chdir(root);
    t.after(() => process.chdir(saved));
    tool(join(root, "bin"), "dotnet");
    assert.throws(() => resolveTool("dotnet", { directories: ["bin", "./bin"] }), /not found/);
});

test("a file that is not executable, or a directory, is not a tool", t => {
    const root = scratch(t);
    tool(join(root, "plain"), "dotnet", 0o644);
    mkdirSync(join(root, "folder", "dotnet"), { recursive: true });
    const real = tool(join(root, "real"), "dotnet");
    assert.equal(isExecutableFile(join(root, "plain", "dotnet")), false);
    assert.equal(resolveTool("dotnet", { directories: [join(root, "plain"), join(root, "folder"), join(root, "real")] }), real);
});

test("an override must be an absolute path to an executable file", t => {
    const root = scratch(t);
    const real = tool(join(root, "custom"), "emcc");
    assert.equal(resolveTool("emcc", { override: real, directories: [] }), real);
    assert.throws(() => resolveTool("emcc", { override: "emcc", overrideVariable: "FROG_EMCC", directories: [join(root, "custom")] }),
        /FROG_EMCC='emcc' is not an absolute path/);
    assert.throws(() => resolveTool("emcc", { override: join("custom", "emcc"), directories: [] }), /not an absolute path/);
    assert.throws(() => resolveTool("emcc", { override: join(root, "custom", "missing"), directories: [join(root, "custom")] }),
        /not an executable file/);
    // An empty override is no override.
    assert.equal(resolveTool("emcc", { override: "", directories: [join(root, "custom")] }), real);
});

test("compare.mjs starts no command by a bare name", () => {
    const source = readFileSync(join(here, "compare.mjs"), "utf8");
    const bare = [...source.matchAll(/\b(?:execFileSync|execFile|execSync|exec|spawnSync|spawn|runC)\(\s*(["'`])([^"'`]*)\1/g)]
        .map(match => match[0]);
    assert.deepEqual(bare, []);
    for (const name of ["dotnet", "emcc", "clang"])
        assert.match(source, new RegExp(`resolveTool\\("${name}"`));
});
