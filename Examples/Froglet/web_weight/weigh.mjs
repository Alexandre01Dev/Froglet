// weigh.mjs <built folder>...: what a page written by `frog build --target web` makes a browser load, by kind, in bytes raw,
// with gzip -9 and with brotli 11 (each file compressed alone, as a server sends it, by Node's zlib with the settings of
// Tools/FrogCliSelfHost/tests/page_size.mjs).
//
//   machine      what the frog brings: froglet-*.js
//   javascript   the program: every other .js the page loads
//   css, html    the style sheets and the page itself
//   later        the .js the page loads only when it needs it: import("./x.js")
//
// The page is index.html, else the folder's only .html, else the one named like its module. A folder without a page is
// weighed by its .js files. Files that no page loads (a second copy of a page or a sheet) are left out and named.
import { createHash } from "node:crypto";
import { existsSync, readFileSync, readdirSync, statSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { brotliCompressSync, constants, gzipSync } from "node:zlib";

const known = new Map(); // brotli 11 takes seconds for a large module: a text is compressed once
let knownFile = null;
/** Remembers the sizes in a file from one run to the next. */
export function rememberSizes(file) {
    knownFile = file;
    if (existsSync(file)) for (const [key, size] of Object.entries(JSON.parse(readFileSync(file, "utf8")))) known.set(key, size);
}
/** [raw, gzip -9, brotli 11] of a text or of bytes. */
export function sizes(content) {
    const bytes = Buffer.from(content), key = createHash("sha1").update(bytes).digest("hex");
    if (!known.has(key)) {
        const brotli = brotliCompressSync(bytes, { params: { [constants.BROTLI_PARAM_QUALITY]: 11, [constants.BROTLI_PARAM_SIZE_HINT]: bytes.length } });
        known.set(key, [bytes.length, gzipSync(bytes, { level: 9 }).length, brotli.length]);
        if (knownFile) writeFileSync(knownFile, JSON.stringify(Object.fromEntries(known)));
    }
    return known.get(key);
}

export const KINDS = ["javascript", "machine", "css", "html", "later"];
const kindOf = (file) => file.endsWith(".html") ? "html" : file.endsWith(".css") ? "css" : /(^|\/)froglet-[^/]*\.js$/.test(file) ? "machine" : /\.m?js$/.test(file) ? "javascript" : null;

const walk = (folder, at = "") => readdirSync(path.join(folder, at)).sort().flatMap((name) => {
    const file = at ? `${at}/${name}` : name;
    return statSync(path.join(folder, file)).isDirectory() ? walk(folder, file) : [file];
});

/** The page a folder shows. */
export function pageOf(folder) {
    const pages = walk(folder).filter((file) => file.endsWith(".html"));
    return pages.find((p) => p === "index.html") ?? (pages.length === 1 ? pages[0] : pages.find((p) => existsSync(path.join(folder, p.replace(/html$/, "js")))) ?? null);
}

/** What `page` makes a browser load: file -> kind, with "later" for what waits for an import(). */
export function loadedBy(folder, page) {
    const loaded = new Map(), all = walk(folder);
    const local = (from, address) => {
        if (/^[a-z]+:|^\/\/|^#/.test(address)) return null;
        const file = path.posix.normalize(path.posix.join(path.posix.dirname(from), address.replace(/[?#].*$/, "")));
        return existsSync(path.join(folder, file)) ? file : null;
    };
    const take = (file, later) => {
        if (file === null || (loaded.has(file) && (later || loaded.get(file) !== "later"))) return;
        const kind = kindOf(file);
        if (kind === null) return;
        loaded.set(file, later && kind !== "css" ? "later" : kind);
        const text = readFileSync(path.join(folder, file), "utf8");
        if (kind === "html") {
            for (const [, address] of text.matchAll(/<(?:script|link)\b[^>]*?\s(?:src|href)=["']?([^"'\s>]+)/g)) take(local(file, address), later);
        } else if (kind !== "css") {
            for (const [, address] of text.matchAll(/(?:^|[;}\n])\s*(?:import|export)\s*(?:[\w$*{}\s,]+?from\s*)?["']([^"'\n]+)["']/g)) take(local(file, address), later);
            for (const [, address] of text.matchAll(/\bimport\(\s*["']([^"'\n]+)["']\s*\)/g)) take(local(file, address), true);
        }
    };
    if (page) take(page, false); else for (const file of all) if (kindOf(file) && !file.endsWith(".html")) take(file, false);
    // A site's own page names no sheet: the build writes them beside it, for the page's author to link.
    if (page && ![...loaded.values()].includes("css")) {
        const seen = new Set();
        for (const file of all) if (file.endsWith(".css")) {
            const text = readFileSync(path.join(folder, file), "utf8");
            if (!seen.has(text)) { seen.add(text); loaded.set(file, "css"); }
        }
    }
    return loaded;
}

/** {page, files: {file: [kind, raw, gzip, brotli]}, kinds: {kind: [raw, gzip, brotli]}, total, unused}; total without `later`. */
export function weigh(folder, page = pageOf(folder)) {
    const files = {}, kinds = Object.fromEntries(KINDS.map((k) => [k, [0, 0, 0]])), total = [0, 0, 0], loaded = loadedBy(folder, page);
    for (const [file, kind] of loaded) {
        const size = sizes(readFileSync(path.join(folder, file)));
        files[file] = [kind, ...size];
        size.forEach((n, i) => { kinds[kind][i] += n; if (kind !== "later") total[i] += n; });
    }
    return { page, files, kinds, total, unused: walk(folder).filter((file) => !loaded.has(file)) };
}

export const number = (n) => String(n).replace(/\B(?=(\d{3})+$)/g, ",");
export const cell = (size) => size[0] === 0 ? "–" : size.map(number).join(" / ");

/** The weights as lines: a row for each kind that has something, then the total. */
export function table({ kinds, total }) {
    const row = (name, size) => "  " + name.padEnd(12) + size.map((n) => number(n).padStart(12)).join("");
    return ["  " + "".padEnd(12) + ["raw", "gzip -9", "brotli 11"].map((n) => n.padStart(12)).join(""),
        ...KINDS.filter((k) => kinds[k][0] > 0).map((k) => row(k, kinds[k])), row("total", total)].join("\n");
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    if (process.argv.length < 3) { console.error("usage: node weigh.mjs <built folder>..."); process.exit(1); }
    for (const folder of process.argv.slice(2)) {
        const weight = weigh(folder);
        console.log(`${folder} (${weight.page ?? "no page"})\n${table(weight)}${weight.unused.length ? `\n  loaded by no page: ${weight.unused.join(", ")}` : ""}`);
    }
}
