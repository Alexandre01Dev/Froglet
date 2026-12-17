// page_size.mjs <folder>...: the weight of what `frog build --target web` wrote, for Tools/FrogCliSelfHost/tests/PageSize.sh.
// For each folder, one line per file (its path in the folder, sorted) and a line "total": bytes raw, with gzip -9 and
// with brotli quality 11, as Node's own zlib makes them. Only measuring: frog does not need Node.
import { readdirSync, readFileSync, statSync } from "node:fs";
import { join, relative } from "node:path";
import { gzipSync, brotliCompressSync, constants } from "node:zlib";

function files(folder) {
    const out = [];
    const walk = (dir) => {
        for (const name of readdirSync(dir).sort()) {
            const path = join(dir, name);
            if (statSync(path).isDirectory()) walk(path);
            else out.push(path);
        }
    };
    walk(folder);
    return out.sort();
}

export function sizes(bytes) {
    const gz = gzipSync(bytes, { level: 9 }).length;
    const br = brotliCompressSync(bytes, {
        params: {
            [constants.BROTLI_PARAM_QUALITY]: 11,
            [constants.BROTLI_PARAM_SIZE_HINT]: bytes.length,
        },
    }).length;
    return [bytes.length, gz, br];
}

const row = (name, [raw, gz, br]) =>
    "  " + name.padEnd(28) + String(raw).padStart(9) + String(gz).padStart(9) + String(br).padStart(9);

for (const folder of process.argv.slice(2)) {
    const total = [0, 0, 0];
    console.log("  " + "file".padEnd(28) + "raw".padStart(9) + "gzip-9".padStart(9) + "br-11".padStart(9));
    for (const path of files(folder)) {
        const s = sizes(readFileSync(path));
        for (let i = 0; i < 3; i++) total[i] += s[i];
        console.log(row(relative(folder, path), s));
    }
    console.log(row("total", total));
}
