"use strict";

// The server the extension carries, the two names a server goes by, and what is checked before a start: a missing
// server, `dotnet` or .NET runtime must come back as words and ways out, never as `spawn froglet-lsp ENOENT`.

const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const {
  commandFor,
  findDotnet,
  launchProblem,
  parseRuntimes,
  resolveServer,
  runtimeRequirement,
  runtimeSatisfies,
} = require("../src/froglet-lsp-resolve");

const windows = process.platform === "win32";
const launcher = (name) => name + (windows ? ".exe" : "");
const runtimeConfig = (version) => JSON.stringify({
  runtimeOptions: { tfm: "net10.0", framework: { name: "Microsoft.NETCore.App", version } },
});

/** A temporary folder, removed after `body`. */
function withFolder(prefix, body) {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), prefix));
  try {
    return body(folder);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
}

/** An installed extension carrying its server, as older VSIX packages did. */
function packagedExtension(root, version = "10.0.0") {
  const server = path.join(root, "server");
  fs.mkdirSync(server, { recursive: true });
  fs.writeFileSync(path.join(server, "FrogletLanguageServer.dll"), "");
  fs.writeFileSync(path.join(server, "FrogletLanguageServer.runtimeconfig.json"), runtimeConfig(version));
  return path.join(server, "FrogletLanguageServer.dll");
}

test("outside any checkout, with nothing installed, the bundled server runs with dotnet", () => {
  withFolder("froglet-ext-", (extension) => withFolder("froglet-project-", (project) => {
    const dll = packagedExtension(extension);
    for (const trusted of [true, false]) {
      const resolved = resolveServer(project, "", { PATH: "" }, "", { trusted, extensionPath: extension });
      assert.equal(resolved.command, "dotnet");
      assert.deepEqual(resolved.args, [dll, "--stdio"]);
      assert.equal(resolved.origin, "copy bundled with the extension");
      assert.equal(resolved.folderChosen, false);
    }
  }));
});

test("an extension run from its sources carries no server: the bare name is what is left", () => {
  withFolder("froglet-ext-", (extension) => withFolder("froglet-project-", (project) => {
    const resolved = resolveServer(project, "", { PATH: "" }, "", { trusted: true, extensionPath: extension });
    assert.equal(resolved.command, "froglet-lsp");
  }));
});

test("the bundled server never hides an installed one or a trusted checkout's build", () => {
  withFolder("froglet-ext-", (extension) => withFolder("froglet-path-", (bin) => withFolder("froglet-repo-", (repo) => {
    packagedExtension(extension);
    fs.writeFileSync(path.join(bin, launcher("froglet-lsp")), "");
    const policy = { trusted: true, extensionPath: extension };

    assert.equal(resolveServer(repo, "", { PATH: bin }, "", policy).origin, "$PATH");

    fs.writeFileSync(path.join(repo, "Froglet.sln"), "");
    const output = path.join(repo, "Tools", "FrogletLanguageServer", "bin", "Release", "net10.0");
    fs.mkdirSync(output, { recursive: true });
    fs.writeFileSync(path.join(output, "FrogletLanguageServer.dll"), "");
    assert.equal(resolveServer(repo, "", { PATH: "" }, "", policy).origin, "repository build");

    // An untrusted checkout's build is skipped and said so; the bundled server takes over.
    const untrusted = resolveServer(repo, "", { PATH: "" }, "", { trusted: false, extensionPath: extension });
    assert.equal(untrusted.origin, "copy bundled with the extension");
    assert.match(untrusted.ignored.join("\n"), /built inside this folder/u);
  })));
});

test("native frog wins on PATH and needs no .NET runtime, even in Restricted Mode", () => {
  withFolder("froglet-bin-", (bin) => {
    const frog = path.join(bin, launcher("frog"));
    fs.writeFileSync(frog, "", { mode: 0o755 });
    fs.writeFileSync(path.join(bin, launcher("froglet-lsp")), "");
    for (const [environment, login] of [[{ PATH: bin }, ""], [{ PATH: "" }, bin]]) {
      const resolved = resolveServer(bin, { workspace: "./fake" }, environment, login);
      assert.equal(resolved.command, frog);
      assert.deepEqual(resolved.args, ["lsp", "--stdio"]);
      assert.equal(resolved.folderChosen, false);
      assert.equal(launchProblem(bin, resolved, { dotnet: null }), null);
    }
    assert.deepEqual(commandFor(bin), { command: frog, args: ["lsp", "--stdio"] });
    assert.equal(resolveServer(bin, "", { PATH: bin, FROGLET_LSP: "/pin/frog-next" }).command, "/pin/frog-next");
  });
});

