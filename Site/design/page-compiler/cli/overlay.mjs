// Fits the assembled sources of the frog command line (Tools/FrogCliSelfHost/assemble.sh) to a page:
//
//   node cli/overlay.mjs <assembled folder>
//
// The command line stays as it is. What changes is where it meets a C compiler: a page has none, so "building a native
// program" writes the program as the page's own machine runs it (froglet-run.js), and process.run starts that. The files,
// the environment, the console and the processes are host functions, given by cli/host.js. Each place changed must be
// there: a frog that has moved on stops this script instead of giving a wrong command line.
import { readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
const root = process.argv[2];
const edit = (name, change) => { const file = path.join(root, name); writeFileSync(file, change(readFileSync(file, "utf8"))); };
const swap = (text, from, to) => { if (!text.includes(from)) throw new Error("overlay.mjs: not found: " + from.slice(0, 90)); return text.replace(from, () => to); };
const body = (text, name, lines) => { // the body of a top-level function, replaced
  const at = text.search(new RegExp(`^(export )?fun ${name}\\(`, "m")), open = text.indexOf("{\n", at), end = text.indexOf("\n}\n", open);
  if (at < 0 || open < 0 || end < 0) throw new Error("overlay.mjs: no function " + name);
  return text.slice(0, open + 2) + lines + text.slice(end);
};

// A page has std.env, not as a module to import, and no std.codec: a list of bytes starts empty.
edit("Cli/KernelPins.flet", (t) => swap(t, "import std.env as env;", "include std.env as env;"));
edit("Cli/Commands.flet", (t) => swap(swap(t, "import std.codec as codec;\n", ""), 'codec.toBytes("Raw", "")', "List<UInt8>()"));

// The module a native program would be made of is kept as the compiler gave it. Its `capability` lines are checked as before.
edit("Cli/NativeModule.flet", (t) => swap(body(t, "nativeModuleOf", `    Module out = Module();
    if (module.sources.length > 0) {
        // The entry file is the first source.
        out.grants = programGrants(module.sources[0].filePath);
    }
    lastProgram = module;
    lastHost = host;
    return out;`), "\n/// The module the IR emitter reads", `
BytecodeModule? lastProgram = null;
FletHost? lastHost = null;

/// The module last given to nativeModuleOf, and its host: what Cli/NativeToolchain.flet writes for the page's machine.
export fun programOfPage(): BytecodeModule {
    return lastProgram as BytecodeModule;
}

export fun hostOfPageProgram(): FletHost {
    return lastHost as FletHost;
}

/// The module the IR emitter reads`));

edit("Cli/NativeToolchain.flet", (t) => {
  t = body(t, "resolveToolchain", `    ToolchainPaths tc = ToolchainPaths();
    tc.clang = "the page";
    tc.cacheDir = toolchainCacheDir();
    createFolder(tc.cacheDir);
    return tc;`);
  t = body(t, "nativeCacheKey", `    return "page";`);
  t = body(t, "ownProcessId", `    return "1";`);
  t = body(t, "buildNativeFromModule", `    BytecodeModule program = programOfPage();
    if (program.externs.length > 0) {
        cli.eprint("error: '\${program.externs[0].name}' is a function of a C library (extern), and a page has none: run this program with frog on your own machine.");
        return false;
    }
    String? folder = getDirectoryName(outputExePath);
    if (folder != null) { createFolder(folder as String); }
    String grants = if (mod.grants == null) "null" else jsonText(mod.grants as String);
    return writeAllText(outputExePath, ["#!froglet page program", jsonText(entryFuncName ?? ""), grants, moduleJson(program, hostOfPageProgram(), false, PageUsage(true))].join("\\n"));`);
  const first = t.indexOf("\nimport ");
  return t.slice(0, first) + "\nimport Bytecode.BytecodeModule.{BytecodeModule};\nimport Bytecode.FletExternFunction.{FletExternFunction};\nimport Cli.NativeModule.{programOfPage, hostOfPageProgram};\nimport Cli.PageWriter.{moduleJson, jsonText};\nimport Cli.PageShake.{PageUsage};" + t.slice(first);
});

// The host surface is read once for all the commands of a page; what a command changes in it is put back.
edit("Cli/AnalysisSession.flet", (t) => t + `
/// The surface this process has read, and it again for the next command: \`frog\` is one process for each command, a page is
/// one for all of them.
export fun keptHost(): FletHost? {
    return defaultHostOfProcess;
}

export fun giveHostBack(host: FletHost, platformText: String?): Void {
    host.platform = machinePlatform();
    host.buildTarget = FletBuildTarget.Native;
    host.leavesOutAbsentModules = false;
    host.isForPage = false;
    if (platformText != null) { host.generatedSources["std.platform"] = platformText as String; }
    defaultHostOfProcess = host;
}
`);

writeFileSync(path.join(root, "main.flet"), `// Entry point of the \`frog\` command line in a page (cli/overlay.mjs): Tools/FrogCliSelfHost/src/main.flet, and one sentence
// for each command that a page cannot hold.
import Cli.Commands.{runCli};
import Cli.AnalysisSession.{keptHost, giveHostBack};
import Hosting.FletHost.{FletHost};
include std.cli as cli;

/// Why a page cannot do this, or null when it can.
fun notInAPage(args: List<String>): String? {
    if (args.length == 0) { return null; }
    String command = args[0];
    if (command == "build") {
        for (i in 1..args.length) {
            if (args[i] == "--help" || args[i] == "-h" || args[i] == "--bytecode" || (args[i] == "--target" && i + 1 < args.length && args[i + 1] == "web")) { return null; }
        }
        return "a page has no C compiler, so it cannot make a native program or a C library. Here, use \`frog build --target web\`, or \`frog run\`.";
    }
    if (command == "mcp" || command == "lsp" || command == "debug") {
        return "\`frog \${command}\` talks to another program, an editor or an AI agent, and a page has none to talk to. It works with frog on your own machine.";
    }
    if (command == "check" && args.contains("--watch")) {
        return "a page does not watch its files. Run \`frog check\` again after a change.";
    }
    return null;
}

fun main(): Int {
    List<String> args = cli.args();
    String? no = notInAPage(args);
    if (no != null) {
        cli.eprint("frog: " + (no as String));
        return 1;
    }
    return runCli(args);
}

/// Between two commands (cli/worker.js): the host surface as it was read, with what a command may have changed in it.
FletHost? pageHeld = null;
String? pageText = null;

fun pageHold(): Void {
    pageHeld = keptHost();
}

fun pageHeldHost(): Any? {
    return pageHeld;
}

fun pageGiveBack(host: Any, platformText: String?): Void {
    giveHostBack(host as FletHost, platformText);
}

fun pagePlatformText(host: Any): String? {
    return (host as FletHost).generatedSources.get("std.platform");
}

// What the top-level code does not reach is left out of the module (Cli/PageWriter.flet).
var never = false;
if (never) {
    main();
    pageHold();
    pageGiveBack(pageHeldHost() ?? "", pagePlatformText(""));
}
`);
console.log("the command line is ready for a page");
