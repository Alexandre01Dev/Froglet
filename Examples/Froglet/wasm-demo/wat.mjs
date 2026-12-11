// A small WebAssembly disassembler: the bytes of a module to WAT text (the MVP, sign extension, saturating
// truncation and bulk memory: what clang -O3 emits for a compute function). Not a full wasm2wat: names come from
// the exports only, and an opcode it does not know ends the function with a comment.
const T = { 0x7f: 'i32', 0x7e: 'i64', 0x7d: 'f32', 0x7c: 'f64', 0x7b: 'v128', 0x70: 'funcref', 0x6f: 'externref' };
const LOADS = ['i32.load', 'i64.load', 'f32.load', 'f64.load', 'i32.load8_s', 'i32.load8_u', 'i32.load16_s', 'i32.load16_u',
  'i64.load8_s', 'i64.load8_u', 'i64.load16_s', 'i64.load16_u', 'i64.load32_s', 'i64.load32_u',
  'i32.store', 'i64.store', 'f32.store', 'f64.store', 'i32.store8', 'i32.store16', 'i64.store8', 'i64.store16', 'i64.store32'];
const NUM = (`i32.eqz i32.eq i32.ne i32.lt_s i32.lt_u i32.gt_s i32.gt_u i32.le_s i32.le_u i32.ge_s i32.ge_u ` +
  `i64.eqz i64.eq i64.ne i64.lt_s i64.lt_u i64.gt_s i64.gt_u i64.le_s i64.le_u i64.ge_s i64.ge_u ` +
  `f32.eq f32.ne f32.lt f32.gt f32.le f32.ge f64.eq f64.ne f64.lt f64.gt f64.le f64.ge ` +
  `i32.clz i32.ctz i32.popcnt i32.add i32.sub i32.mul i32.div_s i32.div_u i32.rem_s i32.rem_u i32.and i32.or i32.xor i32.shl i32.shr_s i32.shr_u i32.rotl i32.rotr ` +
  `i64.clz i64.ctz i64.popcnt i64.add i64.sub i64.mul i64.div_s i64.div_u i64.rem_s i64.rem_u i64.and i64.or i64.xor i64.shl i64.shr_s i64.shr_u i64.rotl i64.rotr ` +
  `f32.abs f32.neg f32.ceil f32.floor f32.trunc f32.nearest f32.sqrt f32.add f32.sub f32.mul f32.div f32.min f32.max f32.copysign ` +
  `f64.abs f64.neg f64.ceil f64.floor f64.trunc f64.nearest f64.sqrt f64.add f64.sub f64.mul f64.div f64.min f64.max f64.copysign ` +
  `i32.wrap_i64 i32.trunc_f32_s i32.trunc_f32_u i32.trunc_f64_s i32.trunc_f64_u i64.extend_i32_s i64.extend_i32_u ` +
  `i64.trunc_f32_s i64.trunc_f32_u i64.trunc_f64_s i64.trunc_f64_u f32.convert_i32_s f32.convert_i32_u f32.convert_i64_s ` +
  `f32.convert_i64_u f32.demote_f64 f64.convert_i32_s f64.convert_i32_u f64.convert_i64_s f64.convert_i64_u f64.promote_f32 ` +
  `i32.reinterpret_f32 i64.reinterpret_f64 f32.reinterpret_i32 f64.reinterpret_i64 ` +
  `i32.extend8_s i32.extend16_s i64.extend8_s i64.extend16_s i64.extend32_s`).split(' ');
const SAT = ['i32.trunc_sat_f32_s', 'i32.trunc_sat_f32_u', 'i32.trunc_sat_f64_s', 'i32.trunc_sat_f64_u',
  'i64.trunc_sat_f32_s', 'i64.trunc_sat_f32_u', 'i64.trunc_sat_f64_s', 'i64.trunc_sat_f64_u'];

