#!/usr/bin/env node
// Static server for the published playground, behaving like a production static host:
// precompressed Brotli/gzip when the browser accepts it, the MIME types the runtime needs,
// long caching for fingerprinted framework files. No COOP/COEP: the runtime is single
// threaded and uses no SharedArrayBuffer (pass --isolate to add them anyway).
//
//   node Web/Froglet.Playground.Wasm/serve.mjs [--port=8090] [--config=Release] [--root=<dir>]
//                                              [--no-compression] [--isolate]

import { createServer } from "node:http";
import { readFile, stat } from "node:fs/promises";
import { existsSync } from "node:fs";
import { dirname, extname, join, normalize, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";

const projectDir = dirname(fileURLToPath(import.meta.url));
const args = new Map(process.argv.slice(2).map(arg => {
    const [key, ...value] = arg.replace(/^--/, "").split("=");
    return [key, value.length ? value.join("=") : "true"];
}));
const port = Number(args.get("port") ?? 8090);
const config = args.get("config") ?? "Release";
const root = resolve(args.get("root") ?? join(projectDir, "bin", config, "net10.0", "publish", "wwwroot"));
const compression = args.get("no-compression") !== "true";
const isolate = args.get("isolate") === "true";

if (!existsSync(join(root, "_framework", "dotnet.js"))) {
    console.error(`[serve] nothing published in ${root} — first:`);
    console.error(`  DOTNET_ROOT=$HOME/.dotnet $HOME/.dotnet/dotnet publish Web/Froglet.Playground.Wasm -c ${config}`);
    process.exit(2);
}

const mimeTypes = {
    ".html": "text/html; charset=utf-8",
    ".js": "text/javascript; charset=utf-8",
    ".mjs": "text/javascript; charset=utf-8",
    ".css": "text/css; charset=utf-8",
    ".json": "application/json",
    ".wasm": "application/wasm",
    ".dat": "application/octet-stream",
    ".svg": "image/svg+xml",
    ".png": "image/png",
    ".flet": "text/plain; charset=utf-8",
    ".md": "text/markdown; charset=utf-8",
};

const server = createServer(async (request, response) => {
    const url = new URL(request.url, "http://localhost");
    let relative = decodeURIComponent(url.pathname);
    if (relative.endsWith("/")) relative += "index.html";
    const path = normalize(join(root, relative));
    if (path !== root && !path.startsWith(root + sep)) {
        response.writeHead(403).end();
        return;
    }

    try {
        if (!(await stat(path)).isFile()) throw new Error("not a file");
    } catch {
        response.writeHead(404).end();
        return;
    }

    const headers = {
        "Content-Type": mimeTypes[extname(path)] ?? "application/octet-stream",
        "Vary": "Accept-Encoding",
        // Fingerprinted framework files never change under their name.
        "Cache-Control": /\/_framework\/.+\.[a-z0-9]{10}\.(wasm|js)$/.test(relative)
            ? "public, max-age=31536000, immutable"
            : "no-cache",
    };
    if (isolate) {
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Embedder-Policy"] = "require-corp";
    }

    let body = null;
    const accepted = String(request.headers["accept-encoding"] ?? "");
    if (compression) {
        for (const [encoding, suffix] of [["br", ".br"], ["gzip", ".gz"]]) {
            if (accepted.includes(encoding) && existsSync(path + suffix)) {
                body = await readFile(path + suffix);
                headers["Content-Encoding"] = encoding;
                break;
            }
        }
    }
    body ??= await readFile(path);
    headers["Content-Length"] = body.length;
    response.writeHead(200, headers);
    response.end(request.method === "HEAD" ? undefined : body);
});

server.listen(port, "127.0.0.1", () => {
    const address = server.address();
    console.log(`[serve] Froglet Playground → http://127.0.0.1:${address.port}/  (${root})`);
});
