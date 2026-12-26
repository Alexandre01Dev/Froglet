// The code panel of the demo: the WebAssembly module as WAT, its bytes, the Froglet source and the generated JS.
// Everything is read from the built files (graph.flet, graph.js and the wasm embedded in it), so it matches what runs.
import { toWat, hexDump } from './wat.mjs';

const $ = id => document.getElementById(id);
const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

const [flet, js] = await Promise.all([fetch('./graph.flet').then(r => r.text()), fetch('./graph.js').then(r => r.text())]);
const at = js.indexOf('$wz="');
const b64 = at < 0 ? '' : js.slice(at + 5, js.indexOf('"', at + 5));
const wasm = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
const computeFuns = [...flet.matchAll(/(?:\bcompute|@compute)\s+fun\s+(\w+)/g)].map(m => m[1]);

let wat = wasm.length ? toWat(wasm) : ';; pas de module WebAssembly dans graph.js (clang absent au build ?)';
// The module names its functions x<id>; with one compute function, show its Froglet name instead.
const exported = [...wat.matchAll(/\(export "(x\d+)" \(func/g)].map(m => m[1]);
if (exported.length === 1 && computeFuns.length === 1) wat = wat.split('$' + exported[0]).join('$' + computeFuns[0]);
const funcCount = (wat.match(/^  \(func /gm) || []).length;

const span = (cls, s) => `<span class="${cls}">${s}</span>`;
function hiFlet(s) {
  return esc(s).replace(
    /(\/\/[^\n]*)|\b(compute)\b|\b(fun|var|const|for|in|if|else|return|export|include|as)\b|\b(List|Float|Int|Bool|String)\b|\b(\d+(?:\.\d+)?)\b/g,
    (m, cm, cp, kw, ty, nb) => cm ? span('cm', cm) : cp ? span('compute', cp) : kw ? span('kw', kw) : ty ? span('ty', ty) : span('nb', nb));
}
function hiWat(s) {
  return esc(s).replace(
    /(;;[^\n]*|\(;[^;]*;\))|^(\s*)(block|loop|if|else|end|br_if|br_table|br|return|call)\b|\b(i32|i64|f32|f64)(\.[\w]+)?|(\$[\w.]+)|(-?\b\d+(?:\.\d+)?(?:e[+-]?\d+)?)\b/gm,
    (m, cm, sp, ctl, ty, op, fn, nb) => cm ? span('cm', cm) : ctl ? sp + span('ctl', ctl) :
      ty ? span('ty', ty) + (op ? span('op', op) : '') : fn ? span('fn', fn) : span('nb', nb));
}

const tabs = {
  wat: [`Le module WebAssembly que frog a produit pour <code>compute fun ${computeFuns.join(', ')}</code> : ${wasm.length} octets, ` +
    `${funcCount} fonction(s), désassemblé ici depuis les octets embarqués dans graph.js. Chaque List&lt;…&gt; passe en trois i32 ` +
    `(adresse, longueur, drapeau « modifiée ») ; rounds passe en f64. Les ressorts appellent <code>f64.sqrt</code>, une instruction wasm.`,
    () => hiWat(wat)],
  hex: [`Les ${wasm.length} octets du module, tels qu'ils sont embarqués (en base64) dans graph.js et instanciés au chargement.`,
    () => esc(hexDump(wasm))],
  flet: ['graph.flet : une seule fonction, marquée <span class="compute">compute</span>. Le bouton JS passe par la version JavaScript que le module garde (<code>globalThis.frogletCompute.wasm = false</code>), sans seconde copie.',
    () => hiFlet(flet)],
  js: [`graph.js, le module JS que génère <code>frog build --target web</code> (${js.length} caractères). Le pont WebAssembly est à la fin : ` +
    `il remplace la fonction JS par l'appel wasm, garde la version JS en repli et lit l'interrupteur <code>frogletCompute.wasm</code> à chaque appel.`, () => esc(js)],
};
function show(k) {
  for (const t of Object.keys(tabs)) $('t-' + t).classList.toggle('on', t === k);
  $('info').innerHTML = tabs[k][0];
  $('code').innerHTML = tabs[k][1]();
  $('code').scrollTop = 0;
}
if (!wasm.length) {
  $('t-wat').disabled = $('t-hex').disabled = true;
  tabs.flet[0] = 'Froglet source. This build runs the graph in JavaScript.';
  tabs.js[0] = 'Generated JavaScript module. No WebAssembly module is embedded.';
}
for (const k of Object.keys(tabs)) $('t-' + k).onclick = () => show(k);
show(wasm.length ? 'wat' : 'flet');
