// Runs both sides of cases.mjs and compares what they say with recorded.json.
//
//   FROG=<frog> TSC=<tsc> KOTLINC=<kotlinc> node Site/data/side-by-side/check.mjs            every program, on every side
//   node Site/data/side-by-side/check.mjs --only java,rust                  some of them
//   node Site/data/side-by-side/check.mjs --record                         writes recorded.json from what was seen
//   node Site/data/side-by-side/check.mjs --words                          no program: only that each line shown is in its file
//
// It asks for frog, node, python3, tsc 5, a JDK 25, kotlinc, rustc, swiftc and the .NET SDK. The programs run in a folder of their own, which is
// taken away at the end.
import { execFile } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { cases, NAMES } from "./cases.mjs";

const here = import.meta.dirname, args = process.argv.slice(2), value = (name) => (args.includes(name) ? args[args.indexOf(name) + 1] : "");
const recorded = path.join(here, "recorded.json"), FROG = process.env.FROG || "frog", TSC = process.env.TSC || "tsc", KOTLINC = process.env.KOTLINC || "kotlinc";

/** The text of a program once a turn has changed it. */
export function textOf(side, turn) {
    let text = fs.readFileSync(path.join(here, "programs", turn.file ?? side.file), "utf8").trimEnd() + "\n";
    for (const [from, to] of turn.change ?? []) {
        if (text.split(from).length !== 2) throw Error(`${turn.file ?? side.file} must hold this once: ${from}`);
        text = text.replace(from, () => to);
    }
    for (const line of turn.show ?? []) if (!text.includes(line)) throw Error(`${turn.file ?? side.file} does not hold what is shown of it: ${line}`);
    return text;
}
/** Every program there is to run: { key, language, text, builds, test }. */
export const programs = () => cases.flatMap((one) => [{ ...one.froglet, language: "froglet" }, ...one.beside].flatMap((side) =>
    Object.entries(side.turns).map(([name, turn]) => ({ key: `${one.id}/${name}/${side.language}`, language: side.language, text: textOf(side, turn), builds: turn.builds === true, test: turn.test === true }))));

const run = (command, list, cwd) => new Promise((done) => execFile(command, list, { cwd, timeout: 150000, env: { ...process.env, DOTNET_NOLOGO: "1", DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_CLI_UI_LANGUAGE: "en-US" } },
    (error, out, err) => done({ code: error ? error.code ?? 1 : 0, out: String(out).trim(), all: `${out}\n${err}` })));
const PROJECT = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><LangVersion>14</LangVersion><ImplicitUsings>enable</ImplicitUsings><NuGetAudit>false</NuGetAudit></PropertyGroup></Project>';

