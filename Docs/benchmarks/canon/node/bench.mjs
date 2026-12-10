// The Node reference of the Canon benchmarks: the same cases, data and checks as ../flet, one case per process
// (`node bench.mjs <case> [workdir]`), printing `RESULT name check t1 … t5` (ms) after one warmup run.
// Node's standard library only. No BLAKE3 and no decimal type in it: those cases are not run here.
import { createHash, createCipheriv, createDecipheriv } from "node:crypto";
import { gzipSync, gunzipSync } from "node:zlib";
import { mkdirSync, writeFileSync, readFileSync, unlinkSync } from "node:fs";
import { join } from "node:path";
import { performance } from "node:perf_hooks";

const [name, work = "work"] = process.argv.slice(2);

function bench(caseName, kernel) {
    let check = kernel();
    let line = "";
    for (let r = 0; r < 5; r++) {
        const start = performance.now();
        check = kernel();
        line += " " + (performance.now() - start);
    }
    console.log(`RESULT ${caseName} ${check}${line}`);
}

// The same pseudo-random words in every language: an LCG modulo 2^31 (its low 31 bits need only Math.imul).
function words(count, separator) {
    const out = new Array(count);
    let seed = 12345;
    for (let i = 0; i < count; i++) {
        seed = ((Math.imul(seed, 1103515245) + 12345) >>> 0) & 0x7fffffff;
        out[i] = "w" + (seed % 100000);
    }
    return out.join(separator);
}

function hundredMegabytes() {
    const data = Buffer.alloc(104857600);
    data.fill("0123456789abcdef");
    return data;
}

switch (name) {
    case "json100k": {
        const doc = [];
        for (let i = 0; i < 100000; i++) doc.push({ id: i, name: "frog " + i, score: i * 7 % 1000, ok: i % 3 === 0 });
        bench(name, () => {
            const text = JSON.stringify(doc);
            const back = JSON.parse(text);
            return back.length === 100000 ? text.length : -2;
        });
        break;
    }
    case "csv100k": {
        const lines = [];
        for (let i = 0; i < 100000; i++) lines.push(`${i},frog ${i},${i * 7 % 1000},${i % 10 === 0 ? "ten" : "plain"}\n`);
        const text = lines.join("");
        bench(name, () => {
            const rows = [];
            for (const line of text.split("\n")) if (line.length > 0) rows.push(line.split(","));
            let total = 0;
            for (const row of rows) for (const field of row) total += field.length;
            return rows.length === 100000 ? total : -2;
        });
        break;
    }
    case "gzip10mb": {
        const data = Buffer.from(words(1450000, " "), "utf8");
        bench(name, () => gunzipSync(gzipSync(data, { level: 6 })).length);
        break;
    }
    case "sha256_100mb": {
        const data = hundredMegabytes();
        bench(name, () => createHash("sha256").update(data).digest().readUInt32BE(0));
        break;
    }
    case "aesgcm_100mb": {
        const data = hundredMegabytes();
        const key = Buffer.from("k".repeat(32)), nonce = Buffer.from("n".repeat(12));
        bench(name, () => {
            const c = createCipheriv("aes-256-gcm", key, nonce);
            const sealed = Buffer.concat([c.update(data), c.final()]);
            const tag = c.getAuthTag();
            const d = createDecipheriv("aes-256-gcm", key, nonce);
            d.setAuthTag(tag);
            return Buffer.concat([d.update(sealed), d.final()]).length;
        });
        break;
    }
    case "files1000": {
        const folder = join(work, "files");
        mkdirSync(folder, { recursive: true });
        const body = "ribbit ".repeat(146);
        bench(name, () => {
            for (let i = 0; i < 1000; i++) writeFileSync(join(folder, `f${i}.txt`), body);
            let total = 0;
            for (let i = 0; i < 1000; i++) total += readFileSync(join(folder, `f${i}.txt`), "utf8").length;
            for (let i = 0; i < 1000; i++) unlinkSync(join(folder, `f${i}.txt`));
            return total;
        });
        break;
    }
    case "regex10mb": {
        const text = words(1450000, " ");
        const simple = /w9[0-9][0-9][0-9][0-9] /g;
        bench(name, () => (text.match(simple) ?? []).length);
        break;
    }
    default:
        console.error("unknown case " + name);
        process.exit(3);
}
