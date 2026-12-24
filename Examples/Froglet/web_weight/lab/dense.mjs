// dense.mjs <built folder> [<module>]: how small the same instructions get when they are written for the compressor: the operations in one
// row, each kind of operand in a row of its own (numbers of 7 bits, jumps counted from where they stand, constants from the last
// one named), names of functions left out, the tables column by column. Nothing here can be run: it says what a better
// bytecode format would gain at most, before anyone writes one.
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { CONST_A, JUMPS, read, size } from "./ir.mjs";
import * as passes from "./passes.mjs";

const [folder] = process.argv.slice(2), file = readdirSync(folder).find((f) => f.endsWith(".js") && !f.startsWith("froglet-") && readFileSync(path.join(folder, f), "utf8").includes("= run("));
const whole = size(readFileSync(path.join(folder, file), "utf8")), show = (name, s) => console.log(`${name.padEnd(64)} ${s.join("/").padEnd(26)} ${((100 * s[1]) / whole[1] - 100).toFixed(1)} % of gzip`);
show("the module as built", whole);
const P = passes.dead(read(path.join(folder, file))), { M } = P;

const rows = (named) => {
    const streams = new Map(), put = (name, n) => { let s = streams.get(name); if (!s) streams.set(name, (s = [])); let u = n < 0 ? -n * 2 - 1 : n * 2; if (["op", "k", "n1"].includes(name)) u = n; while (u > 127) { s.push((u & 127) | 128); u = Math.floor(u / 128); } s.push(u); };
    const ops = new Map(), consts = [], constOf = new Map(); let last = 0;
    const op = (o) => { if (!ops.has(o)) ops.set(o, ops.size); return ops.get(o); };
    const K = (k) => { if (!constOf.has(k)) { constOf.set(k, consts.length); consts.push(M.consts[k]); } return constOf.get(k); };
    const NOTHING = new Set(["Pop", "Return", "Add", "Subtract", "Multiply", "Divide", "Remainder", "Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual", "Not", "ToBoolean", "GetIndex", "SetIndex", "Duplicate", "Negate", "LeaveTry", "Halt", "LoadReference", "StoreReference", "StoreReferenceDiscard"]);
    for (const f of [P.top, ...P.funcs]) {
        put("n", f.code.length);
        f.code.forEach(({ o, a, b }, i) => {
            put("op", op(o));
            if (NOTHING.has(o) && !a && !b) return;
            if (JUMPS.has(o)) put("jump", a - i);
            else if (CONST_A.has(o)) { const k = K(a); put("k", k === consts.length - 1 && constOf.size === consts.length && k > last ? 0 : k + 1); last = Math.max(last, k); }
            else put(/Local/.test(o) ? "local" : /Global/.test(o) ? "global" : o === "CallFlet" || o === "MakeClosure" ? "f" : o, a);
            if (o === "EnterTry") put("try", K(b)); else if (["CallFlet", "CallNative", "CallObjectMethod", "CallNativeMethod", "CallValue", "GetObjectField", "SetObjectField", "InitializeObjectField", "GetRecordField", "MakeRecord", "MakeEnum", "GetEnumPayload"].includes(o) || b) put(`b${o}`, b);
        });
    }
    const code = Buffer.concat([...streams.values()].map((s) => Buffer.from(s)));
    const column = (list) => JSON.stringify(list), F = P.funcs;
    const tables = [column([...ops.keys()]), column(consts.filter((c) => typeof c === "string")), column(consts.filter((c) => typeof c !== "string")), named ? column(F.map((f) => f.name)) : "", column(F.map((f) => f.params)), column(F.map((f) => f.locals)), column(F.map((f) => f.cells)), column(F.map((f) => f.caps)), column(F.map((f) => f.pt)), column(F.map((f) => f.rt)), JSON.stringify(M.records), JSON.stringify(M.enums), JSON.stringify(M.classes), JSON.stringify(M.types), JSON.stringify(M.natives)].join("\n");
    return [code, tables];
};
const both = (a, b) => a.map((x, i) => x + b[i]);
const [code, tables] = rows(true), joined = (x, y) => size(Buffer.concat([x, Buffer.from(y)]));
show("rows of operations and operands (binary), tables by column", joined(code, tables)); show("  of which the instructions, alone", size(code)); show("  of which the tables, alone", size(tables));
const [c2, t2] = rows(false); show("the same without the names of functions", joined(c2, t2)); show("the same in base64, inside a module", size(c2.toString("base64") + t2));
for (const name of ["checks", "stores", "constants", "merge"]) if (typeof passes[name] === "function") try { passes[name](P); } catch (e) { console.log(name, "left out:", e.message); }
const [c3, t3] = rows(false); show("the same after the passes of passes.mjs", joined(c3, t3));
