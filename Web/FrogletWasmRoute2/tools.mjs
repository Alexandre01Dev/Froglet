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
