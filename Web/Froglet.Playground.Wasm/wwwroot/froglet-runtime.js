// Starts the .NET browser-wasm runtime that carries Froglet and calls its exports.
//
// Used by froglet-worker.js (the normal case: the runtime lives in a worker) and directly by
// froglet-playground.js when a page asks for { isolation: "none" }. Pages should not import it:
// froglet-playground.js is the API.

import { dotnet } from "./_framework/dotnet.js";

/**
 * Boots the runtime once and returns a synchronous dispatcher.
 * @returns {Promise<{ info: object, bootMs: number, handle(op: string, args: object): object }>}
 */
export async function startFrogletRuntime() {
    const start = performance.now();
    const runtime = await dotnet.create();
    const config = runtime.getConfig();
    const assemblyExports = await runtime.getAssemblyExports(config.mainAssemblyName);
    const program = assemblyExports.Froglet.Playground.Wasm.Program;
    const info = JSON.parse(program.Info());

    function handle(op, args = {}) {
        switch (op) {
            case "compile":
                return JSON.parse(program.Compile(String(args.source ?? "")));
            case "run":
                return JSON.parse(program.Run(
                    String(args.source ?? ""),
                    args.stdin == null ? null : String(args.stdin),
                    Number(args.maxInstructions ?? 0),
                    Number(args.maxOutputChars ?? 0) | 0,
                    args.traceValues === true));
            case "request":
                // A whole Froglet.CodeRun request: several files, stdin, declared capabilities, budget, trace.
                return JSON.parse(program.RunRequest(JSON.stringify(args.request ?? {})));
            case "packages":
                return JSON.parse(program.LoadPackages(JSON.stringify(args.packages ?? [])));
            case "lsp":
                return JSON.parse(program.Lsp(
                    typeof args.message === "string" ? args.message : JSON.stringify(args.message)));
            case "info":
                return JSON.parse(program.Info());
            default:
                throw new Error(`unknown op '${op}'`);
        }
    }

    return { info, bootMs: performance.now() - start, handle };
}
