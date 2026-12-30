// Le code dans une page : la coloration de chaque langage, et le petit editeur de Ribbit
import { phrase } from './words.js'
import { charge } from './compiler.js'
export const ech = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;')
// ---------- coloration : les mots de chaque langage, les couleurs du theme Etang de Ribbit
const L = {
  froglet: ['extends state derived effect fun var const return for in if else while match using import export include class struct record enum throw try catch finally ref null true false is as await async move let', 'Int Float String Bool List Map Set Node Error Vec2 Point Path Any Music Move Drink'],
  rust: ['pub fn let mut for in struct use impl return if else match self as', 'Vec String HashMap usize i64 f64 str Count Result Self'],
  python: ['def return import from for in if else try except raise class as with None True False', 'str int float list dict'],
  c: ['return struct typedef const if else for while goto auto using namespace', 'Vec2 double int void char float wheel_runtime std'],
  java: ['public static class record return new if throw for final private', 'List Point Path Predicate String double int Wheel'],
  cs: ['public static record class return new var', 'List Count int string double Wheel'],
  js: ['import from export const let function return if else for of in new class async await', 'number string'], go: ['package import func return var const for if else range', 'float64 string int error'], swift: ['import func return let var if else for in struct class try', 'Double String Int'],
  kotlin: ['import fun val var return package class object if else for in when', 'String Int Double Unit'], php: ['require use function return echo if else foreach as namespace new', 'string int float'], ruby: ['require def end puts if else do return module class', ''],
  zig: ['const var pub fn return try export struct if else for while', 'f64 void u8'], nim: ['proc import echo result let var return if else for in', 'cdouble float int string'], lua: ['local function return end if then else for do require', ''], dart: ['import void return final var class if else for in', 'String double int'],
  vieux: ['let const var func fn def for in of if else return while foreach and or not int string String List mut', ''], loot: ['drop at level chance', ''], regles: ['', ''], fgram: ['language tokens rules lower forms start skip keywords token as export fun return each sep match include operators operations', 'NUMBER WORD EOF Int String module'],
}
const ens = {}; for (const k in L) ens[k] = L[k].map(s => new Set(s.split(' ')))
export function teinte(txt, l) {
  const [kw, ty] = ens[l], com = /^(python|ruby|nim)$/.test(l) ? '#.*' : l === 'lua' ? '--.*' : l === 'loot' ? '\\u0000' : '\\/\\*[\\s\\S]*?\\*\\/|\\/\\/.*'
  const re = new RegExp(`(${com})|("""[\\s\\S]*?"""|"(?:\\\\.|[^"\\\\\\n])*"|'(?:\\\\.|[^'\\\\\\n])')|(<\\/?[a-z][\\w-]*|\\/>)|(\\b\\d+(?:\\.\\d+)?\\b%?)|([A-Za-z_@]\\w*)|([{}()\\[\\];,.:])|([^\\sA-Za-z_\\d"'])`, 'g')
  const b = (c, s) => `<span class="${c}">${ech(s)}</span>`
  return txt.replace(/[\s\S]+/, t => {
    let o = '', i = 0, m
    while ((m = re.exec(t))) {
      o += ech(t.slice(i, m.index)); i = re.lastIndex; const s = m[0]
      if (m[1]) o += b('co', s)
      else if (m[2]) o += l === 'froglet' && /\$\{/.test(s) ? s.split(/(\$\{[^}]*\})/).map(p => p.startsWith('${') ? b('op', '${') + teinte(p.slice(2, -1), l) + b('op', '}') : p ? b('st', p) : '').join('') : l === 'fgram' && s.startsWith('"""') ? b('st', s) : b('st', s)
      else if (m[3]) o += l === 'froglet' ? b('tg', s) : s.length > 1 && s[0] === '<' ? b('op', '<') + teinte(s.slice(1), l) : b('op', s)
      else if (m[4]) o += b('nu2', s)
      else if (m[5]) o += kw.has(s) ? b('kw', s) : ty.has(s) ? b('ty', s) : t[i] === '(' ? b('fn', s) : t[i] === '=' && t[i + 1] !== '=' && /<[a-z][^>]*$/.test(t.slice(0, m.index)) ? b('at', s) : t[m.index - 1] === '.' ? b('pr', s) : ech(s)
      else o += b(m[6] ? 'pu' : 'op', s)
    }
    return o + ech(t.slice(i))
  })
}
function endroit(code, ou, fin) {                                                // le rectangle d'un caractere du code
  const w = document.createTreeWalker(code, NodeFilter.SHOW_TEXT), r = document.createRange(); let i = 0; ou = Math.max(0, Math.min(ou, fin - 1))
  for (let n = w.nextNode(); n; n = w.nextNode()) { if (ou < i + n.data.length) { r.setStart(n, ou - i); r.setEnd(n, ou - i + 1); return r.getClientRects()[0] } i += n.data.length }
}
// ---------- un volet de Ribbit : numeros, couleurs, et le texte qu'on modifie
export function volet(el, texte, { langue = el.dataset.langue, change, propose, apres = h => h } = {}) {
  el.innerHTML = '<div class="num" aria-hidden="true"></div><div class="defile"><div style="position:relative;width:max-content;min-width:100%"><pre><code></code></pre></div></div>'
  const code = el.querySelector('code'), num = el.querySelector('.num'), pre = code.parentNode.parentNode; let zone
  const peins = t => { code.innerHTML = apres(teinte(t, langue)) + (t.endsWith('\n') ? ' ' : ''); num.textContent = t.split('\n').map((_, i) => i + 1).join('\n') }
  if (el.hasAttribute('data-modifiable')) {
    zone = document.createElement('textarea'); zone.spellcheck = false; zone.autocapitalize = 'off'; zone.setAttribute('aria-label', phrase('editable')); pre.append(zone)
    if (propose && langue === 'froglet') zone.addEventListener('focus', () => import('./completion.js').then(({ suggestions }) => suggestions(zone, {   // les propositions du compilateur, comme dans un editeur
      words: { choices: phrase('choices') }, ask: async (quoi, ou) => { const nom = propose.fichier || propose.nom; return (await charge()).ask(quoi, propose.fichiers(), nom, ou) }, place: ou => endroit(code, ou, zone.value.length) || zone.getBoundingClientRect() })).catch(() => {}), { once: true })
    zone.oninput = () => { peins(zone.value); change?.(zone.value) }
    zone.onkeydown = e => {                                                    // haut et bas changent le nombre sous le curseur
      if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return
      const v = zone.value, p = zone.selectionStart, a = v.slice(0, p).match(/\d*$/)[0].length, z = v.slice(p).match(/^\d*/)[0].length; if (!a && !z) return
      e.preventDefault(); const n = Math.max(0, +v.slice(p - a, p + z) + (e.key === 'ArrowUp' ? 1 : -1)); zone.value = v.slice(0, p - a) + n + v.slice(p + z); zone.selectionStart = zone.selectionEnd = p - a + String(n).length; zone.oninput()
    }
  }
  const mets = t => { if (zone) zone.value = t; peins(t) }; mets(texte)
  return { mets, zone, get texte() { return zone ? zone.value : code.textContent } }
}