test("a folder or an unusable frog on PATH cannot hide the native executable", () => {
  withFolder("froglet-bin-", (bin) => withFolder("froglet-other-", (other) => {
    const frog = path.join(bin, launcher("frog"));
    fs.writeFileSync(frog, "", { mode: 0o755 });
    const first = path.join(other, launcher("frog"));
    const env = { PATH: [other, bin].join(path.delimiter) };
    fs.mkdirSync(first);
    assert.equal(resolveServer(other, "", env).command, frog);
    fs.rmdirSync(first);
    fs.writeFileSync(windows ? path.join(other, "frog.cmd") : first, "", { mode: 0o644 });
    assert.equal(resolveServer(other, "", env).command, frog);
  }));
});

test("dotnet publish's launcher name, FrogletLanguageServer, is found on the PATH", () => {
  withFolder("froglet-path-", (bin) => withFolder("froglet-project-", (project) => {
    fs.writeFileSync(path.join(bin, launcher("FrogletLanguageServer")), "");
    const resolved = resolveServer(project, "", { PATH: bin });
    assert.equal(resolved.command, path.join(bin, launcher("FrogletLanguageServer")));
    assert.equal(resolved.origin, "$PATH");

    // froglet-lsp is the installed name: it comes first when both are there.
    fs.writeFileSync(path.join(bin, launcher("froglet-lsp")), "");
    assert.equal(resolveServer(project, "", { PATH: bin }).command, path.join(bin, launcher("froglet-lsp")));
  }));
});

test("a folder given as froglet.lsp.path stands for the server inside it", () => {
  withFolder("froglet-publish-", (folder) => {
    fs.writeFileSync(path.join(folder, "FrogletLanguageServer.dll"), "");
    assert.deepEqual(commandFor(folder), {
      command: "dotnet",
      args: [path.join(folder, "FrogletLanguageServer.dll"), "--stdio"],
    });
    fs.writeFileSync(path.join(folder, launcher("FrogletLanguageServer")), "");
    assert.deepEqual(commandFor(folder), {
      command: path.join(folder, launcher("FrogletLanguageServer")),
      args: ["--stdio"],
    });
  });
});

test("the runtime a server needs is read from its runtimeconfig.json", () => {
  withFolder("froglet-runtime-", (folder) => {
    const dll = path.join(folder, "FrogletLanguageServer.dll");
    fs.writeFileSync(dll, "");
    assert.equal(runtimeRequirement(dll), null);

    fs.writeFileSync(path.join(folder, "FrogletLanguageServer.runtimeconfig.json"), runtimeConfig("10.0.0"));
    assert.deepEqual(runtimeRequirement(dll), { name: "Microsoft.NETCore.App", version: "10.0.0" });
    // The launcher shares the assembly's runtimeconfig.json.
    assert.deepEqual(runtimeRequirement(path.join(folder, "FrogletLanguageServer.exe")),
      { name: "Microsoft.NETCore.App", version: "10.0.0" });

    fs.writeFileSync(path.join(folder, "FrogletLanguageServer.runtimeconfig.json"), JSON.stringify({
      runtimeOptions: { frameworks: [
        { name: "Microsoft.AspNetCore.App", version: "10.0.0" },
        { name: "Microsoft.NETCore.App", version: "10.0.1" },
      ] },
    }));
    assert.equal(runtimeRequirement(dll).version, "10.0.1");
  });
});

test("dotnet --list-runtimes is read, and only the same major version, as new or newer, will do", () => {
  const output = [
    "Microsoft.AspNetCore.App 10.0.2 [C:\\Program Files\\dotnet\\shared\\Microsoft.AspNetCore.App]",
    "Microsoft.NETCore.App 8.0.19 [C:\\Program Files\\dotnet\\shared\\Microsoft.NETCore.App]",
    "Microsoft.NETCore.App 10.0.2 [C:\\Program Files\\dotnet\\shared\\Microsoft.NETCore.App]",
    "",
  ].join("\r\n");
  assert.deepEqual(parseRuntimes(output), ["8.0.19", "10.0.2"]);

  assert.equal(runtimeSatisfies(["8.0.19", "10.0.2"], "10.0.0"), true);
  assert.equal(runtimeSatisfies(["8.0.19", "9.0.5"], "10.0.0"), false);
  assert.equal(runtimeSatisfies(["11.0.0"], "10.0.0"), false);
  assert.equal(runtimeSatisfies(["10.0.0"], "10.0.1"), false);
  assert.equal(runtimeSatisfies([], "10.0.0"), false);
});

