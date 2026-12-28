// A built module as functions whose jumps are places of the same function, and back to the format the machine reads.
import { readFileSync } from "node:fs";
import { gzipSync, brotliCompressSync, constants as Z } from "node:zlib";
export const size = (s) => { const b = Buffer.from(s); return [b.length, gzipSync(b, { level: 9 }).length, brotliCompressSync(b, { params: { [Z.BROTLI_PARAM_QUALITY]: 11, [Z.BROTLI_PARAM_SIZE_HINT]: b.length } }).length]; };
export const CONST_A = new Set(["LoadConstant", "CheckType", "TypeIs", "CastType", "CallObjectMethod", "CallNativeMethod", "GetNativeProperty", "CreateNativePropertyReference"]);
export const JUMPS = new Set(["Jump", "JumpIfFalse", "EnterTry"]);
export function read(file) {
  const text = readFileSync(file, "utf8"), a = text.indexOf("run(") + 4, b = text.lastIndexOf("]});") + 2, M = JSON.parse(text.slice(a, b));
  for (const c of M.classes) c[3] = Object.assign(Object.create(null), c[3]); // its methods alone: no toString that every object has
  const n = M.code.length / 3, order = M.funcs.map((f, i) => [f[1], i]).sort((x, y) => x[0] - y[0]);
  const spanOf = new Map(order.map(([e, i], k) => [i, [e, k + 1 < order.length ? order[k + 1][0] : n]]));
  const body = (s, e) => { const out = []; for (let i = s; i < e; i++) { const o = M.ops[M.code[i * 3]]; let x = M.code[i * 3 + 1], y = M.code[i * 3 + 2]; if (JUMPS.has(o)) x -= s; out.push({ o, a: x, b: y }); } return out; };
  return { head: text.slice(0, a), tail: text.slice(b), M, top: { name: "(top)", code: body(0, order[0]?.[0] ?? n), locals: M.topLocals, params: 0, cells: [], caps: [], pt: [], rt: -1 },
    funcs: M.funcs.map((f, i) => ({ name: f[0], params: f[2], locals: f[3], cells: f[4], caps: f[5], pt: f[6], rt: f[7], more: f.slice(8), code: body(...spanOf.get(i)) })) };
}
/** The module's object in the machine's own format: positions, constants and operations numbered again by first use. */
export function build(P, { names = true } = {}) {
  const { M } = P, ops = [], opOf = new Map(), consts = [], constOf = new Map(), code = [], natives = {};
  const K = (k) => { if (!constOf.has(k)) { constOf.set(k, consts.length); consts.push(M.consts[k]); } return constOf.get(k); };
  const put = (list) => { const at = code.length / 3; for (const { o, a, b } of list) { if (!opOf.has(o)) { opOf.set(o, ops.length); ops.push(o); } let x = a, y = b; if (JUMPS.has(o)) x += at; if (o === "EnterTry") y = K(b); if (CONST_A.has(o)) x = K(a); if (o === "CallNative") natives[a] = M.natives[a]; code.push(opOf.get(o), x, y); } return at; };
  put(P.top.code);
  const funcs = P.funcs.map((f) => { const at = put(f.code); return [names ? f.name : f.name, at, f.params, f.locals, f.cells, f.caps, f.pt, f.rt, ...f.more]; });
  return { ...M, ops, natives, consts, funcs, code };
}
/** The text PageWriter.flet writes: a line for each part, 64 instructions to a line. */
export function write(P, B) {
  const lines = [`{"ops":${JSON.stringify(B.ops)},`]; if (B.errors) lines.push(`"errors":${JSON.stringify(B.errors)},`);
  lines.push(`"globals":${B.globals},"top":0,"topLocals":${B.topLocals},"app":${B.app},"start":${B.start},`, `"natives":${JSON.stringify(B.natives)},`, `"records":[${B.records.map((r) => JSON.stringify(r)).join(",\n")}],`, `"enums":[${B.enums.map((r) => JSON.stringify(r)).join(",\n")}],`, `"classes":[${B.classes.map((r) => JSON.stringify(r)).join(",\n")}],`, `"consts":${JSON.stringify(B.consts)},`);
  if (B.types) lines.push(`"types":${JSON.stringify(B.types)},`);
  lines.push(`"funcs":[${B.funcs.map((f) => JSON.stringify(f)).join(",\n")}],`);
  const c = []; for (let i = 0; i < B.code.length; i += 192) c.push(B.code.slice(i, i + 192).join(","));
  return P.head + lines.join("\n") + `\n"code":[${c.join(",\n")}]}` + P.tail;
}
