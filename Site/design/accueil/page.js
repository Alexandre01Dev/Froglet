import { scene } from './marche.js?v=44'
import { tadpole, ENUMS } from './tadpole.js?v=44'
import { danse } from './danse.js?v=44'
import { coffre } from './coffre.js?v=44'
import { cirque } from './cirque.js?v=44'
import { lien, mot as mot_ } from './lien.js?v=44'
import { filet } from './filet.js?v=44'
import { DE } from './langues-du-de.js?v=44'
import { REFLEXES } from './reflexes.js?v=44'
import { robot } from './robot.js?v=44'
import { terminal } from './terminal.js?v=44'
import { magie } from './magie.js?v=44'
import { rayon } from './rayon.js?v=44'
import { SORTIES, LIVRES } from './sorties.js?v=44'
import { etapes } from './etapes.js?v=44'
import { INTEROP, ROUE_FLET } from './interop.js?v=44'
import { menu } from './menu.js?v=44'
import { execute, repare, compile, lance_, dis, charge, la } from './vrai.js?v=44'
import { ressort } from './ressort.js?v=44'
import { ligneDeau } from './ligne.js?v=44'
const $ = i => document.getElementById(i)
const ech = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;')
// ---------- coloration : les mots de chaque langage, les couleurs du theme Etang de Ribbit
const L = {
  froglet: ['state derived effect fun var const return for in if else while match import export include class struct record enum throw try catch finally ref null true false is as await async move let', 'Int Float String Bool List Map Set Node Error Vec2 Point Path Any Music Move Drink'],
  rust: ['pub fn let mut for in struct use impl return if else match self as', 'Vec String HashMap usize i64 f64 str Count Result Self'],
  python: ['def return import from for in if else try except raise class as with None True False', 'str int float list dict'],
  c: ['return struct typedef const if else for while auto using namespace', 'Vec2 double int void char float wheel_runtime std'],
  java: ['public static class record return new if throw for final private', 'List Point Path Predicate String double int Wheel'],
  cs: ['public static record class return new var', 'List Count int string double Wheel'],
  js: ['import from export const let function return if else for of in new class async await', 'number string'], go: ['package import func return var const for if else range', 'float64 string int error'], swift: ['import func return let var if else for in struct class try', 'Double String Int'],
  vieux: ['let const var func fn def for in of if else return while foreach and or not int string String List mut', ''], loot: ['drop at level chance', ''], regles: ['', ''], fgram: ['language tokens rules lower forms start skip keywords token as export fun return each sep match', 'NUMBER WORD EOF Int String module'],
}
const ens = {}; for (const k in L) ens[k] = L[k].map(s => new Set(s.split(' ')))
function teinte(txt, l) {
  const [kw, ty] = ens[l], com = l === 'python' ? '#.*' : l === 'loot' ? '\\u0000' : '\\/\\*[\\s\\S]*?\\*\\/|\\/\\/.*'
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
// ---------- un volet de Ribbit : numeros, couleurs, et le texte qu'on modifie
function volet(el, texte, { langue = el.dataset.langue, change, apres = h => h } = {}) {
  el.innerHTML = '<div class="num" aria-hidden="true"></div><div class="defile"><div style="position:relative;width:max-content;min-width:100%"><pre><code></code></pre></div></div>'
  const code = el.querySelector('code'), num = el.querySelector('.num'), pre = code.parentNode.parentNode; let zone
  const peins = t => { code.innerHTML = apres(teinte(t, langue)) + (t.endsWith('\n') ? ' ' : ''); num.textContent = t.split('\n').map((_, i) => i + 1).join('\n') }
  if (el.hasAttribute('data-modifiable')) {
    zone = document.createElement('textarea'); zone.spellcheck = false; zone.autocapitalize = 'off'; zone.setAttribute('aria-label', 'Code modifiable'); pre.append(zone)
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
// ---------- la roue
const ECRAN = `include std.dom;
import roue.{corners}

state sides = 4;

export fun App(): Node {
    return <svg viewBox="-60 -60 120 120">
        <polygon points={corners(sides)}/>
    </svg>;
}`
const ROUE = `import std.math.{PI, cos, sin}

/// Les coins d'une roue à n côtés.
export fun corners(n: Int): String {
    var points = "";
    for (i in 0..n) {
        const a = 2.0 * PI * Float(i) / Float(n);
        points += "\${50.0 * cos(a)},\${50.0 * sin(a)} ";
    }
    return points;
}`
const q = new URLSearchParams(location.search), etroit = matchMedia('(max-width:900px)').matches
const tete = $('tete'), falaise = document.querySelector('.falaise')
const mesures = () => { const f = falaise.getBoundingClientRect(), h = $('hero').getBoundingClientRect(), t = tete.getBoundingClientRect(); return { f, h, t, ligne: h.top - t.top + h.height * .56 } }
const cadre = () => {                                                          // la grenouille garde sa taille, et il lui reste de l'eau a droite
  const { f, h, t, ligne } = mesures(), libre = document.documentElement.clientWidth - f.right, s = Math.max(.1, Math.min(.2, (libre - 8) / 560)), l = Math.round(f.width / s)
  for (const i of ['route', 'decor']) $(i).setAttribute('viewBox', `0 0 ${l} 800`); 
  $('route').style.clipPath = `polygon(-3000px -4000px,6000px -4000px,6000px 6000px,${f.width}px 6000px,${f.width}px ${(800 * s + 1.5).toFixed(1)}px,-3000px ${(800 * s + 1.5).toFixed(1)}px)`   // ce qui tombe passe derriere l'editeur
  return { largeur: l, x: Math.round(l * .64), eau: Math.round((ligne - (h.top - t.top)) / s), vide: Math.round(libre / s), s }
}
let c0 = cadre()
const mare = ligneDeau(tete, () => { const { f, t, ligne } = mesures(); return { ligne, falaise: f.right - t.left } })
const quand = (nom, x, force) => { const px = mesures().f.left - tete.getBoundingClientRect().left + x * c0.s; if (nom === 'image') return; else if (nom === 'plouf') mare.tape(px, force); else mare.bulles(px) }
const sc = scene($('route'), { fondDecor: $('decor'), quand, ...c0 })
const mot = n => n < 3.6 ? 'Il n’y arrive pas du tout.' : n < 4.5 ? 'Il force, elle retombe.' : n < 7 ? 'Une face après l’autre.' : n < 12 ? 'Elle avance en cognant.' : n < 30 ? 'Elle roule presque.' : n <= 60.5 ? 'Elle roule.' : 'Trop ronde, il la perd.'
const verdict = () => sc.basse ? 'Trop basse pour ses mains, il abandonne.' : mot(sc.n)
const ok = $('hero').querySelector('.ok'), dureeRoue = n => n < 4.5 ? 5.6 : n < 30 ? 9 : 11.5
const dit = f => { ok.className = f ? 'ok non' : 'ok'; ok.textContent = f || 'Aucun problème' }
// la page lit le nombre tout de suite, puis le vrai compilateur dessine la roue du programme, quelle qu'elle soit
const lisNombre = t => { const m = t.match(/state\s+sides\s*=\s*(\d+)\s*;/); return m ? +m[1] : 0 }
function roule(faire, bouge = true) { if (!faire()) return; $('verdict').textContent = verdict(); if (bouge) sc.va(dureeRoue(sc.n)) }
const atelier = document.createElement('div'); atelier.className = 'atelier'; atelier.setAttribute('aria-hidden', 'true'); document.body.append(atelier)
function coins() {                                                             // la premiere forme que le programme dessine, en points
  const s = atelier.querySelector('svg'), f = s?.querySelector('polygon,polyline,path,rect,circle,ellipse'); if (!f) return null; const M = s.getScreenCTM().inverse().multiply(f.getScreenCTM()), pt = q => { const r = s.createSVGPoint(); r.x = q.x; r.y = q.y; const v = r.matrixTransform(M); return [v.x, v.y] }
  if (f.points) return [...f.points].map(pt); const L = f.getTotalLength(), N = 120; return L ? Array.from({ length: N }, (_, i) => pt(f.getPointAtLength(L * i / N))) : null
}
let essaiRoue = 0
async function vraieRoue() {
  const moi = ++essaiRoue; let r; try { r = await compile({ 'main.fletx': ed.texte, 'roue.flet': er.texte }, 'main.fletx') } catch { return } if (r.cancelled || moi !== essaiRoue) return
  const faute = r.problems.find(q => q.severity !== 'warning'); if (!r.ok) { dit(dis(faute, true)); $('verdict').textContent = ''; return }
  const x = lance_(r.module, atelier, { onProblem: q => dit(dis(q, true)) }); if (!x.ok) { dit(dis(x.problems[0], true)); return } dit(null)
  const c = coins(), s = atelier.querySelector('svg'), v = s?.viewBox.baseVal; if (!c || !v?.width) { $('verdict').textContent = 'Rien à pousser pour l’instant.'; return }
  const k = 270 / 50 * 120 / v.width; if (!sc.forme(c.map(q => [q[0] * k, q[1] * k]))) { $('verdict').textContent = 'Cette forme ne peut pas rouler.'; return } $('verdict').textContent = verdict(); sc.va(dureeRoue(sc.n))
}
function lis(t, bouge = true) {
  const n = lisNombre(t), simple = n >= 3 && n <= 9999 && t.replace(/sides\s*=\s*\d+/, 'sides = 4') === GABARIT && er.texte === ROUE; clearTimeout(lis.t)
  if (!bouge) { sc.cotes(n, true); $('verdict').textContent = mot(sc.n) } else if (simple && !la()) { dit(null); lis.t = setTimeout(() => roule(() => (sc.cotes(n), true)), lis.vite ? 0 : 430) } else lis.t = setTimeout(vraieRoue, lis.vite ? 0 : 160)
  lis.vite = false; if (n && bulle.isConnected) tuto(n)
}
const depart = +q.get('n') || 4, GABARIT = etroit ? ECRAN.replace(';\n\nexport', ';\n\n\nexport') : ECRAN
const er = volet($('roueflet'), ROUE, { change: () => lis(ed.texte) }), bulle = document.createElement('div'); bulle.className = 'tuto'; bulle.setAttribute('role', 'status')
const ed = volet($('ecran'), GABARIT.replace('= 4', '= ' + depart), { change: lis, apres: h => h.replace(/(sides<?\/?\w*>? ?<span class="op">=<\/span> )<span class="nu2">(\d+)/, '$1<span class="nu2 mut">$2') })
const recadre = () => { c0 = cadre(); sc.cadre(c0); mare.peins() }; recadre(); lis(ed.texte, false)
const ide = () => import('../ribbit/ribbit-ide.js')
$('ribbit').addEventListener('pointerenter', () => ide().then(m => m.precharge?.()).catch(() => {}), { once: true })
$('ribbit').onclick = async () => { const m = await ide(); m.ouvre({ files: { 'main.fletx': ed.texte, 'roue.flet': er.texte }, actif: 'main.fletx', depuis: $('hero'), compile, onFerme(f) { let change = false; for (const [v, n] of [[ed, 'main.fletx'], [er, 'roue.flet']]) if (f[n] !== undefined && f[n] !== v.texte) { v.mets(f[n]); change = true } if (change) { lis.vite = true; lis(ed.texte) } } }) }
for (const z of document.querySelectorAll('[data-modifiable]')) z.addEventListener('pointerenter', () => charge().catch(() => {}), { once: true })
// ---------- le petit tuto, accroche au nombre
$('ecran').append(bulle)
const pose = () => {
  const s = $('ecran').querySelector('.mut'); if (!s) { bulle.hidden = true; return }
  bulle.hidden = false; const a = s.getBoundingClientRect(), b = $('ecran').getBoundingClientRect(), l = bulle.offsetWidth, sous = a.right - b.left + 30 + l > b.width - 8, x = sous ? Math.max(8, Math.min(a.left - b.left - 24, b.width - l - 8)) : a.right - b.left + 30
  bulle.classList.toggle('dessous', sous); bulle.style.left = x + 'px'; bulle.style.top = a.top - b.top + (sous ? a.height + 9 : a.height / 2) + 'px'; bulle.style.setProperty('--fleche', a.left - b.left + a.width / 2 - x - 5 + 'px')
}
let frappe = 0
function ecris(n) {                                                            // comme au clavier : on efface, puis on tape
  const z = ed.zone, moi = ++frappe, a = z.value.match(/state\s+sides\s*=\s*/), d = a.index + a[0].length, fin = d + z.value.slice(d).match(/^\d*/)[0].length, s = String(n); let i = 0
  const met = t => { z.value = t; z.dispatchEvent(new Event('input')) }, av = z.value.slice(0, d), ap = z.value.slice(fin)
  const tape = () => { if (moi !== frappe) return; if (i < s.length) { i++; ed.mets(av + s.slice(0, i) + ap); pose(); if (i === s.length) { lis.vite = true; met(av + s + ap) } else setTimeout(tape, 170) } }
  ed.mets(av + ' ' + ap); setTimeout(tape, 200)
}
function tuto(n) {
  const [t, c] = n < 5 ? [`Changez ce ${n}`, [8, 30]] : n < 30 ? ['Et avec 30 ?', [30]] : n <= 60 ? ['Et avec 100 ?', [100, 4]] : ['Trop ronde !', [4, 30]]
  bulle.innerHTML = `<span>${t}</span>`; for (const v of c) { const b = document.createElement('button'); b.type = 'button'; b.textContent = v; b.onclick = () => ecris(v); bulle.append(b) }
  pose()
}
addEventListener('resize', () => { recadre(); pose() }); document.fonts.ready.then(pose)
tuto(depart)
await document.fonts.ready; recadre(); pose()
if (q.get('t')) { mare.simule(.5); sc.fige(+q.get('t')); mare.simule(+q.get('eau') || .25) } else { sc.demarre(); setTimeout(() => sc.va(2.7), 1400) }
// ---------- Tadpole : la grenouille danse le programme, en code ou en noeuds
const SCENE = `export enum Music { Disco, Slow }
export enum Move { Jump, Spin, Split, Wave, Moonwalk, Robot }
export enum Drink { HotChocolate, Tea, Lemonade }
export fun dance(move: Move) { print("dance \${move}"); }
export fun drink(what: Drink) { print("drink \${what}"); }
`
const pd = $('piste'), largeurPiste = () => Math.round(pd.clientWidth / Math.min(.31, pd.clientHeight / 900 || .31))
const piste = danse(pd, { largeur: largeurPiste() }); piste.fige(.9); piste.demarre()
const lecture = document.createElement('div'); lecture.className = 'lecture'
const td = tadpole($('toile'), { change: t => { dd?.mets(t); etatDanse(null) }, musique: n => piste.musique(n), joue: (f, a) => f ? piste.fait(f, a) : piste.stop(), ligne: n => { lecture.style.opacity = n ? 1 : 0; if (n) lecture.style.transform = `translateY(${(n - 1) * 100}%)` } })
const etatDanse = f => { $('danseEtat').className = f ? 'ok non' : 'ok'; $('danseEtat').textContent = f || 'Aucun problème' }
let libre = 0
async function libreDanse(t) {                                                  // un programme que les noeuds de cette page ne savent pas dessiner : on l'execute pour de vrai
  const moi = ++libre; td.arrete(); const r = await execute({ 'main.flet': t, 'stage.flet': SCENE }, 'main.flet'); if (r.annule || moi !== libre) return
  if (r.fautes) { etatDanse(dis(r.fautes[0])); return } etatDanse(null); const mus = t.match(/show\([^)]*Music\.(\w+)/); piste.musique(mus ? mus[1] : 'Disco')
  for (const l of r.lignes.slice(0, 60)) { const m = l.match(/^(dance|drink) (?:\w+\.)?(\w+)$/); if (moi !== libre) return; if (m) await piste.fait(m[1], m[2]) }
}
const dd = volet($('danse'), td.code(), { change: t => { clearTimeout(libreDanse.t); libre++; const x = td.recoit(t); td.libre(!!x); if (!x) { etatDanse(null); return } if (x.faute) { etatDanse(`Ligne ${x.faute[0]} : ${x.faute[1]}`); return } libreDanse.t = setTimeout(() => libreDanse(t), 350) }, apres: h => h.replace(/(<span class="ty">(?:Music|Move|Drink)<\/span><span class="pu">\.<\/span>)<span class="pr">(\w+)<\/span>/g, '$1<span class="pr choisir">$2</span>') })
$('danse').querySelector('pre').parentNode.prepend(lecture)
dd.zone.addEventListener('click', () => {                                       // un clic sur une valeur d'enum ouvre la liste
  const v = dd.zone.value, i = dd.zone.selectionStart; if (i !== dd.zone.selectionEnd) return; const re = /\b(Music|Move|Drink)\.(\w+)/g; let m; while ((m = re.exec(v)) && !(i >= m.index && i <= m.index + m[0].length)); if (!m || v.slice(0, m.index).split('\n').pop().startsWith('import')) return
  const code = $('danse').querySelector('code'), w = document.createTreeWalker(code, 4), deb = m.index + m[1].length + 1; let n, k = 0; while ((n = w.nextNode()) && k + n.data.length <= deb) k += n.data.length; if (!n) return; const r = document.createRange(); r.selectNodeContents(n)
  menu(r.getBoundingClientRect(), ENUMS[m[1]], m[2], { titre: m[1], choisir: o => { const z = dd.zone; z.value = v.slice(0, deb) + o + v.slice(deb + m[2].length); z.selectionStart = z.selectionEnd = deb + o.length; z.dispatchEvent(new Event('input')) }, survole: m[1] === 'Music' ? null : o => { td.arrete(); piste.fait(m[1] === 'Move' ? 'dance' : 'drink', o) } })
})
$('lance').onclick = () => { libre++; $('toile').classList.contains('libre') ? libreDanse(dd.zone.value) : td.lance() }; for (const b of document.querySelectorAll('[data-ajoute]')) b.onclick = () => td.ajoute(b.dataset.ajoute)
addEventListener('resize', () => { piste.cadre(largeurPiste()); td.range() }); td.range()
// ---------- les autres langages, dans les deux sens : la meme fonction, un fichier qui la donne et un programme qui s'en sert
const li = $('langages'), piste2 = cirque($('cirque')); piste2.fige(.9); piste2.demarre(); let lg = 0, trompe = false, sens = q.get('sens') === 'out' ? 'out' : 'in'; const fil = lien($('fenetres'))
const relie = anime => { const e = INTEROP[lg][sens]; fil.trace(mot_($('etranger').querySelector('code'), (sens === 'in' ? e.mot : 'turn') + '('), mot_($('importe').querySelector('code'), sens === 'in' ? e.mot : e.mot + '('), anime) }
const marque = (h, m, s = 'fn') => h.replace(`<span class="${s}">${m}</span>`, `<span class="${s} relie">${m}</span>`)
function montre(i, anime = true) {
  lg = i; const L = INTEROP[i], e = L[sens], dedans = sens === 'in', faux = dedans && trompe && e.faux; $('nomEtranger').textContent = dedans ? e.fichier : 'wheel.flet'; $('noteEtranger').textContent = dedans ? 'votre fichier, tel quel' : 'votre Froglet, tel quel'; $('nomPropre').textContent = dedans ? 'main.flet' : e.fichier
  volet($('etranger'), dedans ? e.code : ROUE_FLET, { langue: dedans ? L.langue : 'froglet', apres: h => marque(h, dedans ? e.mot : 'turn') })
  volet($('importe'), dedans ? (faux ? e.faux : e.main) : e.code, { langue: dedans ? 'froglet' : L.langue, apres: h => dedans ? (faux ? h.replace('<span class="st">"0.3"</span>', '<span class="st fautif">"0.3"</span>') : h).replace(`{</span>${e.mot}<`, `{</span><span class="relie">${e.mot}</span><`) : marque(h, e.mot) })
  $('fiche').hidden = !dedans && !e.commande; $('fiche').innerHTML = dedans ? `<b>${teinte(e.signature, 'froglet')}</b><span>${ech(e.doc)}</span>` : `<b>$ ${ech(e.commande || '')}</b>`; $('sortie').textContent = faux ? e.faute : (!dedans && e.lance ? `$ ${e.lance}\n` : '') + e.sortie; $('sortie').classList.toggle('rouge', !!faux); $('trompe').hidden = !dedans || !e.faux; $('trompe').textContent = trompe ? 'Remettre un nombre' : 'Se tromper exprès'
  ;[...li.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); if (anime) piste2.langage(dedans ? L.nom : 'Froglet'); relie(anime)
}
INTEROP.forEach((L, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = L.nom; b.onclick = () => montre(i); li.append(b) })
function tourneVers(s, anime = true) { sens = s; for (const b of document.querySelectorAll('[data-sens]')) b.setAttribute('aria-pressed', b.dataset.sens === s); [...li.children].forEach((b, i) => { b.hidden = !INTEROP[i][s] }); if (!INTEROP[lg][s]) lg = INTEROP.findIndex(L => L[s]); montre(lg, anime) }
for (const b of document.querySelectorAll('[data-sens]')) b.onclick = () => tourneVers(b.dataset.sens); lg = Math.max(0, +q.get('langage') || 0); tourneVers(sens, false); piste2.langage(sens === 'in' ? INTEROP[lg].nom : 'Froglet')
$('trompe').onclick = () => { trompe = !trompe; montre(lg, false) }; addEventListener('resize', () => relie(false)); document.fonts.ready.then(() => relie(false))
new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); relie(true) } }, { threshold: .5 }).observe($('fenetres'))
// ---------- votre propre syntaxe : une phrase par face du de. Le compilateur de la page lit la grammaire, le fichier et le programme pour de vrai
const LD = DE[q.get('langue')] || DE.fr, PROG_DE = LD['main.flet'].trim(), avecDe = (t, n) => t.replace(/(const dice = )\d+/, '$1' + n)
let faceDe = 6, essaiDe = 0
const motsCles = () => { const m = new Set(); for (const [, l] of (vm?.texte ?? LD['prizes.fgram']).matchAll(/keywords((?:\s+"[^"]*")+)/g)) for (const [, w] of l.matchAll(/"([^"]*)"/g)) for (const x of w.split(/\s+/)) m.add(x); return m }
let vm = null; const teinteRegles = h => { const m = motsCles(); return h.replace(/[\p{L}\p{M}’']+/gu, (w, i, s) => s[i - 1] !== '<' && s[i - 1] !== '/' && !/<[^>]*$/.test(s.slice(0, i)) && m.has(w) ? `<span class="kw">${w}</span>` : w) }
const etatDe = f => { $('regleEtat').className = f ? 'ok non' : 'ok'; $('regleEtat').textContent = f || 'Aucun problème' }
const fichiersDe = () => ({ 'project.pad': LD['project.pad'], 'prizes.fgram': vm.texte, 'chest.prizes': vg.texte, 'main.flet': vd.texte })
async function ouvreCoffre() { const moi = ++essaiDe, r = await execute(fichiersDe(), 'main.flet').catch(() => null); if (!r || r.annule || moi !== essaiDe) return null; etatDe(r.fautes ? dis(r.fautes[0], true) : null); return r.lignes?.join('\n') ?? null }
const change = () => { clearTimeout(change.t); change.t = setTimeout(async () => { const s = await ouvreCoffre(); if (s !== null) $('tirage').textContent = s }, 260) }
const vg = volet($('regles'), LD['chest.prizes'].trim(), { langue: 'regles', change, apres: teinteRegles })
vm = volet($('gram'), LD['prizes.fgram'].trim(), { change: () => { vg.mets(vg.texte); change() } }); vg.mets(vg.texte)
const vd = volet($('progDe'), PROG_DE, { change, apres: h => h.replace(/(dice <span class="op">=<\/span> )<span class="nu2">(\d+)/, '$1<span class="nu2 mut">$2') })
const simple = n => { for (const l of LD['chest.prizes'].trim().split('\n')) { const m = l.match(/(\d+)/); if (m && +m[1] === n) return l.slice(m.index + m[1].length).trim().replace(/^on gagne /, '') } return LD['chest.prizes'].trim().split('\n').pop().replace(/^sinon /, '') }
const caisse = coffre($('coffre'), { quand: async (quoi, face) => {
  if (quoi !== 'face') return; faceDe = face; vd.mets(avecDe(vd.texte, face)); let s = await Promise.race([ouvreCoffre(), new Promise(r => setTimeout(r, 6000, null))]); if (s === null && vg.texte === LD['chest.prizes'].trim()) s = simple(face)
  $('tirage').textContent = s ?? ''; caisse.ouvre(s || 'mouche').then(() => { $('lancer').disabled = false })
} }); caisse.fige(.9); caisse.demarre()
$('lancer').addEventListener('pointerenter', () => charge().catch(() => {}), { once: true })
$('lancer').onclick = () => { if (caisse.lance(1 + Math.floor(Math.random() * 6))) { $('lancer').disabled = true; $('tirage').textContent = '…' } }
// ---------- les vieux reflexes : on ecrit comme avant, frog met ses mots a la place
const VIEUX = REFLEXES
const lr = $('origines'), chasseur = filet($('filet')); chasseur.fige(.9); chasseur.demarre(); let or = 0, ronde = 0
const vr = volet($('reflexe'), VIEUX[0].avant, { langue: 'vieux', change: () => { ronde++; chasseur.vide(); auRepos() } })
const etatReflexe = (t, bien) => { $('corrigeEtat').className = bien ? 'ok' : 'ok non'; $('corrigeEtat').textContent = t }
const auRepos = () => { $('corrige').textContent = 'frog check'; $('corrige').disabled = false; etatReflexe('Du ' + VIEUX[or].nom + ', pas encore du Froglet', false) }
function origine(i) { or = i; ronde++; chasseur.vide(); vr.mets(VIEUX[i].avant); [...lr.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); auRepos() }
VIEUX.forEach((v, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = v.nom; b.onclick = () => origine(i); lr.append(b) }); origine(0)
$('corrige').onclick = async () => {
  const moi = ++ronde, avant = vr.texte, v = VIEUX[or]; if (avant === v.apres || $('corrige').textContent === 'Recommencer') { origine(or); return } $('corrige').disabled = true
  let apres, mots, reste = []; if (avant === v.avant) { apres = v.apres; mots = v.mots } else { const r = await repare(avant).catch(() => null); if (!r || r.annule || moi !== ronde) { $('corrige').disabled = false; return } apres = r.texte; reste = r.restent; const vus = new Set(); mots = []; for (const f of r.faits) { const a = f.avant.trim().split(/(\s+|[()\[\]{},;])/), b = f.apres, m = a.find(x => x.trim() && !b.includes(x.trim())); if (m && !vus.has(m)) { vus.add(m); mots.push([f.ligne, m.trim().slice(0, 18)]) } } }
  const A = avant.split('\n'), B = apres.split('\n'), code = $('reflexe').querySelector('code'), H = parseFloat(getComputedStyle(code).lineHeight) || 23; const peins = faites => { code.innerHTML = A.map((l, i) => l === (B[i] ?? l) ? teinte(l, 'froglet') : faites.has(i) ? `<span class="neuve">${teinte(B[i], 'froglet')}</span>` : `<span class="vieille">${ech(l)}</span>`).join('\n') }
  const faites = new Set(); peins(faites); etatReflexe('frog relit…', false); const r = code.getBoundingClientRect(), base = new Map(); for (const [l, m] of mots) base.set(l, (base.get(l) || 0) + 1)
  const col = (l, m) => { const i = A[l - 1].indexOf(m.replace(/ … /g, ' ').split(' ')[0]); return r.left + Math.max(0, i) * 8.1 + 20 }
  await chasseur.chasse(mots.slice(0, 7).map(([l, m]) => ({ mot: m, x: Math.min(col(l, m), r.left + 420), y: r.top + (l - .5) * H, la: () => { const k = base.get(l) - 1; base.set(l, k); if (!k) { faites.add(l - 1); if (moi === ronde) peins(faites) } } }))); if (moi !== ronde) return
  vr.mets(apres); $('corrige').disabled = false; $('corrige').textContent = 'Recommencer'; const n = A.filter((l, i) => l !== B[i]).length; reste.length ? etatReflexe(`${n ? n + (n > 1 ? ' lignes réparées. ' : ' ligne réparée. ') : ''}Ligne ${reste[0].line} : ${reste[0].message}`, false) : etatReflexe(n ? `${n} ${n > 1 ? 'lignes réparées' : 'ligne réparée'}, c’est du Froglet` : 'Rien à réparer', true)
}
// ---------- l'IA : le vrai frog, dans un terminal de la page
const machine = robot($('robot')); machine.fige(.9); machine.demarre()
const vraiFrog = () => import('../froglet/frog-cli.js')
const term = terminal($('terminal'), { module: vraiFrog, fichiers: { 'main.flet': 'let frogs = ["Kero", "Lily", "Moss"];\nfor (const frog of frogs) {\n    console.log("Coâ, " + frog);\n}\n' }, humeur: h => machine.est(h) })
term.ecris('Le vrai frog, compilé pour le web. Essayez une commande, ou tapez la vôtre.', 't-gris')
for (const c of document.querySelectorAll('[data-commande]')) c.onclick = () => term.tape(c.dataset.commande)
$('terminal').addEventListener('pointerenter', () => vraiFrog().then(m => m.charge({ files: term.disque, cwd: '/pond' })).catch(() => {}), { once: true })
// ---------- les sorties : un seul fichier, quatre usages
const lc = $('cibles'), mage = magie($('magie')); mage.fige(.9); mage.demarre(); const fil2 = lien($('fenetres2')); let cb = 0
volet($('roueFlet'), SORTIES.wheel, { apres: h => h.replace('<span class="fn">turn</span>', '<span class="fn relie">turn</span>') })
const relie2 = a => fil2.trace(mot_($('roueFlet').querySelector('code'), 'turn('), mot_($('usage').querySelector('code'), SORTIES.usages[cb].mot), a)
function sortie(i, anime = true) { cb = i; const u = SORTIES.usages[i]; $('nomUsage').textContent = u.fichier; volet($('usage'), u.code, { langue: u.langue, apres: h => h.replace(new RegExp(`(<span class="fn">)(${u.mot})(</span>)`), '<span class="fn relie">$2$3') }); $('faire').textContent = u.sortie; [...lc.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); if (anime) mage.sors(u.cle); relie2(anime) }
SORTIES.usages.forEach((u, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = u.nom; b.onclick = () => sortie(i); lc.append(b) }); sortie(0, false)
addEventListener('resize', () => relie2(false)); document.fonts.ready.then(() => relie2(false)); new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); sortie(0) } }, { threshold: .5 }).observe($('fenetres2'))
// ---------- la bibliotheque : on prend un livre sur l'etagere, son exemple tourne pour de vrai dans la page
const et = $('rayon'), COUL = ['#138A7A', '#86C440', '#FFD25A', '#FF6F61', '#1E5138', '#8FDCCB', '#E9C48F', '#C9E3A8']
LIVRES.forEach((l, i) => { const b = document.createElement('button'), c = COUL[(i * 5 + (i >> 3) * 3) % 8]; b.type = 'button'; b.className = 'livre'; b.style.cssText = `--c:${c};--h:${76 + (i * 37) % 24}%;color:${['#138A7A', '#FF6F61', '#1E5138'].includes(c) ? '#fff' : '#15261D'}`; b.innerHTML = `<span>${l.nom}</span>`; b.setAttribute('aria-pressed', 'false'); b.onclick = () => prends(l); et.append(b); l.b = b })
const biblio = rayon(et), page = $('pageLivre'); biblio.demarre(); let ouvertL = null, lectureL = 0, court = null
async function joueLivre(l, texte) {                                            // le vrai compilateur, puis le programme, ligne par ligne
  const moi = ++lectureL, f = l.fichier || 'main.flet'; court?.stop?.(); court = null; if (l.natif) { $('resultat').textContent = l.sortie; return } let r; try { r = await compile({ [f]: texte }, f) } catch { if (moi === lectureL && texte === l.code) $('resultat').textContent = l.sortie; return }
  if (r.cancelled) { if (moi === lectureL) setTimeout(() => moi === lectureL && joueLivre(l, texte), 90); return } if (moi !== lectureL) return
  const faute = r.problems.find(p => p.severity !== 'warning'); $('resultat').classList.toggle('rouge', !r.ok); page.replaceChildren(); page.hidden = !(r.ok && r.module.screen); $('resultat').hidden = !page.hidden; if (!r.ok) { $('resultat').textContent = dis(faute); return }
  const S = []; $('resultat').textContent = ''; const dehors = page.hidden ? atelier2 : page; dehors.replaceChildren(); court = lance_(r.module, dehors, { onPrint: t => { if (moi !== lectureL || S.length > 60) return; S.push(t); $('resultat').textContent = S.join('\n') }, onProblem: p => { if (moi === lectureL) { $('resultat').hidden = false; $('resultat').textContent = [...S, dis(p)].join('\n'); $('resultat').classList.add('rouge') } } })
}
const atelier2 = document.createElement('div'); atelier2.className = 'atelier'; document.body.append(atelier2)
const vl = volet($('exemple'), '', { change: t => { clearTimeout(joueLivre.t); joueLivre.t = setTimeout(() => ouvertL && joueLivre(ouvertL, t), 220) } })
function prends(l, direct) {
  ouvertL = l; for (const x of LIVRES) { x.b.classList.toggle('sorti', x === l); x.b.setAttribute('aria-pressed', x === l) } biblio.va(l.b.offsetLeft + l.b.offsetWidth / 2, direct); $('nomLivre').textContent = l.nom; $('dit').textContent = l.dit; vl.mets(l.code); vl.zone.readOnly = !!l.natif; $('resultat').classList.remove('rouge'); $('resultat').hidden = false; page.hidden = true
  if (direct) $('resultat').textContent = l.sortie; else { $('resultat').textContent = la() ? '' : l.sortie; joueLivre(l, l.code) }
}
prends(LIVRES[0], true); addEventListener('resize', () => biblio.cadre()); document.fonts.ready.then(() => { biblio.cadre(); biblio.va(ouvertL.b.offsetLeft + ouvertL.b.offsetWidth / 2, true) })
etapes(document.querySelector('.etapes'))
// ---------- le defilement tire un peu sur l'eau et sur les personnages
const tire = (s, d = 0) => { const r = document.documentElement.style; r.setProperty('--tire', s.toFixed(2) + 'px'); r.setProperty('--pli', (s / 10).toFixed(3)); sc.tire(s / 8, d); piste.tire(s / 8, d); caisse.tire(s / 8, d); piste2.tire(s / 8, d); chasseur.tire(s / 8, d); machine.tire(s / 8, d); mage.tire(s / 8, d) }
ressort((s, d, dt) => { mare.tire(d * dt); tire(s, d) }); if (q.get('tire')) setTimeout(() => tire(+q.get('tire')), 700); if (q.get('saut')) { sc.tire(-1, -2400); sc.simule(.05); sc.tire(-1); sc.simule(+q.get('saut')) }
