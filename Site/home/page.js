// The home page: the wheel, then what each section does. The wheel starts at once; the others start when the page has nothing else to do, or
// as soon as the reader comes near one.
import './repos.js'
import { phrase, maison, langue } from './words.js'
import { scene } from './walk.js'
import { volet, teinte } from './code.js'
import { compile, lance_, dis, charge, la } from './compiler.js'
import { ressort } from './spring.js'
import { ligneDeau } from './waterline.js'
import { openRibbit, warmRibbit, hasRibbit } from './ribbit.js'
import { depths } from './depths.js'
const $ = i => document.getElementById(i)
// ---------- la roue
// On a phone, the window is the code alone, and a row of numbers under it: the program there is shorter, and its letters are larger.
const phone = matchMedia('(max-width:620px)').matches; $('hero').dataset.shape = phone ? 'simple' : 'whole'
const ROUE_ = phrase('wheelFile') + (phone ? '.fletx' : '.flet')
const ECRAN = phone ? `include std.dom;
import ${phrase('wheelFile')}.{Wheel}

state sides = 4;

export fun App(): Node {
    return <Wheel sides={sides}/>;
}` : `include std.dom;
import ${phrase('wheelFile')}.{corners}

state sides = 4;

export fun App(): Node {
    return <svg viewBox="-60 -60 120 120">
        <polygon points={corners(sides)}/>
    </svg>;
}`
const COINS = `import std.math.{PI, cos, sin}

/// ${phrase('wheelDoc')}
export fun corners(n: Int): String {
    var points = "";
    for (i in 0..n) {
        const a = 2.0 * PI * Float(i) / Float(n);
        points += "\${50.0 * cos(a)},\${50.0 * sin(a)} ";
    }
    return points;
}`
const ROUE = phone ? `include std.dom;
${COINS.replace('export ', '')}

export fun Wheel(sides: Int): Node {
    return <svg viewBox="-60 -60 120 120">
        <polygon points={corners(sides)}/>
    </svg>;
}` : COINS
const q = new URLSearchParams(location.search), etroit = matchMedia('(max-width:900px)').matches
const tete = $('tete'), falaise = document.querySelector('.falaise')
const mesures = () => { const f = falaise.getBoundingClientRect(), h = $('hero').getBoundingClientRect(), t = tete.getBoundingClientRect(); return { f, h, t, ligne: h.top - t.top + h.height * .56 } }
// On a phone the window is in the middle, and hides the pond: it slides to the left while the frog falls in, and comes back with it.
const pont = { la: 0, v: 0, t: 0, loin: () => phone ? Math.round(document.documentElement.clientWidth * .36) : 0 }
function glisse() {
  const { mode, no } = sc.etat, but = mode === 'perdue' && no > 1 && no < 7 ? pont.loin() : 0, t = performance.now(), dt = Math.min(.034, (t - pont.t) / 1000); pont.t = t
  if (pont.la === but && !pont.v) return
  pont.v += (38 * (but - pont.la) - 12.3 * pont.v) * dt; pont.la += pont.v * dt; if (Math.abs(but - pont.la) < .3 && Math.abs(pont.v) < 4) { pont.la = but; pont.v = 0 }
  falaise.style.transform = pont.la ? `translateX(${-pont.la.toFixed(1)}px)` : ''; const { f, t: tour } = mesures(); mare.bord(f.right - tour.left)
}
const cadre = () => {                                                          // la grenouille garde sa taille, et il lui reste de l'eau a droite
  const { f, h, t, ligne } = mesures(), libre = document.documentElement.clientWidth - f.right - pont.la + pont.loin(), s = phone ? .14 : Math.max(.1, Math.min(.2, (libre - 8) / 560)), l = Math.round(f.width / s)
  for (const i of ['route', 'decor']) $(i).setAttribute('viewBox', `0 0 ${l} 800`); 
  $('route').style.clipPath = `polygon(-3000px -4000px,6000px -4000px,6000px 6000px,${f.width}px 6000px,${f.width}px ${(800 * s + 1.5).toFixed(1)}px,-3000px ${(800 * s + 1.5).toFixed(1)}px)`   // ce qui tombe passe derriere l'editeur
  return { largeur: l, x: Math.round(l * .64), eau: Math.round((ligne - (h.top - t.top)) / s), vide: Math.round(libre / s), gauche: Math.round((f.left + pont.la) / s), s }
}
let c0 = cadre()
const mare = ligneDeau(tete, () => { const { f, t, ligne } = mesures(); return { ligne, falaise: f.right - t.left } })
const quand = (nom, x, force) => { const px = mesures().f.left - tete.getBoundingClientRect().left + x * c0.s; if (nom === 'image') { if (phone) glisse() } else if (nom === 'plouf') mare.tape(px, force); else mare.bulles(px) }
const sc = scene($('route'), { fondDecor: $('decor'), quand, ...c0 })
const mot = n => phrase(n < 3.6 ? 'wheel3' : n < 4.5 ? 'wheel4' : n < 7 ? 'wheel6' : n < 12 ? 'wheel10' : n < 29.5 ? 'wheel20' : n <= 60.5 ? 'wheel60' : 'wheelLost')
const verdict = () => sc.glisse ? phrase('wheelSlides') : sc.basse ? phrase('wheelLow') : mot(sc.n)
const ok = $('hero').querySelector('.ok'), dureeRoue = n => n < 4.5 ? 5.6 : n < 29.5 ? 9 : 11.5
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
const depart = +q.get('n') || 4, GABARIT = etroit && !phone ? ECRAN.replace(';\n\nexport', ';\n\n\nexport') : ECRAN
const er = volet($('roueflet'), ROUE, { change: () => lis(ed.texte), propose: { nom: ROUE_, fichiers: () => ({ 'main.fletx': ed.texte, [ROUE_]: er.texte }) } }), bulle = document.createElement('div'); bulle.className = 'tuto'; bulle.setAttribute('role', 'status')
const ed = volet($('ecran'), GABARIT.replace('= 4', '= ' + depart), { change: lis, propose: { nom: 'main.fletx', fichiers: () => ({ 'main.fletx': ed.texte, [ROUE_]: er.texte }) }, apres: h => h.replace(/(sides<?\/?\w*>? ?<span class="op">=<\/span> )<span class="nu2">(\d+)/, '$1<span class="nu2 mut">$2') })
const recadre = () => { c0 = cadre(); sc.cadre(c0); mare.peins() }; recadre(); lis(ed.texte, false)
// l'editeur s'ouvre sur cet exemple, et ce qu'on y change revient dans la page
const ouvre = () => openRibbit({ 'main.fletx': ed.texte, [ROUE_]: er.texte }, 'main.fletx', phrase('wheelFile'), $('hero'), f => { let change = false; for (const [v, n] of [[ed, 'main.fletx'], [er, ROUE_]]) if (f[n] !== undefined && f[n] !== v.texte) { v.mets(f[n]); change = true } if (change) { lis.vite = true; lis(ed.texte) } })
// On a phone the row of the files is not there, so its button stands under the numbers. Safari does not give the focus to a button that is clicked:
// the button takes it, and has it again when the window closes.
if (phone) $('hero').append(document.querySelector('.ouvre-ribbit.etroit'))
for (const b of document.querySelectorAll('.ouvre-ribbit')) if (hasRibbit) { for (const comes of ['pointerenter', 'focus']) b.addEventListener(comes, warmRibbit, { once: true }); b.addEventListener('click', () => { b.focus({ preventScroll: true }); ouvre() }) } else b.hidden = true
for (const z of document.querySelectorAll('[data-modifiable]')) z.addEventListener('pointerenter', () => charge().catch(() => {}), { once: true })
// ---------- le petit tuto, accroche au nombre
let frappe = 0
// On a phone, a tap on the number opens the keypad of the numbers; the rest of the code stays as it is.
const touche = phone && Object.assign(document.createElement('input'), { className: 'nombre', inputMode: 'numeric', maxLength: 4, autocomplete: 'off' })
if (phone) {
  $('ecran').parentNode.after(bulle); $('ecran').append(touche); ed.zone.readOnly = true; ed.zone.tabIndex = -1; touche.setAttribute('aria-label', phrase('editable'))
  let avant = depart; touche.onfocus = () => { avant = lisNombre(ed.texte) || avant; frappe++; touche.value = avant; touche.select() }
  touche.oninput = () => { const s = touche.value = touche.value.replace(/\D/g, ''); ed.mets(ed.texte.replace(/(sides\s*=\s*)\d*/, `$1${s}`)); pose(); if (+s >= 3) ed.zone.dispatchEvent(new Event('input')) }
  touche.onkeydown = e => { if (e.key === 'Enter') touche.blur() }; touche.onblur = () => { if (+touche.value < 3) ecris(avant) }
} else $('ecran').append(bulle)
const pose = () => {
  const s = $('ecran').querySelector('.mut')
  if (phone) { if (s) { const a = s.getBoundingClientRect(), b = $('ecran').getBoundingClientRect(); touche.style.left = a.left - b.left + a.width / 2 + 'px'; touche.style.top = a.top - b.top + a.height / 2 + 'px' } return }
  if (!s) { bulle.hidden = true; return }
  bulle.hidden = false; const a = s.getBoundingClientRect(), b = $('ecran').getBoundingClientRect(), l = bulle.offsetWidth, sous = a.right - b.left + 30 + l > b.width - 8, x = sous ? Math.max(8, Math.min(a.left - b.left - 24, b.width - l - 8)) : a.right - b.left + 30
  bulle.classList.toggle('dessous', sous); bulle.style.left = x + 'px'; bulle.style.top = a.top - b.top + (sous ? a.height + 9 : a.height / 2) + 'px'; bulle.style.setProperty('--fleche', a.left - b.left + a.width / 2 - x - 5 + 'px')
}
function ecris(n) {                                                            // comme au clavier : on efface, puis on tape
  const z = ed.zone, moi = ++frappe, a = z.value.match(/state\s+sides\s*=\s*/), d = a.index + a[0].length, fin = d + z.value.slice(d).match(/^\d*/)[0].length, s = String(n); let i = 0
  const met = t => { z.value = t; z.dispatchEvent(new Event('input')) }, av = z.value.slice(0, d), ap = z.value.slice(fin)
  const tape = () => { if (moi !== frappe) return; if (i < s.length) { i++; ed.mets(av + s.slice(0, i) + ap); pose(); if (i === s.length) { lis.vite = true; met(av + s + ap) } else setTimeout(tape, 170) } }
  ed.mets(av + ' ' + ap); setTimeout(tape, 200)
}
function tuto(n) {
  if (phone) {                                                                 // every number stays there: the one of the program is pressed
    bulle.firstChild || bulle.append(document.createElement('span'), ...[3, 4, 8, 30, 100].map(v => Object.assign(document.createElement('button'), { type: 'button', textContent: v, onclick: () => ecris(v) })))
    bulle.firstChild.textContent = phrase('try', { n }); for (const b of bulle.querySelectorAll('button')) b.setAttribute('aria-pressed', b.textContent === String(n)); pose(); return
  }
  const [t, c] = n < 5 ? [phrase('try', { n }), [8, 30]] : n < 30 ? [phrase('try30'), [30]] : n <= 60 ? [phrase('try100'), [100, 4]] : [phrase('tryRound'), [4, 30]]
  bulle.innerHTML = `<span>${t}</span>`; for (const v of c) { const b = document.createElement('button'); b.type = 'button'; b.textContent = v; b.onclick = () => ecris(v); bulle.append(b) }
  pose()
}
addEventListener('resize', () => { recadre(); pose() }); document.fonts.ready.then(pose)
tuto(depart)
await document.fonts.ready; recadre(); pose()
if (q.get('t')) { mare.simule(.5); sc.fige(+q.get('t')); mare.simule(+q.get('eau') || .25) } else { sc.demarre(); setTimeout(() => sc.va(2.7), 1400) }
// ---------- the pond goes on, on the sides of the page
depths(document.querySelector('.home'), $('tete'))
// ---------- the sections, one after the other
const pulled = []                                                              // what the scroll pulls on a little: { tire }
// Each says the files it needs. They come once the wheel turns, or as soon as the reader comes near: on a phone's network, the first
// screen would wait for all of them.
const sections = [
  ['langage', ['compare'], it => it.compare($('comparaison'))], ['vitesse', ['gulp', 'rivals'], it => { it.gulp($('rapide')); return it.rivals($('rivaux')) }],
  ['brancher', ['plugs'], it => it.plugs($('branche'))],
  ['autres', ['languages', 'unroll'], it => { const others = it.languages(q); it.unroll(document.querySelector('.deroule'), q.has('langage') || q.has('sens') || location.hash === '#autres'); return others }],
  ['syntaxe', ['tongues'], it => it.tongues(q)], ['agrandir', ['newwords'], it => it.newWords($('agrandit'))], ['ecrit', ['written'], it => it.written($('ecriture'))], ['ia', ['learning'], it => it.learning()], ['reflexes', ['habits'], it => it.habits()],
  ['sorties', ['targets'], it => it.targets()], ['scripts', ['sandbox'], it => it.sandbox()], ['bibliotheque', ['shelf'], it => it.shelf()], ['tadpole', ['dancing'], it => it.dancing()],
  ['contribuer', ['helping'], it => it.helping()],
  ['plus', [], () => {                                                              // the picture of LilyFrame's pond, for this width and language
    const box = $('lilyframe'), at = size => new URL(`./lilyframe/${size}-${langue}.webp`, import.meta.url).href
    box.querySelector('.lf-etang').innerHTML = `<picture><source media="(max-width:560px)" srcset="${at('tall')}"><img src="${at('wide')}" alt="" loading="lazy" decoding="async"></picture>`
    new IntersectionObserver((seen, eye) => { if (seen.at(-1).isIntersecting) { box.dataset.vu = ''; eye.disconnect() } }, { threshold: .3 }).observe(box) }],
  ['commencer', [], () => { for (const code of $('commencer').querySelectorAll('[data-ink]')) code.innerHTML = teinte(code.textContent, code.dataset.ink) }],
], started = new Map(), bring = files => Promise.all(files.map(file => import(`./${file}.js`))).then(all => Object.assign({}, ...all))
function start([id, files, begin]) {
  if (!started.has(id)) { near.unobserve($(id)); started.set(id, bring(files).then(it => { const part = begin(it); if (part?.tire) pulled.push(part) })
    .catch(error => console.error(id, error))   // one that fails leaves the others alone: its text is in the page
    .then(() => { for (const z of $(id).querySelectorAll('[data-modifiable]')) z.addEventListener('pointerenter', () => charge().catch(() => {}), { once: true }) })) }
  return started.get(id)
}
const near = new IntersectionObserver(seen => { for (const e of seen) if (e.isIntersecting) start(sections.find(([id]) => id === e.target.id)) }, { rootMargin: '700px' }), idle = window.requestIdleCallback ?? (go => setTimeout(go, 60))
start(sections[0]); for (const [id] of sections) if (!started.has(id)) near.observe($(id))
const others = async () => { const next = sections.find(([id]) => !started.has(id)); if (next) { await start(next); idle(others, { timeout: 900 }) } else { await Promise.all(started.values()); arrive() } }
/** Everything has its size now: an address that asks for a section goes back to it. */
function arrive() {
  const id = decodeURIComponent(location.hash.slice(1)), there = id && document.getElementById(id); if (there && scrollY < 40 + there.offsetTop + innerHeight) there.scrollIntoView({ block: 'start', behavior: 'instant' })
}
for (const [, files] of sections) bring(files).catch(() => {})
if (location.hash) others(); else idle(others, { timeout: 1500 })
// ---------- le defilement tire un peu sur l'eau et sur les personnages
// Ces valeurs ne s'ecrivent que sur ceux qui les lisent et qu'on voit : posees sur la page entiere, elles feraient recalculer le style de
// ses milliers d'elements a chaque image.
const suiveurs = new Set(), connus = new WeakSet(), regard = new IntersectionObserver(vus => { for (const { target: e, isIntersecting } of vus) if (isIntersecting) suiveurs.add(e); else { suiveurs.delete(e); e.style.removeProperty('--tire'); e.style.removeProperty('--pli') } }, { rootMargin: '150px' })
const cherche = () => { for (const e of document.querySelectorAll('.noeud,.mini,.tresor img,.dormeur')) if (!connus.has(e)) { connus.add(e); regard.observe(e) } }
let repose = true
const tire = (s, d = 0) => { if (repose) cherche(); repose = !s && !d; for (const { style } of suiveurs) { style.setProperty('--tire', s.toFixed(2) + 'px'); style.setProperty('--pli', (s / 10).toFixed(3)) } sc.tire(s / 8, d); for (const one of pulled) one.tire(s / 8, d) }
ressort((s, d, dt) => { mare.tire(d * dt); tire(s, d) }); if (q.get('tire')) setTimeout(() => tire(+q.get('tire')), 700); if (q.get('saut')) { sc.tire(-1, -2400); sc.simule(.05); sc.tire(-1); sc.simule(+q.get('saut')) }
