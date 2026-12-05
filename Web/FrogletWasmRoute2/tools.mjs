// Where compare.mjs finds the programs it runs (dotnet, emcc, clang): absolute paths, resolved once from a fixed list
// of directories and never from PATH, so a directory someone put on PATH cannot run its own "dotnet" in their place.
// Each tool can be pointed elsewhere with an environment variable, which must then hold an absolute path.
import { accessSync, constants, statSync } from "node:fs";
import { homedir } from "node:os";
import { isAbsolute, join } from "node:path";

/** The directories searched, in order: per-user installs first, then the system's usual ones. */
export function toolDirectories(home = homedir()) {
    return [
        join(home, ".dotnet"),
        join(home, "emsdk", "upstream", "emscripten"),
        "/opt/homebrew/bin",
        "/usr/local/bin",
        "/usr/local/share/dotnet",
        "/usr/share/dotnet",
        "/usr/lib/dotnet",
        "/usr/bin",
    ];
}

/** Whether `path` is a file this user may execute. */
export function isExecutableFile(path) {
    try {
        if (!statSync(path).isFile()) return false;
        accessSync(path, constants.X_OK);
        return true;
    } catch {
        return false;
    }
}

/**
 * The absolute path of the tool `name`: `override` when given (it must be absolute and executable), else the first
 * executable `name` in `directories`; relative directories are skipped. Throws when there is none: never falls back
 * to a bare name, which the system would look up on PATH.
 */
export function resolveTool(name, { override, overrideVariable, directories = toolDirectories(), isExecutable = isExecutableFile } = {}) {
    const hint = overrideVariable ? `; set ${overrideVariable} to its absolute path` : "";
    if (override !== undefined && override !== "") {
        if (!isAbsolute(override))
            throw new Error(`${overrideVariable ?? name}='${override}' is not an absolute path`);
        if (!isExecutable(override))
            throw new Error(`${overrideVariable ?? name}='${override}' is not an executable file`);
        return override;
    }
    for (const directory of directories) {
        if (!isAbsolute(directory)) continue;
        const candidate = join(directory, name);
        if (isExecutable(candidate)) return candidate;
    }
    throw new Error(`${name} was not found in ${directories.join(", ")}${hint}`);
}

/** The browsers compare.mjs tries when FROG_WASM_BROWSER is not set, in order. */
export const DEFAULT_BROWSERS = [
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser",
];

/**
 * The browser the Chromium row runs in, as an absolute path, or null when there is none (the row is then skipped).
 * `override` (FROG_WASM_BROWSER) must be the absolute path of an executable file: anything else is refused with an
 * error, never looked up on PATH nor silently replaced by a default browser.
 */
export function resolveBrowser({ override, candidates = DEFAULT_BROWSERS, isExecutable = isExecutableFile } = {}) {
    if (override !== undefined && override !== "") {
        if (!isAbsolute(override))
            throw new Error(`FROG_WASM_BROWSER='${override}' is not an absolute path; set it to the browser's executable`);
        if (!isExecutable(override))
            throw new Error(`FROG_WASM_BROWSER='${override}' is not an existing executable file`);
        return override;
    }
    return candidates.find(candidate => isAbsolute(candidate) && isExecutable(candidate)) ?? null;
}
