// The host functions of the frog command line in a page: files, environment, console, processes. This text goes into the
// translated command line (translate.mjs --host), after the page runtime whose NATIVE table it completes; the Worker sets
// `host` (cli/worker.js). The words of each failure are the native runtime's (Froglet/Native/froglet-rt.c).
export const host = {};
export const systemNatives = (fail, host) => {
  const path = (p) => (typeof p === "string" && p.length > 0 && !p.includes("\0") ? p : fail("FLET3002", "A path is a non-empty String without NUL characters."));
  return {
    "std.fs.exists": (p) => host.disk.exists(path(p)),
    "std.fs.list": (p) => host.disk.list(path(p)) ?? fail("FLET3005", "Folder cannot be listed."),
    "std.fs.readText": (p) => host.disk.readText(path(p)) ?? fail("FLET3005", "File cannot be read."),
    "std.fs.readBytes": (p) => { const b = host.disk.readBytes(path(p)); return b ? Array.from(b) : fail("FLET3005", "File cannot be read."); },
    "std.fs.writeText": (p, t) => (host.disk.write(path(p), t) ? null : fail("FLET3005", "File cannot be written.")),
    "std.fs.writeBytes": (p, b) => (host.disk.write(path(p), Uint8Array.from(b, Number)) ? null : fail("FLET3005", "File cannot be written.")),
    "std.fs.createFolder": (p) => (host.disk.createFolder(path(p)) ? null : fail("FLET3005", "Folder cannot be created.")),
    "std.env.get": (n) => host.env[n] ?? null,
    "std.cli.args": () => [...host.args],
    "std.cli.eprint": (t) => (host.write(t + "\n", true), null),
    "std.cli.writeText": (t) => (host.write(t, false), null),
    "std.cli.readLine": () => host.readLine(),
    "std.cli.readAll": () => { let all = "", l; while ((l = host.readLine()) !== null) all += l + "\n"; return all; },
    "std.cli.readText": () => { const l = host.readLine(); return l === null ? "" : l + "\n"; },
    "std.cli.isTerminal": () => true,
    "std.cli.frogPath": () => host.frogPath ?? null,
    "std.process.run": (p, a) => host.run(p, a ?? []) ?? fail("FLET3005", "Process could not be started."),
    "std.process.output": (p, a) => host.output(p, a ?? []) ?? fail("FLET3005", "Process could not be started."),
    "nativeplatform.name": () => "linux",
    "nativeplatform.form": () => "desktop",
  };
};
Object.assign(NATIVE, systemNatives($E, host), { "std.print": (...a) => (host.write(a.map($Sh).join(" ") + "\n", false), null) });