export function toWat(bytes) {
  let p = 0;
  const u8 = () => bytes[p++];
  const uleb = () => { let r = 0, s = 0, b; do { b = bytes[p++]; r += (b & 0x7f) * 2 ** s; s += 7; } while (b & 0x80); return r; };
  const sleb = () => { let r = 0n, s = 0n, b; do { b = bytes[p++]; r |= BigInt(b & 0x7f) << s; s += 7n; } while (b & 0x80);
    if (b & 0x40) r -= 1n << s; return r; };
  const name = () => { const n = uleb(); const s = new TextDecoder().decode(bytes.subarray(p, p + n)); p += n; return s; };
  const f64 = () => { const v = new DataView(bytes.buffer, bytes.byteOffset + p, 8).getFloat64(0, true); p += 8; return v; };
  const f32 = () => { const v = new DataView(bytes.buffer, bytes.byteOffset + p, 4).getFloat32(0, true); p += 4; return v; };
  const num = v => Number.isInteger(v) && Math.abs(v) < 1e21 ? v.toFixed(1) : String(v);
  const limits = () => { const f = u8(); const min = uleb(); return f & 1 ? `${min} ${uleb()}` : `${min}`; };

  const types = [], imports = [], funcs = [], exports = [], globals = [], out = [];
  let importedFuncs = 0, memory = null, table = null;
  const fnames = new Map();
  if (u8() !== 0 || u8() !== 0x61 || u8() !== 0x73 || u8() !== 0x6d) return ';; not a WebAssembly module';
  p = 8;
  const bodies = [];
  while (p < bytes.length) {
    const id = u8(), size = uleb(), end = p + size;
    if (id === 1) for (let n = uleb(); n--;) { u8(); const ps = []; for (let k = uleb(); k--;) ps.push(T[u8()]); const rs = []; for (let k = uleb(); k--;) rs.push(T[u8()]); types.push({ ps, rs }); }
    else if (id === 2) for (let n = uleb(); n--;) { const m = name(), f = name(), kind = u8();
      if (kind === 0) { const t = uleb(); imports.push(`(import "${m}" "${f}" (func $${m}.${f} (type ${t})))`); fnames.set(importedFuncs++, `$${m}.${f}`); }
      else if (kind === 2) { imports.push(`(import "${m}" "${f}" (memory ${limits()}))`); }
      else { p = end; break; } }
    else if (id === 3) for (let n = uleb(); n--;) funcs.push(uleb());
    else if (id === 4) for (let n = uleb(); n--;) { const t = T[u8()]; table = `(table ${limits()} ${t})`; }
    else if (id === 5) for (let n = uleb(); n--;) memory = `(memory ${limits()})`;
    else if (id === 6) for (let n = uleb(); n--;) { const t = T[u8()], mut = u8(); const op = u8(); let v;
      if (op === 0x41 || op === 0x42) v = `${op === 0x41 ? 'i32' : 'i64'}.const ${sleb()}`; else if (op === 0x44) v = `f64.const ${num(f64())}`; else v = '?';
      while (bytes[p] !== 0x0b) p++; p++;
      globals.push(`(global (;${globals.length};) ${mut ? `(mut ${t})` : t} (${v}))`); }
    else if (id === 7) for (let n = uleb(); n--;) { const nm = name(), kind = u8(), idx = uleb();
      exports.push(`(export "${nm}" (${['func', 'table', 'memory', 'global'][kind]} ${kind === 0 ? '$' + nm : idx}))`);
      if (kind === 0) fnames.set(idx, '$' + nm); }
    else if (id === 10) for (let n = uleb(); n--;) { const len = uleb(); bodies.push([p, p + len]); p += len; }
    p = end;
  }
  const fname = i => fnames.get(i) ?? `$f${i}`;
  const sig = t => (types[t].ps.length ? ` (param ${types[t].ps.join(' ')})` : '') + (types[t].rs.length ? ` (result ${types[t].rs.join(' ')})` : '');

  out.push('(module');
  types.forEach((t, i) => out.push(`  (type (;${i};) (func${sig(i)}))`));
  imports.forEach(s => out.push('  ' + s));
  bodies.forEach(([start, stop], k) => {
    const index = importedFuncs + k, t = funcs[k];
    out.push('');
    out.push(`  (func ${fname(index)} (type ${t})${sig(t)}`);
    p = start;
    const locals = [];
    for (let n = uleb(); n--;) { const c = uleb(), ty = T[u8()]; for (let j = 0; j < c; j++) locals.push(ty); }
    if (locals.length) out.push(`    (local ${locals.join(' ')})`);
    let depth = 2;
    const line = s => out.push('  '.repeat(depth) + s);
    const blocktype = () => { const b = bytes[p]; if (b === 0x40) { p++; return ''; } if (T[b]) { p++; return ` (result ${T[b]})`; } return ` (type ${Number(sleb())})`; };
    while (p < stop) {
      const op = u8();
      if (op === 0x0b) { if (p >= stop) break; depth--; line('end'); continue; }
      if (op === 0x02 || op === 0x03 || op === 0x04) { line(['block', 'loop', 'if'][op - 2] + blocktype()); depth++; continue; }
      if (op === 0x05) { depth--; line('else'); depth++; continue; }
      if (op === 0x00) line('unreachable');
      else if (op === 0x01) line('nop');
      else if (op === 0x0c || op === 0x0d) line(`${op === 0x0c ? 'br' : 'br_if'} ${uleb()}`);
      else if (op === 0x0e) { const ls = []; for (let n = uleb(); n--;) ls.push(uleb()); line(`br_table ${ls.join(' ')} ${uleb()}`); }
      else if (op === 0x0f) line('return');
      else if (op === 0x10) line(`call ${fname(uleb())}`);
      else if (op === 0x11) { const t = uleb(); uleb(); line(`call_indirect (type ${t})`); }
      else if (op === 0x1a) line('drop');
      else if (op === 0x1b) line('select');
      else if (op >= 0x20 && op <= 0x24) line(`${['local.get', 'local.set', 'local.tee', 'global.get', 'global.set'][op - 0x20]} ${uleb()}`);
      else if (op >= 0x28 && op <= 0x3e) { const align = uleb(), offset = uleb(); line(LOADS[op - 0x28] + (offset ? ` offset=${offset}` : '') + ` align=${2 ** align}`); }
      else if (op === 0x3f || op === 0x40) { u8(); line(op === 0x3f ? 'memory.size' : 'memory.grow'); }
      else if (op === 0x41 || op === 0x42) line(`${op === 0x41 ? 'i32' : 'i64'}.const ${sleb()}`);
      else if (op === 0x43) line(`f32.const ${num(f32())}`);
      else if (op === 0x44) line(`f64.const ${num(f64())}`);
      else if (op >= 0x45 && op <= 0xc4) line(NUM[op - 0x45]);
      else if (op === 0xfc) { const sub = uleb();
        if (sub < 8) line(SAT[sub]);
        else if (sub === 10) { u8(); u8(); line('memory.copy'); }
        else if (sub === 11) { u8(); line('memory.fill'); }
        else { line(`;; unknown 0xfc ${sub}`); break; } }
      else { line(`;; unknown opcode 0x${op.toString(16)}`); break; }
    }
    out.push('  )');
  });
  out.push('');
  if (table) out.push('  ' + table);
  if (memory) out.push('  ' + memory);
  globals.forEach(s => out.push('  ' + s));
  exports.forEach(s => out.push('  ' + s));
  out.push(')');
  return out.join('\n');
}

// The bytes as a hex dump: offset, 16 bytes, their ASCII.
export function hexDump(bytes) {
  const lines = [];
  for (let i = 0; i < bytes.length; i += 16) {
    const row = [...bytes.subarray(i, i + 16)];
    lines.push(i.toString(16).padStart(6, '0') + '  ' + row.map(b => b.toString(16).padStart(2, '0')).join(' ').padEnd(48) +
      '  ' + row.map(b => b >= 32 && b < 127 ? String.fromCharCode(b) : '.').join(''));
  }
  return lines.join('\n');
}