test("a later patch satisfies the program, and a preview is compared as its numbered version", () => {
  // Every number of the version counts, not only the major one.
  assert.equal(runtimeSatisfies(["10.0.2"], "10.0.1"), true);
  assert.equal(runtimeSatisfies(["10.1.0"], "10.0.5"), true);
  // A preview is its numbered version: its own preview numbers (7 here) never make it newer than another preview.
  assert.equal(runtimeSatisfies(["10.0.0-preview.7.25380.108"], "10.0.0-rc.1.25451.107"), false);
  assert.equal(runtimeSatisfies(["10.0.1-preview.1.25500.1"], "10.0.0"), true);
});

test("dotnet is found by its absolute path: the PATH first, then DOTNET_ROOT", () => {
  const binary = windows ? "dotnet.exe" : "dotnet";
  withFolder("froglet-dotnet-", (onPath) => withFolder("froglet-root-", (root) => {
    fs.writeFileSync(path.join(root, binary), "");
    assert.equal(findDotnet({ PATH: "", DOTNET_ROOT: root }), path.join(root, binary));
    fs.writeFileSync(path.join(onPath, binary), "");
    assert.equal(findDotnet({ PATH: onPath, DOTNET_ROOT: root }), path.join(onPath, binary));
    assert.equal(findDotnet({ PATH: "" }, onPath), path.join(onPath, binary));
    if (windows) {
      // The Windows defaults come from the environment given, so an empty one finds nothing.
      assert.equal(findDotnet({ PATH: "" }), null);
    }
  }));
});

test("nothing found: words and ways out, with the build offered only in a trusted, unbuilt checkout", () => {
  withFolder("froglet-project-", (project) => {
    const resolved = resolveServer(project, "", { PATH: "" });
    const problem = launchProblem(project, resolved, { trusted: true });
    assert.match(problem.message, /^No Froglet language server was found\. /u);
    assert.doesNotMatch(problem.message, /ENOENT/u);
    assert.deepEqual(problem.actions, ["choosePath", "openSettings"]);

    fs.writeFileSync(path.join(project, "Froglet.sln"), "");
    assert.deepEqual(launchProblem(project, resolved, { trusted: true }).actions, ["build", "choosePath"]);
    assert.deepEqual(launchProblem(project, resolved, { trusted: false }).actions, ["choosePath", "openSettings"]);
    assert.match(launchProblem(project, resolved, { trusted: true }).message, /dotnet build Tools\/FrogletLanguageServer/u);
  });
});

test("a set path that is not there says so before starting", () => {
  withFolder("froglet-set-", (folder) => {
    const missing = path.join(folder, launcher("froglet-lsp"));
    const problem = launchProblem(folder, resolveServer(folder, missing, {}), {});
    assert.match(problem.message, /from the setting froglet\.lsp\.path is .*which does not exist/u);
    assert.deepEqual(problem.actions, ["choosePath", "openSettings"]);

    const empty = launchProblem(folder, resolveServer(folder, folder, {}), {});
    assert.match(empty.message, /the folder .* which holds no frog, froglet-lsp, FrogletLanguageServer or FrogletLanguageServer\.dll/u);
  });
});

test("the bundled server says when dotnet or its .NET runtime is missing, and starts when they are there", () => {
  withFolder("froglet-ext-", (extension) => withFolder("froglet-project-", (project) => {
    packagedExtension(extension);
    const resolved = resolveServer(project, "", { PATH: "" }, "", { extensionPath: extension });

    const noDotnet = launchProblem(project, resolved, { dotnet: null });
    assert.match(noDotnet.message, /runs on \.NET 10, and no `dotnet` was found/u);
    assert.deepEqual(noDotnet.actions, ["installDotnet", "choosePath"]);

    const oldRuntime = launchProblem(project, resolved, { dotnet: "/x/dotnet", runtimes: ["8.0.19"] });
    assert.match(oldRuntime.message, /Microsoft\.NETCore\.App 10\.0\.0 or a later 10\.x\); \/x\/dotnet has 8\.0\.19/u);
    assert.deepEqual(oldRuntime.actions, ["installDotnet", "choosePath"]);

    assert.equal(launchProblem(project, resolved, { dotnet: "/x/dotnet", runtimes: ["8.0.19", "10.0.2"] }), null);
    // Runtimes unknown (listing them failed): the start is tried.
    assert.equal(launchProblem(project, resolved, { dotnet: "/x/dotnet", runtimes: null }), null);
  }));
});

test("a self-contained or non-.NET launcher is started without asking about dotnet", () => {
  withFolder("froglet-bin-", (bin) => {
    const program = path.join(bin, launcher("froglet-lsp"));
    fs.writeFileSync(program, "");
    const resolved = resolveServer(bin, program, {});
    assert.equal(launchProblem(bin, resolved, { dotnet: null }), null);
  });
});