/** The commands of each language, as a page shows them. */
export const HOW = {
    froglet: "frog run --native main.flet", java: "java Main.java", kotlin: "kotlinc main.kt -include-runtime -d main.jar && java -jar main.jar", javascript: "node main.mjs", python: "python3 main.py", typescript: "tsc --strict --target ES2022 --noEmitOnError main.ts && node main.js",
    rust: "rustc main.rs && ./main", swift: "swiftc main.swift && ./main", csharp: "dotnet run",
};
/** How each language builds then runs a program, and how its first error is read: its code, then its sentence. */
const ways = {
    froglet: { file: "main.flet", build: [FROG, ["check", "--no-fix", "main.flet"]], go: [FROG, ["run", "--native", "main.flet"]], error: /error (FLET\d+): (.+)/ },
    java: { file: "Main.java", go: ["java", ["Main.java"]], error: /error: (.+)/ },
    kotlin: { file: "main.kt", build: [KOTLINC, ["main.kt", "-include-runtime", "-d", "main.jar"]], go: ["java", ["-jar", "main.jar"]], error: /error: (.+)/ },
    javascript: { file: "main.mjs", go: ["node", ["main.mjs"]], error: /(\w*Error): (.+)/ },
    python: { file: "main.py", go: ["python3", ["-I", "main.py"]], error: /(\w*Error): (.+)/ },
    typescript: { file: "main.ts", build: [TSC, ["--strict", "--target", "ES2022", "--noEmitOnError", "--skipLibCheck", "main.ts"]], go: ["node", ["main.js"]], error: /error (TS\d+): (.+)/ },
    rust: { file: "main.rs", build: ["rustc", ["main.rs", "-o", "main"]], go: ["./main", []], error: /error\[(E\d+)\]: (.+)/ },
    swift: { file: "main.swift", build: ["swiftc", ["main.swift", "-o", "main"]], go: ["./main", []], error: /(error): (.+)/ },
    csharp: { file: "Program.cs", build: ["dotnet", ["build", "-v", "q", "-o", "out"]], go: ["dotnet", ["out/side.dll"]], error: /error (CS\d+): (.+?)(?: \[|$)|Unhandled exception\. System\.(\w+): (.+)/m, warning: /warning (CS\d+): (.+?)(?: \[|$)/m },
};
async function see({ language, text, builds, test }, folder) {
    const way = ways[language];
    fs.mkdirSync(folder, { recursive: true });
    fs.writeFileSync(path.join(folder, way.file), text);
    if (language === "csharp") fs.writeFileSync(path.join(folder, "side.csproj"), PROJECT);
    const wrong = (seen) => { const m = way.error.exec(seen.all); if (!m) throw Error(seen.all.slice(0, 600)); return { refused: m[1] ?? m[3], says: (m[2] ?? m[4]).trim() }; };
    let notes = {};
    if (way.build) {
        const built = await run(...way.build, folder);
        if (built.code !== 0) return wrong(built);
        const warned = way.warning?.exec(built.all);
        if (warned) notes = { warned: warned[1], warns: warned[2].trim() };
        if (builds) return { built: true, ...notes };
    }
    const seen = await run(...(test ? [FROG, ["test", way.file]] : way.go), folder);
    // `frog test` ends with how long it took, which is never the same: only its verdict is kept.
    if (test && seen.code === 0) return { prints: /^\d+ tests? passed$/m.exec(seen.out)[0] };
    return seen.code !== 0 ? { ...wrong(seen), running: true, ...notes } : { prints: seen.out, ...notes };
}

if (process.argv[1] === import.meta.filename) {
    const only = value("--only").split(",").filter(Boolean), all = programs().filter(({ key }) => only.length === 0 || only.includes(key.split("/")[0]));
    if (args.includes("--words")) { console.log(`${all.length} programs, and every line shown is in its file`); process.exit(0); }
    const before = fs.existsSync(recorded) ? JSON.parse(fs.readFileSync(recorded, "utf8")) : { seen: {} }, record = args.includes("--record"), root = fs.mkdtempSync(path.join(os.tmpdir(), "side-by-side-"));
    // Two sides may show the same program: it runs once.
    const once = new Map(), seen = {};
    let wrong = 0;
    const next = [...all];
    const work = async () => {
        for (let one = next.shift(); one; one = next.shift()) {
            const same = `${one.language}\n${one.builds}\n${one.test}\n${one.text}`;
            if (!once.has(same)) once.set(same, see(one, path.join(root, one.key.replaceAll("/", "-"))));
            try { seen[one.key] = await once.get(same); } catch (error) { wrong++; console.log(`FAIL  ${one.key}\n${error.message}`); continue; }
            const now = JSON.stringify(seen[one.key]), was = JSON.stringify(before.seen[one.key]);
            if (!record && now !== was) { wrong++; console.log(`FAIL  ${one.key}\n      recorded ${was}\n      now      ${now}`); } else console.log(`ok    ${one.key}  ${seen[one.key].refused ?? (seen[one.key].prints ?? "builds").replaceAll("\n", " / ")}`);
        }
    };
    try { await Promise.all([work(), work(), work()]); } finally { fs.rmSync(root, { recursive: true, force: true }); }
    if (record && wrong === 0) {
        const first = async (command, list) => (await run(command, list, here)).all.trim().split("\n")[0];
        const versions = Object.fromEntries(await Promise.all([["froglet", FROG, "--version"], ["javascript", "node", "--version"], ["python", "python3", "--version"], ["java", "java", "--version"], ["kotlin", KOTLINC, "-version"], ["typescript", TSC, "--version"], ["rust", "rustc", "--version"], ["swift", "swiftc", "--version"], ["csharp", "dotnet", "--version"]].map(async ([id, command, option]) => [id, await first(command, [option])])));
        const order = programs().map(({ key }) => key), kept = { ...before.seen, ...seen };
        fs.writeFileSync(recorded, JSON.stringify({ about: "What each program of cases.mjs printed, or how it was refused. Written by check.mjs --record.", date: new Date().toISOString().slice(0, 10), machine: `${os.type() === "Darwin" ? "macOS" : os.type()} ${os.arch()}`, versions, seen: Object.fromEntries(order.filter((key) => kept[key]).map((key) => [key, kept[key]])) }, null, 1) + "\n");
    }
    console.log(`${Object.keys(seen).length} of ${all.length} programs, ${wrong} wrong (${Object.keys(NAMES).length} languages)`);
    process.exitCode = wrong ? 1 : 0;
}
