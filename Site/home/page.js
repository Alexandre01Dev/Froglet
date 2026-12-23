import { phrase, langue, maison, FROGLET, RIBBIT } from './mots.js'
import { scene } from './marche.js'
import { tadpole, ENUMS } from './tadpole.js'
import { danse } from './danse.js'
import { coffre } from './coffre.js'
import { cirque } from './cirque.js'
import { lien, mot as mot_ } from './lien.js'
import { filet } from './filet.js'
import { DE } from './langues-du-de.js'
import { REFLEXES } from './reflexes.js'
import { robot } from './robot.js'
import { terminal } from './terminal.js'
import { magie } from './magie.js'
import { rayon } from './rayon.js'
import { SORTIES, LIVRES } from './sorties.js'
import { joueFrog, range } from './livre-frog.js'
import { etapes } from './etapes.js'
import { INTEROP, ROUE_FLET } from './interop.js'
import { ech, teinte, volet } from './code.js'
import { menu } from './menu.js'
import { execute, repare, compile, lance_, dis, charge, la } from './vrai.js'
import { ressort } from './ressort.js'
import { ligneDeau } from './ligne.js'
const $ = i => document.getElementById(i)
// ---------- la roue
const ROUE_ = phrase('wheelFile') + '.flet'
const ECRAN = `include std.dom;
import ${phrase('wheelFile')}.{corners}

state sides = 4;

export fun App(): Node {
    return <svg viewBox="-60 -60 120 120">
        <polygon points={corners(sides)}/>
    </svg>;
}`
const ROUE = `import std.math.{PI, cos, sin}

/// ${phrase('wheelDoc')}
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
  return { largeur: l, x: Math.round(l * .64), eau: Math.round((ligne - (h.top - t.top)) / s), vide: Math.round(libre / s), gauche: Math.round(f.left / s), s }
}
let c0 = cadre()
const mare = ligneDeau(tete, () => { const { f, t, ligne } = mesures(); return { ligne, falaise: f.right - t.left } })
const quand = (nom, x, force) => { const px = mesures().f.left - tete.getBoundingClientRect().left + x * c0.s; if (nom === 'image') return; else if (nom === 'plouf') mare.tape(px, force); else mare.bulles(px) }
const sc = scene($('route'), { fondDecor: $('decor'), quand, ...c0 })
const mot = n => phrase(n < 3.6 ? 'wheel3' : n < 4.5 ? 'wheel4' : n < 7 ? 'wheel6' : n < 12 ? 'wheel10' : n < 30 ? 'wheel20' : n <= 60.5 ? 'wheel60' : 'wheelLost')
const verdict = () => sc.glisse ? phrase('wheelSlides') : sc.basse ? phrase('wheelLow') : mot(sc.n)
const ok = $('hero').querySelector('.ok'), dureeRoue = n => n < 4.5 ? 5.6 : n < 30 ? 9 : 11.5
const dit = f => { ok.className = f ? 'ok non' : 'ok'; ok.textContent = f || phrase('ok') }
// la page lit le nombre tout de suite, puis le vrai compilateur dessine la roue du programme, quelle qu'elle soit
const lisNombre = t => { const m = t.match(/state\s+sides\s*=\s*(\d+)\s*;/); return m ? +m[1] : 0 }
function roule(faire, bouge = true) { if (!faire()) return; $('verdict').textContent = verdict(); if (bouge) sc.va(dureeRoue(sc.n)) }
const atelier = document.createElement('div'); atelier.className = 'atelier'; atelier.setAttribute('aria-hidden', 'true'); maison().append(atelier)
function coins() {                                                             // la premiere forme que le programme dessine, en points
  const s = atelier.querySelector('svg'), f = s?.querySelector('polygon,polyline,path,rect,circle,ellipse'); if (!f) return boite(); const M = s.getScreenCTM().inverse().multiply(f.getScreenCTM()), pt = q => { const r = s.createSVGPoint(); r.x = q.x; r.y = q.y; const v = r.matrixTransform(M); return [v.x, v.y] }
  if (f.points) return [...f.points].map(pt); const L = f.getTotalLength(), N = 120; return L ? Array.from({ length: N }, (_, i) => pt(f.getPointAtLength(L * i / N))) : null
}
function boite() {                                                             // une autre balise : il pousse l'element lui-meme, sur sa boite et ses coins arrondis
  const tout = atelier.firstElementChild, vue = b => b.offsetWidth >= 1 && b.offsetHeight >= 1, transparent = c => c.backgroundColor === 'rgba(0, 0, 0, 0)' && c.backgroundImage === 'none' && !parseFloat(c.borderTopWidth)
  let b = tout?.children.length === 1 ? tout.firstElementChild : tout; if (!b || !vue(b)) return null
  while (b.childNodes.length === 1 && b.firstElementChild && transparent(getComputedStyle(b)) && vue(b.firstElementChild) && !(b.firstElementChild instanceof SVGElement)) b = b.firstElementChild
  const l = b.offsetWidth, h = b.offsetHeight, c = getComputedStyle(b), P = []
  for (const [nom, x, y, a] of [['TopLeft', 0, 0, 180], ['TopRight', l, 0, 270], ['BottomRight', l, h, 0], ['BottomLeft', 0, h, 90]]) {
    const r = c[`border${nom}Radius`].split(' '), long = (t, d) => t.endsWith('%') ? parseFloat(t) / 100 * d : parseFloat(t) || 0, rx = Math.min(l / 2, long(r[0], l)), ry = Math.min(h / 2, long(r[1] ?? r[0], h)), N = rx > 1 && ry > 1 ? 12 : 0
    for (let i = 0; i <= N; i++) { const t = (a + (N ? 90 * i / N : 0)) * Math.PI / 180; P.push(N ? [(x ? l - rx : rx) + rx * Math.cos(t), (y ? h - ry : ry) + ry * Math.sin(t)] : [x, y]) }
  }
  const copie = b.cloneNode(true), etats = x => [x, ...x.querySelectorAll('*')], cadre_ = document.createElement('div'), a = getComputedStyle(atelier); cadre_.className = 'porte'; cadre_.style.cssText = `width:${l}px;height:${h}px;font:${a.font};color:${a.color}`; Object.assign(copie.style, { margin: 0, width: l + 'px', height: h + 'px', boxSizing: 'border-box' }); if (c.display === 'inline') copie.style.display = 'inline-block'
  if (transparent(c) && !/^(IMG|VIDEO|CANVAS|INPUT|SELECT|TEXTAREA|PROGRESS|METER)$/.test(b.tagName)) copie.style.outline = '1.5px dashed #8FB8A4'; cadre_.inert = true; etats(b).forEach((x, i) => { const y = etats(copie)[i]; if (x instanceof HTMLCanvasElement) x.width && x.height && y.getContext('2d').drawImage(x, 0, 0); else if ('value' in x && !(x instanceof HTMLButtonElement) && !(x instanceof HTMLLIElement)) y.value = x.value }); cadre_.append(copie)
  // une petite chose sans taille ecrite (un mot, un bouton) est montree assez grande pour qu'il puisse la pousser
  let k = 5.4; const bas = (h / 2 + .55 * Math.hypot(l, h) / 2) * k; if (bas < 230 && !b.style.width && !b.style.height && !b.hasAttribute('width')) k *= 230 / bas
  P.boite = { noeud: cadre_, l, h, k }; return P
}
const couleur = f => { const c = f && getComputedStyle(f), t = f?.closest('svg') ? c.fill : c?.backgroundColor; return !t || t === 'none' || /^rgba?\(0, 0, 0/.test(t) || t.startsWith('url') ? null : t }
let essaiRoue = 0; atelier.addEventListener('load', () => vraieRoue(), true)       // une image arrive apres
async function vraieRoue() {
  const moi = ++essaiRoue; let r; try { r = await compile({ 'main.fletx': ed.texte, [ROUE_]: er.texte }, 'main.fletx') } catch { return } if (r.cancelled || moi !== essaiRoue) return
  const faute = r.problems.find(q => q.severity !== 'warning'); if (!r.ok) { dit(dis(faute, true)); $('verdict').textContent = ''; return }
  const x = lance_(r.module, atelier, { onProblem: q => dit(dis(q, true)) }); if (!x.ok) { dit(dis(x.problems[0], true)); return } dit(null)
  const c = coins(), s = atelier.querySelector('svg'), v = s?.viewBox.baseVal, larg = c?.boite ? 648 / c.boite.k : v?.width || s?.getBoundingClientRect().width, perdu = !c && atelier.querySelector('polygon,polyline,path,rect,circle,ellipse')
  if (!c || !larg) { $('verdict').textContent = perdu ? phrase('needsSvg', { name: `<${perdu.localName}>` }) : atelier.textContent.trim() || !atelier.querySelector('.froglet-root > *') ? phrase('wheelNone') : phrase('wheelEmpty', { name: `<${atelier.querySelector('.froglet-root > *').localName}>` }); return } sc.teinte(c.boite ? null : couleur(s.querySelector('polygon,polyline,path,rect,circle,ellipse')))
  const k = 270 / 50 * 120 / larg; if (!sc.forme(c.map(q => [q[0] * k, q[1] * k]))) { $('verdict').textContent = phrase('wheelStuck'); return } sc.porte(...c.boite ? [c.boite.noeud, c.boite.l, c.boite.h, c.boite.k] : []); $('verdict').textContent = verdict(); sc.va(dureeRoue(sc.n))
}
function lis(t, bouge = true) {
  const n = lisNombre(t), simple = n >= 3 && n <= 9999 && t.replace(/sides\s*=\s*\d+/, 'sides = 4') === GABARIT && er.texte === ROUE; clearTimeout(lis.t)
  if (!bouge) { sc.cotes(n, true); $('verdict').textContent = mot(sc.n) } else if (simple && !la()) { dit(null); lis.t = setTimeout(() => roule(() => (sc.porte(), sc.teinte(), sc.cotes(n), true)), lis.vite ? 0 : 430) } else lis.t = setTimeout(vraieRoue, lis.vite ? 0 : 160)
  lis.vite = false; if (n && bulle.isConnected) tuto(n)
}
const depart = +q.get('n') || 4, GABARIT = etroit ? ECRAN.replace(';\n\nexport', ';\n\n\nexport') : ECRAN
const er = volet($('roueflet'), ROUE, { change: () => lis(ed.texte), propose: { nom: ROUE_, fichiers: () => ({ 'main.fletx': ed.texte, [ROUE_]: er.texte }) } }), bulle = document.createElement('div'); bulle.className = 'tuto'; bulle.setAttribute('role', 'status')
const ed = volet($('ecran'), GABARIT.replace('= 4', '= ' + depart), { change: lis, propose: { nom: 'main.fletx', fichiers: () => ({ 'main.fletx': ed.texte, [ROUE_]: er.texte }) }, apres: h => h.replace(/(sides<?\/?\w*>? ?<span class="op">=<\/span> )<span class="nu2">(\d+)/, '$1<span class="nu2 mut">$2') })
const recadre = () => { c0 = cadre(); sc.cadre(c0); mare.peins() }; recadre(); lis(ed.texte, false)
const ide = () => import(RIBBIT + 'ribbit-ide.js'), vraiFrog = () => import(FROGLET + 'frog-cli.js') // le meme frog dans Ribbit et dans le terminal plus bas
const boutonsR = document.querySelectorAll('.ouvre-ribbit'); for (const b of boutonsR) b.addEventListener('pointerenter', () => ide().then(m => m.precharge?.()).catch(() => {}), { once: true })
for (const b of boutonsR) b.onclick = async () => { const m = await ide(); m.ouvre({ files: { 'main.fletx': ed.texte, [ROUE_]: er.texte }, actif: 'main.fletx', projet: phrase('wheelFile'), depuis: $('hero'), compile, frog: vraiFrog, onFerme(f) { let change = false; for (const [v, n] of [[ed, 'main.fletx'], [er, ROUE_]]) if (f[n] !== undefined && f[n] !== v.texte) { v.mets(f[n]); change = true } if (change) { lis.vite = true; lis(ed.texte) } } }) }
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
  const [t, c] = n < 5 ? [phrase('try', { n }), [8, 30]] : n < 30 ? [phrase('try30'), [30]] : n <= 60 ? [phrase('try100'), [100, 4]] : [phrase('tryRound'), [4, 30]]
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
const etatDanse = f => { $('danseEtat').className = f ? 'ok non' : 'ok'; $('danseEtat').textContent = f || phrase('ok') }
let libre = 0
async function libreDanse(t) {                                                  // un programme que les noeuds de cette page ne savent pas dessiner : on l'execute pour de vrai
  const moi = ++libre; td.arrete(); const r = await execute({ 'main.flet': t, 'stage.flet': SCENE }, 'main.flet'); if (r.annule || moi !== libre) return
  if (r.fautes) { etatDanse(dis(r.fautes[0])); return } etatDanse(null); const mus = t.match(/show\([^)]*Music\.(\w+)/); piste.musique(mus ? mus[1] : 'Disco')
  for (const l of r.lignes.slice(0, 60)) { const m = l.match(/^(dance|drink) (?:\w+\.)?(\w+)$/); if (moi !== libre) return; if (m) await piste.fait(m[1], m[2]) }
}
const dd = volet($('danse'), td.code(), { propose: { nom: 'main.flet', fichiers: () => ({ 'main.flet': dd.texte }) }, change: t => { clearTimeout(libreDanse.t); libre++; const x = td.recoit(t); td.libre(!!x); if (!x) { etatDanse(null); return } if (x.faute) { etatDanse(phrase('line', { line: x.faute[0], message: x.faute[1] })); return } libreDanse.t = setTimeout(() => libreDanse(t), 350) }, apres: h => h.replace(/(<span class="ty">(?:Music|Move|Drink)<\/span><span class="pu">\.<\/span>)<span class="pr">(\w+)<\/span>/g, '$1<span class="pr choisir">$2</span>') })
$('danse').querySelector('pre').parentNode.prepend(lecture)
dd.zone.addEventListener('click', () => {                                       // un clic sur une valeur d'enum ouvre la liste
  const v = dd.zone.value, i = dd.zone.selectionStart; if (i !== dd.zone.selectionEnd) return; const re = /\b(Music|Move|Drink)\.(\w+)/g; let m; while ((m = re.exec(v)) && !(i >= m.index && i <= m.index + m[0].length)); if (!m || v.slice(0, m.index).split('\n').pop().startsWith('import')) return
  const code = $('danse').querySelector('code'), w = document.createTreeWalker(code, 4), deb = m.index + m[1].length + 1; let n, k = 0; while ((n = w.nextNode()) && k + n.data.length <= deb) k += n.data.length; if (!n) return; const r = document.createRange(); r.selectNodeContents(n)
  menu(r.getBoundingClientRect(), ENUMS[m[1]], m[2], { titre: m[1], choisir: o => { const z = dd.zone; z.value = v.slice(0, deb) + o + v.slice(deb + m[2].length); z.selectionStart = z.selectionEnd = deb + o.length; z.dispatchEvent(new Event('input')) }, survole: m[1] === 'Music' ? null : o => { td.arrete(); piste.fait(m[1] === 'Move' ? 'dance' : 'drink', o) } })
})
$('lance').onclick = () => { libre++; $('toile').classList.contains('libre') ? libreDanse(dd.zone.value) : td.lance() }
addEventListener('resize', () => { piste.cadre(largeurPiste()); td.range() }); td.range()
// ---------- les autres langages, dans les deux sens : la meme fonction, un fichier qui la donne et un programme qui s'en sert
const li = $('langages'), piste2 = cirque($('cirque')); piste2.fige(.9); piste2.demarre(); let lg = 0, trompe = false, sens = q.get('sens') === 'out' ? 'out' : 'in'; const fil = lien($('fenetres'))
const relie = anime => { const e = INTEROP[lg][sens]; fil.trace(mot_($('etranger').querySelector('code'), (sens === 'in' ? e.mot : 'turn') + '('), mot_($('importe').querySelector('code'), sens === 'in' ? e.mot : e.mot + '('), anime) }
const marque = (h, m, s = 'fn') => h.replace(`<span class="${s}">${m}</span>`, `<span class="${s} relie">${m}</span>`)
function montre(i, anime = true) {
  lg = i; const L = INTEROP[i], e = L[sens], dedans = sens === 'in', faux = dedans && trompe && e.faux; $('nomEtranger').textContent = dedans ? e.fichier : 'wheel.flet'; $('noteEtranger').textContent = phrase(!dedans ? 'yourFroglet' : e.entete ? 'withHeader' : e.prepare ? 'madeLibrary' : 'theirFile', { name: e.entete }); $('nomPropre').textContent = dedans ? 'main.flet' : e.fichier
  volet($('etranger'), dedans ? e.code : ROUE_FLET, { langue: dedans ? L.langue : 'froglet', apres: h => marque(h, dedans ? e.mot : 'turn') })
  volet($('importe'), dedans ? (faux ? e.faux : e.main) : e.code, { langue: dedans ? 'froglet' : L.langue, apres: h => dedans ? (faux ? h.replace('<span class="st">"0.3"</span>', '<span class="st fautif">"0.3"</span>') : h).replace(`{</span>${e.mot}<`, `{</span><span class="relie">${e.mot}</span><`) : marque(h, e.mot) })
  $('fiche').hidden = !dedans && !e.commande; $('fiche').innerHTML = dedans ? `<b>${teinte(e.signature, 'froglet')}</b><span>${ech(e.doc)}</span>` : `<b>$ ${ech(e.commande || '')}</b>`; $('sortie').textContent = faux ? e.faute.replace(/^Ligne (\d+) : (.*)$/s, (_, line, message) => phrase('line', { line, message })) : (!dedans && e.lance ? `$ ${e.lance}\n` : dedans && e.prepare ? `$ ${e.prepare}\n$ frog run main.flet\n` : '') + e.sortie; $('sortie').classList.toggle('rouge', !!faux); $('trompe').hidden = !dedans || !e.faux; $('trompe').textContent = phrase(trompe ? 'putBack' : 'wrong')
  ;[...li.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); if (anime) piste2.langage(dedans ? L.nom : 'Froglet'); relie(anime)
}
INTEROP.forEach((L, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = L.nom; b.onclick = () => montre(i); li.append(b) })
function tourneVers(s, anime = true) { sens = s; for (const b of document.querySelectorAll('[data-sens]')) b.setAttribute('aria-pressed', b.dataset.sens === s); [...li.children].forEach((b, i) => { b.hidden = !INTEROP[i][s] }); if (!INTEROP[lg][s]) lg = INTEROP.findIndex(L => L[s]); montre(lg, anime) }
for (const b of document.querySelectorAll('[data-sens]')) b.onclick = () => tourneVers(b.dataset.sens); lg = Math.max(0, +q.get('langage') || 0); tourneVers(sens, false); piste2.langage(sens === 'in' ? INTEROP[lg].nom : 'Froglet')
$('trompe').onclick = () => { trompe = !trompe; montre(lg, false) }; addEventListener('resize', () => relie(false)); document.fonts.ready.then(() => relie(false))
new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); relie(true) } }, { threshold: .5 }).observe($('fenetres'))
// ---------- votre propre syntaxe : une phrase par face du de. Le compilateur de la page lit la grammaire, le fichier et le programme pour de vrai
const LD = DE[q.get('langue') || langue] || DE.en, PROG_DE = LD['main.flet'].trim(), avecDe = (t, n) => t.replace(/(const dice = )\d+/, '$1' + n)
let faceDe = 6, essaiDe = 0
const motsCles = () => { const m = new Set(); for (const [, l] of (vm?.texte ?? LD['prizes.fgram']).matchAll(/keywords((?:\s+"[^"]*")+)/g)) for (const [, w] of l.matchAll(/"([^"]*)"/g)) for (const x of w.split(/\s+/)) m.add(x); return m }
let vm = null; const teinteRegles = h => { const m = motsCles(); return h.replace(/[\p{L}\p{M}’']+/gu, (w, i, s) => s[i - 1] !== '<' && s[i - 1] !== '/' && !/<[^>]*$/.test(s.slice(0, i)) && m.has(w) ? `<span class="kw">${w}</span>` : w) }
const etatDe = f => { $('regleEtat').className = f ? 'ok non' : 'ok'; $('regleEtat').textContent = f || phrase('ok') }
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
const auRepos = () => { $('corrige').textContent = 'frog check'; $('corrige').disabled = false; etatReflexe(phrase('habit', { name: VIEUX[or].nom }), false) }
function origine(i) { or = i; ronde++; chasseur.vide(); vr.mets(VIEUX[i].avant); [...lr.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); auRepos() }
VIEUX.forEach((v, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = v.nom; b.onclick = () => origine(i); lr.append(b) }); origine(0)
$('corrige').onclick = async () => {
  const moi = ++ronde, avant = vr.texte, v = VIEUX[or]; if (avant === v.apres || $('corrige').textContent === phrase('again')) { origine(or); return } $('corrige').disabled = true
  let apres, mots, reste = []; if (avant === v.avant) { apres = v.apres; mots = v.mots } else { const r = await repare(avant).catch(() => null); if (!r || r.annule || moi !== ronde) { $('corrige').disabled = false; return } apres = r.texte; reste = r.restent; const vus = new Set(); mots = []; for (const f of r.faits) { const a = f.avant.trim().split(/(\s+|[()\[\]{},;])/), b = f.apres, m = a.find(x => x.trim() && !b.includes(x.trim())); if (m && !vus.has(m)) { vus.add(m); mots.push([f.ligne, m.trim().slice(0, 18)]) } } }
  const A = avant.split('\n'), B = apres.split('\n'), code = $('reflexe').querySelector('code'), H = parseFloat(getComputedStyle(code).lineHeight) || 23; const peins = faites => { code.innerHTML = A.map((l, i) => l === (B[i] ?? l) ? teinte(l, 'froglet') : faites.has(i) ? `<span class="neuve">${teinte(B[i], 'froglet')}</span>` : `<span class="vieille">${ech(l)}</span>`).join('\n') }
  const faites = new Set(); peins(faites); etatReflexe(phrase('reads'), false); const r = code.getBoundingClientRect(), base = new Map(); for (const [l, m] of mots) base.set(l, (base.get(l) || 0) + 1)
  const col = (l, m) => { const i = A[l - 1].indexOf(m.replace(/ … /g, ' ').split(' ')[0]); return r.left + Math.max(0, i) * 8.1 + 20 }
  await chasseur.chasse(mots.slice(0, 7).map(([l, m]) => ({ mot: m, x: Math.min(col(l, m), r.left + 420), y: r.top + (l - .5) * H, la: () => { const k = base.get(l) - 1; base.set(l, k); if (!k) { faites.add(l - 1); if (moi === ronde) peins(faites) } } }))); if (moi !== ronde) return
  vr.mets(apres); $('corrige').disabled = false; $('corrige').textContent = phrase('again'); const n = A.filter((l, i) => l !== B[i]).length; reste.length ? etatReflexe((n ? phrase('repaired', { count: n }) + ' · ' : '') + phrase('line', { line: reste[0].line, message: reste[0].message }), false) : etatReflexe(n ? phrase('isFroglet', { count: n }) : phrase('nothing'), true)
}
// ---------- l'IA : le vrai frog, dans un terminal de la page
const machine = robot($('robot')); machine.fige(.9); machine.demarre()
const questions = [...document.querySelectorAll('[data-commande]')]
const term = terminal($('terminal'), {
  module: vraiFrog, fichiers: { 'main.flet': 'let frogs = ["Kero", "Lily", "Moss"];\nfor (const frog of frogs) {\n    console.log("Coâ, " + frog);\n}\n' }, humeur: h => machine.est(h),
  debut(cmd) { const q = questions.find(q => q.dataset.commande === cmd); q?.classList.remove('fait', 'rate'); q?.classList.add('court'); for (const x of questions) x.classList.remove('suivante') },
  fini(cmd, ok) {                                                                // une coche si frog a reussi, une croix sinon ; et ce qu'il vaut mieux demander ensuite
    const i = questions.findIndex(q => q.dataset.commande === cmd), q = questions[i]; q?.classList.remove('court'); q?.classList.add(ok ? 'fait' : 'rate')
    const relis = questions.find(x => x.dataset.commande.startsWith('frog check')), suite = !ok && q !== relis && /\.flet\b/.test(cmd) ? relis : questions.slice(i + 1).concat(questions).find(x => x !== q && !x.classList.contains('fait'))
    if (!ok && suite === relis) machine.dit(phrase('askCheck')); suite?.classList.add('suivante'); term.propose(suite ? suite.dataset.commande : 'frog help')
  },
})
async function demande(q, moi = true) {                                          // le robot pose la question, frog repond
  for (const x of questions) x.setAttribute('aria-pressed', x === q); machine.dit(q.querySelector('b').textContent); const avant = q.dataset.avant
  if (avant && !term.disque[q.dataset.commande.replace(/^\S+ /, '')]) await term.tape(avant, moi); await term.tape(q.dataset.commande, moi)
}
term.propose(questions[0].dataset.commande); for (const q of questions) q.onclick = () => demande(q)
$('terminal').addEventListener('pointerenter', () => vraiFrog().then(m => m.charge({ files: term.disque, cwd: '/pond' })).catch(() => {}), { once: true })
if (!navigator.connection?.saveData) { const guet = new IntersectionObserver(e => { if (!e[e.length - 1].isIntersecting) return; guet.disconnect(); if (!questions.some(q => q.getAttribute('aria-pressed') === 'true')) demande(questions[0], false) }, { threshold: .7 }); guet.observe($('terminal')) } // la premiere question se pose toute seule
// ---------- les sorties : un seul fichier, quatre usages
const lc = $('cibles'), mage = magie($('magie')); mage.fige(.9); mage.demarre(); const fil2 = lien($('fenetres2')); let cb = 0
volet($('roueFlet'), SORTIES.wheel, { apres: h => h.replace('<span class="fn">turn</span>', '<span class="fn relie">turn</span>') })
const relie2 = a => fil2.trace(mot_($('roueFlet').querySelector('code'), 'turn('), mot_($('usage').querySelector('code'), SORTIES.usages[cb].mot), a)
function sortie(i, anime = true) { cb = i; const u = SORTIES.usages[i]; $('nomUsage').textContent = u.fichier; volet($('usage'), u.code, { langue: u.langue, apres: h => h.replace(new RegExp(`(<span class="fn">)(${u.mot})(</span>)`), '<span class="fn relie">$2$3') }); $('faire').textContent = u.sortie; [...lc.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); if (anime) mage.sors(u.cle); relie2(anime); vitrine(u) }
// la page web est la vraie : compilee et lancee ici, le bouton compte
let montree = null; async function vitrine(u) {
  const ou = $('pageSortie'); montree?.stop?.(); montree = null; ou.hidden = u.cle !== 'page'; if (ou.hidden) return; ou.innerHTML = '<button type="button">Rolled 0.00 m</button>'
  try { let r; do { r = await compile({ 'main.fletx': u.code, 'wheel.flet': SORTIES.wheel }, 'main.fletx'); if (r.cancelled) await new Promise(q => setTimeout(q, 90)) } while (r.cancelled && !ou.hidden); if (!r.ok || ou.hidden) return; ou.replaceChildren(); montree = lance_(r.module, ou) } catch { /* sans compilateur, on garde l'image de la page */ }
}
SORTIES.usages.forEach((u, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = phrase(u.nom); b.onclick = () => sortie(i); lc.append(b) }); sortie(0, false)
addEventListener('resize', () => relie2(false)); document.fonts.ready.then(() => relie2(false)); new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); sortie(cb) } }, { threshold: .5 }).observe($('fenetres2'))
// ---------- la bibliotheque : on prend un livre sur l'etagere, son exemple tourne pour de vrai dans la page
const et = $('rayon'), COUL = ['#138A7A', '#86C440', '#FFD25A', '#FF6F61', '#1E5138', '#8FDCCB', '#E9C48F', '#C9E3A8']
LIVRES.forEach((l, i) => { const b = document.createElement('button'), c = COUL[(i * 5 + (i >> 3) * 3) % 8]; b.type = 'button'; b.className = 'livre'; b.style.cssText = `--c:${c};--h:${76 + (i * 37) % 24}%;color:${['#138A7A', '#FF6F61', '#1E5138'].includes(c) ? '#fff' : '#15261D'}`; b.innerHTML = `<span>${l.nom}</span>`; b.setAttribute('aria-pressed', 'false'); b.onclick = () => prends(l); et.append(b); l.b = b })
const biblio = rayon(et), page = $('pageLivre'); biblio.demarre(); let ouvertL = null, lectureL = 0, court = null
async function joueLivre(l, texte) {                                            // le vrai compilateur, puis le programme, ligne par ligne
  const moi = ++lectureL, f = l.fichier || 'main.flet'; court?.stop?.(); court = null; if (l.frog) { joueFrog(l, texte, { page, encore: () => ouvertL === l, ecris(t, rouge) { $('resultat').textContent = t; $('resultat').hidden = t === ''; $('resultat').classList.toggle('rouge', rouge) } }); return } let r; try { r = await compile({ [f]: texte }, f) } catch { if (moi === lectureL && texte === l.code) $('resultat').textContent = l.sortie; return }
  if (r.cancelled) { if (moi === lectureL) setTimeout(() => moi === lectureL && joueLivre(l, texte), 90); return } if (moi !== lectureL) return
  const faute = r.problems.find(p => p.severity !== 'warning'); $('resultat').classList.toggle('rouge', !r.ok); page.replaceChildren(); page.hidden = !(r.ok && r.module.screen); $('resultat').hidden = !page.hidden; if (!r.ok) { $('resultat').textContent = dis(faute); return }
  const S = []; $('resultat').textContent = ''; const dehors = page.hidden ? atelier2 : page; dehors.replaceChildren(); court = lance_(r.module, dehors, { onPrint: t => { if (moi !== lectureL || S.length > 60) return; S.push(t); $('resultat').textContent = S.join('\n') }, onProblem: p => { if (moi === lectureL) { $('resultat').hidden = false; $('resultat').textContent = [...S, dis(p)].join('\n'); $('resultat').classList.add('rouge') } } })
}
const atelier2 = document.createElement('div'); atelier2.className = 'atelier'; maison().append(atelier2)
const vl = volet($('exemple'), '', { propose: { nom: 'main.flet', fichiers: () => ({ [ouvertL?.fichier || 'main.flet']: vl.texte }), get fichier() { return ouvertL?.fichier } }, change: t => { clearTimeout(joueLivre.t); joueLivre.t = setTimeout(() => ouvertL && joueLivre(ouvertL, t), 220) } })
function prends(l, direct) {
  ouvertL = l; for (const x of LIVRES) { x.b.classList.toggle('sorti', x === l); x.b.setAttribute('aria-pressed', x === l) } biblio.va(l.b.offsetLeft + l.b.offsetWidth / 2, direct); $('nomLivre').textContent = l.nom; $('dit').textContent = phrase(l.dit); vl.mets(l.code); range(); page.replaceChildren(); $('resultat').classList.remove('rouge'); $('resultat').hidden = false; page.hidden = true
  if (direct) $('resultat').textContent = l.sortie; else { $('resultat').textContent = la() && !l.frog ? '' : l.sortie; $('resultat').hidden = !!l.dessin; joueLivre(l, l.code) }
}
prends(LIVRES[0], true); addEventListener('resize', () => biblio.cadre()); document.fonts.ready.then(() => { biblio.cadre(); biblio.va(ouvertL.b.offsetLeft + ouvertL.b.offsetWidth / 2, true) })
etapes(document.querySelector('.etapes'))
// ---------- le defilement tire un peu sur l'eau et sur les personnages
const tire = (s, d = 0) => { const r = document.documentElement.style; r.setProperty('--tire', s.toFixed(2) + 'px'); r.setProperty('--pli', (s / 10).toFixed(3)); sc.tire(s / 8, d); piste.tire(s / 8, d); caisse.tire(s / 8, d); piste2.tire(s / 8, d); chasseur.tire(s / 8, d); machine.tire(s / 8, d); mage.tire(s / 8, d) }
ressort((s, d, dt) => { mare.tire(d * dt); tire(s, d) }); if (q.get('tire')) setTimeout(() => tire(+q.get('tire')), 700); if (q.get('saut')) { sc.tire(-1, -2400); sc.simule(.05); sc.tire(-1); sc.simule(+q.get('saut')) }
