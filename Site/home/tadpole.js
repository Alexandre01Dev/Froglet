// Tadpole en petit : le meme programme en code et en noeuds. Chaque geste sur un noeud reecrit le code, chaque ligne de code redessine les noeuds.
import { phrase } from './words.js'
import { lisse } from './walk.js'
import { menu, palette, fermeMenu } from './menu.js'
const NS = 'http://www.w3.org/2000/svg', { sin, cos, max, min, abs, exp, hypot, atan2, PI } = Math
const el = (n, p, a = {}) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p?.append(e); return e }
const div = (c, p, h = '') => { const e = document.createElement('div'); e.className = c; e.innerHTML = h; p?.append(e); return e }
export const ENUMS = { Music: ['Disco', 'Slow'], Move: ['Jump', 'Spin', 'Split', 'Wave', 'Moonwalk', 'Robot'], Drink: ['HotChocolate', 'Tea', 'Lemonade'] }
const PAS = { dance: { pin: 'move', type: 'Move', a: 'Robot' }, drink: { pin: 'what', type: 'Drink', a: 'HotChocolate' } }
const dors = ms => new Promise(r => setTimeout(r, ms)), calme = matchMedia('(prefers-reduced-motion: reduce)').matches
let cle = 0; const pas = (f, a = PAS[f].a) => ({ id: ++cle, f, a })
export const ecris = m => {
  const dit = p => PAS[p.f] ? `${p.f}(${PAS[p.f].type}.${p.a});` : `${p.f}();`, l = b => m[b].map(p => '        ' + dit(p)).join('\n'), siens = m.siens.map(s => `fun ${s.nom}() {\n${s.corps.map(p => '    ' + dit(p)).join('\n')}\n}\n\n`).join('')
  return `import stage.{Music, Move, Drink, dance, drink}\n\n${siens}fun show(music: Music) {\n    if (music == Music.${m.test}) {\n${l('alors')}\n    } else {\n${l('sinon')}\n    }\n}\n\nshow(Music.${m.musique});`
}
const proche = (x, L) => L.find(o => o.toLowerCase() === x.toLowerCase()) || L.find(o => o[0].toLowerCase() === x[0]?.toLowerCase())
// le code vers les noeuds. Une faute rend { faute: [ligne, message] } ; un programme plus riche rend { libre: true }. Une fonction sans parametre
// que le lecteur ecrit, faite de pas, est un noeud a lui (siens) ; ou garde la ligne de chaque chose, pour montrer ou en est l'execution
export function lis(t, avant) {
  const L = t.split('\n'), DEF = /^fun (\w+)\(\) \{$/, noms = new Set(L.map(s => s.trim().match(DEF)?.[1]).filter(Boolean)), vieux = [...avant.alors, ...avant.sinon]
  const m = { musique: null, test: null, alors: [], sinon: [], siens: [], ou: { show: 0, si: 0, alors: [], sinon: [], siens: {} } }, E = (type, x, i) => ENUMS[type].includes(x) ? null : { faute: [i + 1, (proche(x, ENUMS[type]) ? phrase('didYouMean', { sentence: phrase('missing', { type, name: x }), name: proche(x, ENUMS[type]) }) : phrase('missing', { type, name: x }))] }
  let bloc = null, mien = null, dansShow = false
  for (let i = 0; i < L.length; i++) {
    const s = L[i].trim(); let x, f; if (!s || /^(import|\/\/)/.test(s)) continue
    if (/^fun show\(music: Music\) \{$/.test(s) && !dansShow && !mien && !m.ou.show) { dansShow = true; m.ou.show = i + 1 }
    else if (s === '}') { if (mien) mien = null; else if (bloc) bloc = null; else if (dansShow) dansShow = false; else return { libre: true } }
    else if ((x = s.match(DEF)) && !dansShow && !mien) { if (PAS[x[1]] || x[1] === 'show' || m.siens.some(o => o.nom === x[1])) return { libre: true }; m.siens.push(mien = { nom: x[1], corps: [] }); m.ou.siens[x[1]] = [] }
    else if ((x = s.match(/^if \(music == Music\.(\w+)\) \{$/)) && dansShow && !m.ou.si) { if ((f = E('Music', x[1], i))) return f; bloc = 'alors'; m.test = x[1]; m.ou.si = i + 1 } else if (/^\} else \{$/.test(s) && bloc === 'alors') bloc = 'sinon'
    else if ((x = s.match(/^show\((?:music: )?Music\.(\w+)\);?$/)) && !dansShow && !mien && m.musique === null) { if ((f = E('Music', x[1], i))) return f; m.musique = x[1] }
    else if ((x = s.match(/^(dance|drink)\((?:\w+: )?(\w+)\.(\w+)\);?$/)) && (bloc || mien)) {
      const d = PAS[x[1]]; if (x[2] !== d.type) return { libre: true }; if ((f = E(d.type, x[3], i))) return f
      if (mien) { mien.corps.push({ f: x[1], a: x[3] }); m.ou.siens[mien.nom].push(i + 1); continue }
      m[bloc].push(garde(x[1], x[3])); m.ou[bloc].push(i + 1)
    } else if ((x = s.match(/^(\w+)\(\);?$/)) && bloc && noms.has(x[1])) { m[bloc].push(garde(x[1], null)); m.ou[bloc].push(i + 1) }
    else return { libre: true }
  }
  return m.musique === null || m.test === null ? { libre: true } : m
  function garde(f, a) { const k = vieux.findIndex(p => p.f === f); return k < 0 ? pas(f, a) : { ...vieux.splice(k, 1)[0], a } }
}
export function tadpole(toile, { change, joue, ligne, musique = () => {} }) {
  const cadre = div('cadre', toile), plan = div('plan', cadre); let Z = 1
  const fils = el('svg', plan, { class: 'fils', 'aria-hidden': 'true' }), gFils = el('g', fils), provisoire = el('path', fils, { class: 'fil provisoire' }), gTetards = el('g', fils), plus = {}, COMBLE = 10
  let vu = false, m = { musique: 'Disco', test: 'Disco', alors: [pas('dance', 'Spin'), pas('dance', 'Split')], sinon: [pas('dance', 'Wave'), pas('drink')], siens: [] }, noeuds = new Map(), place = {}, W = 0, H = 0, bas = false, course = 0, chemins = {}
  const note = () => { m.ou = lis(ecris(m), { alors: [], sinon: [] }).ou }, sien = f => m.siens.find(s => s.nom === f); note()
  const pose = (id, x, y) => { place[id] = [x, y]; noeuds.get(id).style.transform = `translate(${x}px,${y}px)` }
  // ---------- les noeuds
  function monte() {
    const vus = new Set(['entree', 'si', ...m.alors.map(p => p.id), ...m.sinon.map(p => p.id)]); for (const [id, n] of noeuds) if (!vus.has(id)) { n.remove(); noeuds.delete(id); delete place[id] }
    const fais = (id, c, h) => { let n = noeuds.get(id); if (!n) { n = div('noeud ' + c, plan, h); n.dataset.id = id; noeuds.set(id, n) } return n }
    const choix = (n, sel, type, lis_, ecrit) => { const b = n.querySelector(sel); b.textContent = lis_(); b.onclick = () => menu(b.getBoundingClientRect(), ENUMS[type], lis_(), { titre: type, choisir: v => { ecrit(v); maj() }, survole: type === 'Music' ? null : v => { arrete(); joue(type === 'Move' ? 'dance' : 'drink', v) } }) }
    const e = fais('entree', 'n-entree', '<b>show</b><label><span>music</span><button type="button" class="choix"></button></label><i class="broche-s" data-de="entree"></i>'); choix(e, '.choix', 'Music', () => m.musique, v => { m.musique = v })
    const c = fais('si', 'n-si', '<i class="broche-e"></i><b>if</b><label><span>music ==</span><button type="button" class="choix"></button></label><p>true<i class="broche-s" data-de="alors"></i></p><p>false<i class="broche-s" data-de="sinon"></i></p>'); choix(c, '.choix', 'Music', () => m.test, v => { m.test = v })
    for (const b of ['alors', 'sinon']) for (const p of m[b]) {
      const d = PAS[p.f]; if (!d) { const n = fais(p.id, 'n-pas n-sien', `<i class="broche-e"></i><b>${p.f}</b><p></p><button type="button" class="ote" aria-label="${phrase('remove', { name: p.f })}">×</button><i class="broche-s" data-de="${p.id}"></i>`); n.querySelector('p').textContent = sien(p.f).corps.map(o => o.a).join(', '); n.querySelector('.ote').onclick = () => ote(p.id); continue }
      const n = fais(p.id, 'n-pas', `<i class="broche-e"></i><b>${p.f}</b><label><span>${d.pin}</span><button type="button" class="choix"></button></label><button type="button" class="ote" aria-label="${phrase('remove', { name: p.f })}">×</button><i class="broche-s" data-de="${p.id}"></i>`), vif = () => [...m.alors, ...m.sinon].find(q => q.id === p.id) || p
      n.dataset.f = p.f; choix(n, '.choix', d.type, () => vif().a, v => { vif().a = v }); n.querySelector('.ote').onclick = () => ote(p.id)
    }
  }
  const ote = id => { for (const q of ['alors', 'sinon']) m[q] = m[q].filter(x => x.id !== id); maj() }
  for (const b of ['alors', 'sinon']) { const x = plus[b] = document.createElement('button'); x.type = 'button'; x.className = 'plus'; x.textContent = '+'; x.setAttribute('aria-label', phrase('addStep')); x.onclick = () => propose(dernier(b), x.getBoundingClientRect()); plan.append(x) }
  const dernier = b => m[b].length ? String(m[b][m[b].length - 1].id) : b, porteurDe = q => q === 'alors' || q === 'sinon' ? 'si' : +q
  const actif = () => m.musique === m.test ? 'alors' : 'sinon'
  // ---------- ou ils se posent : de gauche a droite, ou de haut en bas sur un telephone
  function range() {
    const R = toile.clientWidth; bas = R < 560; toile.classList.toggle('bas', bas); const k = max(1, m.alors.length, m.sinon.length)
    if (bas) { Z = 1; W = R; const c = (W - 14) / 2; pose('entree', 0, 0); pose('si', W - noeuds.get('si').offsetWidth, 102); for (const [b, X] of [['alors', 0], ['sinon', c + 14]]) m[b].forEach((p, i) => { noeuds.get(p.id).style.width = c + 'px'; pose(p.id, X, 254 + i * 104) }); H = 254 + k * 104 + 74 }
    else { const l = 142, lp = 156, g = 28, tout = l * 2 + k * lp + (k + 1) * g + 52; W = max(tout, R / max(LISIBLE, min(1, R / tout))); H = 372; const g1 = min(60, (W - 52 - l * 2 - k * lp) / (k + 1)); for (const [b, Y] of [['alors', 14], ['sinon', 196]]) m[b].forEach((p, i) => { noeuds.get(p.id).style.width = lp + 'px'; pose(p.id, l * 2 + g1 * 2 + i * (lp + g1), Y) }); pose('entree', 0, 104); pose('si', l + g1, 84) }
    plan.style.width = W + 'px'; plan.style.height = H + 'px'; toile.style.height = (bas ? H : HAUT) + 'px'; fils.setAttribute('viewBox', `0 0 ${W} ${H}`)
    if (bas) { Object.assign(V, { x: 0, y: 0, k: 1 }); Object.assign(but, V); colle() } else if (!prise) { const k = max(LISIBLE, min(1, R / W)); va(W * k > R + 1 ? but.x : (R - W * k) / 2, (HAUT - H * k) / 2, k, !vu) } else va(but.x, but.y, but.k, !vu)
    trace()
  }
  // ---------- la vue : on tire le fond pour la deplacer ; pour l'agrandir, les boutons, deux doigts, ou Ctrl et la molette. Elle suit le tetard tant qu'on n'y touche pas
  const LISIBLE = .82, HAUT = 398, V = { x: 0, y: 0, k: 1 }, but = { x: 0, y: 0, k: 1 }; let prise = false, bouge = false
  const colle = () => { Z = V.k; plan.style.transform = `translate(${V.x.toFixed(2)}px,${V.y.toFixed(2)}px) scale(${V.k.toFixed(4)})`; for (const [n, v] of [['x', V.x.toFixed(1) + 'px'], ['y', V.y.toFixed(1) + 'px'], ['k', V.k.toFixed(4)]]) cadre.style.setProperty('--v' + n, v); cadre.classList.toggle('suite-g', !bas && V.x < -14); cadre.classList.toggle('suite-d', !bas && V.x + W * V.k > toile.clientWidth + 14) }     // un bord qui s'efface : il y a une suite de ce cote
  const pasVue = () => { let reste = 0; for (const n of ['x', 'y', 'k']) { V[n] += (but[n] - V[n]) * .2; reste = max(reste, abs(but[n] - V[n]) * (n === 'k' ? 400 : 1)) } if (reste < .4) { Object.assign(V, but); bouge = false } colle(); if (bouge) requestAnimationFrame(pasVue) }
  function va(x, y, k, net) {                                                    // jamais assez loin pour perdre le programme de vue
    const R = toile.clientWidth, m = 110; k = max(.4, min(1.6, k)); const l = R - W * k, h = HAUT - H * k; but.k = k; but.x = max(min(0, l) - m, min(max(0, l) + m, x)); but.y = max(min(0, h) - m, min(max(0, h) + m, y))
    if (net || calme) { Object.assign(V, but); colle() } else if (!bouge) { bouge = true; requestAnimationFrame(pasVue) }
  }
  const zoome = (f, cx = toile.clientWidth / 2, cy = HAUT / 2, net) => { fermeMenu(); prise = true; const k = max(.4, min(1.6, but.k * f)), r = k / but.k; va(cx - (cx - but.x) * r, cy - (cy - but.y) * r, k, net) }
  const toutVoir = () => { fermeMenu(); prise = false; const R = toile.clientWidth, k = min(1, R / W); va((R - W * k) / 2, (HAUT - H * k) / 2, k) }
  const montre = id => { const n = noeuds.get(id); if (bas || !n) return; const [x] = place[id], R = toile.clientWidth, a = x * but.k + but.x, b = a + n.offsetWidth * but.k, m = 64; if (a < m) va(but.x + m - a, but.y, but.k); else if (b > R - m) va(but.x + R - m - b, but.y, but.k) }
  const vue = div('vue', toile); for (const [nom, signe, f] of [['zoomOut', '−', () => zoome(.8)], ['zoomIn', '+', () => zoome(1.25)], ['seeAll', '', toutVoir]]) { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('aria-label', phrase(nom)); b.title = phrase(nom); b.innerHTML = signe || '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M2 6V2h4M10 2h4v4M14 10v4h-4M6 14H2v-4"/></svg>'; b.onclick = f; vue.append(b) }
  toile.tabIndex = 0; toile.setAttribute('role', 'group'); toile.setAttribute('aria-label', phrase('nodes'))
  toile.addEventListener('keydown', e => { if (bas || e.target !== toile || e.ctrlKey || e.metaKey || e.altKey) return; const d = { ArrowLeft: [60, 0], ArrowRight: [-60, 0], ArrowUp: [0, 60], ArrowDown: [0, -60] }[e.key]; if (d) { prise = true; va(but.x + d[0], but.y + d[1], but.k) } else if (e.key === '+' || e.key === '=') zoome(1.25); else if (e.key === '-') zoome(.8); else if (e.key === '0') toutVoir(); else return; e.preventDefault() })
  toile.addEventListener('wheel', e => { if (bas) return; const r = toile.getBoundingClientRect(), u = e.deltaMode ? 16 : 1; if (e.ctrlKey || e.metaKey) { e.preventDefault(); zoome(exp(-max(-60, min(60, e.deltaY * u)) * .006), e.clientX - r.left, e.clientY - r.top, true) } else if (abs(e.deltaX) > abs(e.deltaY) * 1.3 && W * but.k > r.width + 2) { e.preventDefault(); fermeMenu(); prise = true; va(but.x - e.deltaX * u, but.y, but.k, true) } }, { passive: false })
  toile.addEventListener('blur', () => toile.classList.remove('souris')); const doigts = new Map()
  function tireFond(ev) {                                                        // un doigt ou la souris deplace, deux doigts agrandissent
    ev.preventDefault(); toile.classList.add('souris'); toile.focus({ preventScroll: true }); fermeMenu(); doigts.set(ev.pointerId, [ev.clientX, ev.clientY]); if (doigts.size > 1) return; toile.classList.add('tenue')
    const r = toile.getBoundingClientRect(), suit = e => { const p = doigts.get(e.pointerId); if (!p) return; const q = [e.clientX, e.clientY], autre = [...doigts].find(([i]) => i !== e.pointerId)?.[1]; if (hypot(q[0] - ev.clientX, q[1] - ev.clientY) > 3) prise = true
      if (autre) { const d0 = hypot(p[0] - autre[0], p[1] - autre[1]) || 1, d1 = hypot(q[0] - autre[0], q[1] - autre[1]); zoome(d1 / d0, (q[0] + autre[0]) / 2 - r.left, (q[1] + autre[1]) / 2 - r.top, true) } else va(but.x + q[0] - p[0], but.y + q[1] - p[1], but.k, true); doigts.set(e.pointerId, q) }
    const lache = e => { doigts.delete(e.pointerId); if (doigts.size) return; toile.classList.remove('tenue'); removeEventListener('pointermove', suit); removeEventListener('pointerup', lache); removeEventListener('pointercancel', lache) }; addEventListener('pointermove', suit); addEventListener('pointerup', lache); addEventListener('pointercancel', lache)
  }
  const bout = (id, q) => { const n = noeuds.get(id) || noeuds.get(+id), p = q ? n.querySelector(`.broche-s[data-de="${q}"]`) : n.querySelector('.broche-e'), a = p.getBoundingClientRect(), r = plan.getBoundingClientRect(); return [(a.left - r.left + a.width / 2) / Z, (a.top - r.top + a.height / 2) / Z] }
  const courbe = ([a, b], [c, d]) => { if (bas) { const k = max(26, Math.abs(d - b) * .5); return `M${a},${b}C${a},${b + k} ${c},${d - k} ${c},${d}` } const k = max(30, Math.abs(c - a) * .5); return `M${a},${b}C${a + k},${b} ${c - k},${d} ${c},${d}` }
  function trace() {
    gFils.replaceChildren(); chemins = {}; const lie = (de, q, a) => { const p = el('path', gFils, { class: 'fil', d: courbe(bout(de, q), bout(a)) }); chemins[q + '>' + a] = p; return p }
    lie('entree', 'entree', 'si'); for (const b of ['alors', 'sinon']) { let de = 'si', q = b; for (const p of m[b]) { const f = lie(de, q, p.id); if (b !== actif()) f.classList.add('dort'); de = p.id; q = String(p.id) }
      const x = plus[b], [px, py] = bout(de, q), fin = bas ? [px, py + 30] : [px + 36, py]; x.hidden = m[b].length >= COMBLE; x.style.transform = `translate(${fin[0]}px,${fin[1]}px)`; if (!x.hidden) el('path', gFils, { class: 'fil amorce' + (b !== actif() ? ' dort' : ''), d: `M${px},${py}L${bas ? px : px + 24},${bas ? py + 18 : py}` }); x.classList.toggle('dort', b !== actif()) }
    for (const b of ['alors', 'sinon']) for (const p of m[b]) noeuds.get(p.id).classList.toggle('dort', b !== actif())
  }
  // ---------- chaque geste reecrit le code
  let minuteur; const arrete = () => { course++; clearTimeout(minuteur); joue(null); ligne(0); tet.but = null; for (const n of noeuds.values()) n.classList.remove('actif') }
  function maj(attente = 260) { note(); monte(); range(); change(ecris(m)); clearTimeout(minuteur); minuteur = setTimeout(lance, attente) }
  function insere(p, q) { if (q === 'alors' || q === 'sinon') m[q].unshift(p); else for (const b of ['alors', 'sinon']) { const i = m[b].findIndex(x => String(x.id) === q); if (i >= 0) { m[b].splice(i + 1, 0, p); break } } }
  function propose(q, r) {                                                       // le menu des noeuds, au bout du fil q : le fil reste tire jusqu'a lui
    const n = porteurDe(q), a = bout(n, q), pr = plan.getBoundingClientRect(), c = [(r.left - pr.left) / Z, ((r.top + r.bottom) / 2 - pr.top) / Z]; toile.classList.add('choisit')
    palette(r, Object.entries(PAS).map(([nom, d]) => ({ nom, broche: d.pin, valeurs: ENUMS[d.type] })).concat(m.siens.map(s => ({ nom: s.nom, broche: '', valeurs: [s.corps.map(o => o.a).join(', ') || s.nom] }))), {
      titre: phrase('addStep'), cherche: phrase('findNode'), survole: (f, v) => { arrete(); PAS[f] ? joue(f, v) : joueSien(f, course, false) }, ferme: fini => { provisoire.removeAttribute('d'); toile.classList.remove('choisit'); if (!fini) arrete() },
      choisir: (f, v) => { const p = pas(f, PAS[f] ? v : null); insere(p, q); maj(); noeuds.get(p.id)?.classList.add('neuf'); montre(p.id) },
    }); provisoire.setAttribute('d', courbe(a, c))
  }
  function apres(id, q) {                                                       // poser le noeud id juste apres la sortie q
    let p; for (const b of ['alors', 'sinon']) { const i = m[b].findIndex(x => x.id === id); if (i >= 0) p = m[b].splice(i, 1)[0] } if (!p) return; insere(p, q)
  }
  toile.addEventListener('pointerdown', ev => {
    const s = ev.target.closest('.broche-s'), n = ev.target.closest('.noeud'); if (ev.target.closest('button,input') || ev.button > 1) return; if (!n) { if (!bas) tireFond(ev); return } ev.preventDefault(); const r = plan.getBoundingClientRect()
    if (s && s.dataset.de !== 'entree') { const q = s.dataset.de, a = bout(n.dataset.id, q); let vise = null; fermeMenu(); const bouge = e => { const p = [(e.clientX - r.left) / Z, (e.clientY - r.top) / Z]; provisoire.setAttribute('d', courbe(a, p)); const c = document.elementFromPoint(e.clientX, e.clientY)?.closest('.n-pas'); if (vise !== c) { vise?.classList.remove('vise'); vise = c && c.dataset.id !== q ? c : null; vise?.classList.add('vise') } }; const fin = e => { removeEventListener('pointermove', bouge); removeEventListener('pointerup', fin); removeEventListener('pointercancel', fin); provisoire.removeAttribute('d'); toile.classList.remove('tire'); if (vise) { vise.classList.remove('vise'); apres(+vise.dataset.id, q); maj() } else if (e.type === 'pointerup' && [...m.alors, ...m.sinon].length < COMBLE * 2) { const c = hypot(e.clientX - ev.clientX, e.clientY - ev.clientY) < 6 ? s.getBoundingClientRect() : { left: e.clientX, right: e.clientX, top: e.clientY, bottom: e.clientY }; propose(q, c) } }; toile.classList.add('tire'); addEventListener('pointermove', bouge); addEventListener('pointerup', fin); addEventListener('pointercancel', fin) }
    else { const id = isNaN(+n.dataset.id) ? n.dataset.id : +n.dataset.id, [x, y] = place[id], dx = ev.clientX, dy = ev.clientY; n.classList.add('tenu'); const bouge = e => { const m = bas ? 0 : 90; pose(id, max(-m, min(W + m - n.offsetWidth, x + (e.clientX - dx) / Z)), max(-m, min(H + m - n.offsetHeight, y + (e.clientY - dy) / Z))); trace() }; addEventListener('pointermove', bouge); addEventListener('pointerup', () => { removeEventListener('pointermove', bouge); n.classList.remove('tenu') }, { once: true }) }
  })
  // ---------- le tetard : c'est lui qui porte l'execution, de noeud en noeud
  const tet = { x: 40, y: 330, a: 0, t: 0, but: null }, queue = el('path', gTetards, { fill: '#6FAE33' }), tete = el('g', gTetards); el('ellipse', tete, { rx: 13, ry: 10.5, fill: '#86C440' }); el('circle', tete, { cx: 4, cy: -7, r: 5.6, fill: '#FFD25A' }); el('rect', tete, { x: 3.4, y: -9.4, width: 5, height: 5, rx: 1, fill: '#173D2B' })
  const trainee = []
  function nage(dt) {
    tet.t += dt; if (!tet.but) { const t = tet.t * .5, X = W * .5 + W * .42 * sin(t * .8 + 2.4), Y = H - 26 + 13 * sin(t * 2.1), v = min(1, dt * 1.7); tet.x += (X - tet.x) * v; tet.y += (Y - tet.y) * v }
    trainee.unshift([tet.x, tet.y]); if (trainee.length > 40) trainee.pop(); const p = trainee[min(6, trainee.length - 1)], d = hypot(tet.x - p[0], tet.y - p[1]); if (d > 1.2) { let w = atan2(tet.y - p[1], tet.x - p[0]) - tet.a; w = ((w + PI) % (2 * PI) + 2 * PI) % (2 * PI) - PI; tet.a += w * min(1, dt * 12) }
    const Q = [], c = cos(tet.a), s = sin(tet.a), g = c < 0 ? -1 : 1; for (let i = 0; i < 7; i++) { const o = sin(tet.t * 15 - i * .95) * i * 1.15, l = -6 - i * 5.4; Q.push([tet.x + c * l - s * o, tet.y + s * l + c * o]) } queue.setAttribute('d', lisse(Q, [13, 11, 9, 7, 5.5, 4, 2.5], 4)); tete.setAttribute('transform', `translate(${tet.x.toFixed(1)} ${tet.y.toFixed(1)}) rotate(${(tet.a * 180 / PI).toFixed(1)}) scale(1 ${g})`)
  }
  async function suis(ch, moi) { const p = chemins[ch]; if (!p) return; const L = p.getTotalLength(), d0 = p.getPointAtLength(0); tet.but = ch; const dep = [tet.x, tet.y], app = hypot(d0.x - dep[0], d0.y - dep[1]); for (const [n, f] of [[app, u => [dep[0] + (d0.x - dep[0]) * u, dep[1] + (d0.y - dep[1]) * u]], [L, u => { const q = p.getPointAtLength(L * u); return [q.x, q.y] }]]) { if (n < 2) continue; const T = n / 330 * 1000; let t0 = 0; await new Promise(r => { const f1 = t => { t0 ||= t; if (moi !== course) return r(); const u = min(1, (t - t0) / T); [tet.x, tet.y] = f(u); u < 1 ? requestAnimationFrame(f1) : r() }; requestAnimationFrame(f1) }) } }
  async function joueSien(f, moi, suit = true) { if (suit) await dors(260); for (const [i, o] of sien(f).corps.entries()) { if (moi !== course) return; if (suit) ligne(m.ou.siens[f][i]); await joue(o.f, o.a) } }      // une fonction du lecteur : ses pas, l'un apres l'autre, sur ses propres lignes
  async function lance() {
    const moi = ++course; joue(null); for (const n of noeuds.values()) n.classList.remove('actif'); const b = actif(), ou = m.ou; musique(m.musique); const vif = async (id, n, f) => { const x = noeuds.get(id); x?.classList.add('actif'); ligne(n); if (!prise) montre(id); await f; x?.classList.remove('actif') }
    if (calme) { for (const [i, p] of m[b].entries()) await vif(p.id, ou[b][i], dors(300)); ligne(0); return }
    await vif('entree', ou.show, dors(240)); if (moi !== course) return; await suis('entree>si', moi); if (moi !== course) return; await vif('si', ou.si, dors(260)); let q = b
    for (const [i, p] of [...m[b]].entries()) { if (moi !== course) return; await suis(q + '>' + p.id, moi); if (moi !== course) return; await vif(p.id, ou[b][i], PAS[p.f] ? joue(p.f, p.a) : joueSien(p.f, moi)); q = String(p.id) }
    if (moi === course) { ligne(0); tet.but = null }
  }
  let avant = 0, tourne = false, deja = false; const boucle = q => { if (!vu) { tourne = false; return } nage(min(.034, (q - avant) / 1000 || .016)); avant = q; requestAnimationFrame(boucle) }
  monte(); range(); nage(.016)
  new IntersectionObserver(e => { const x = e[e.length - 1]; vu = x.isIntersecting; if (vu && !tourne && !calme) { tourne = true; requestAnimationFrame(q => { avant = q; boucle(q) }) } if (x.intersectionRatio > .6 && !deja) { deja = true; setTimeout(lance, 500) } }, { threshold: [0, .6] }).observe(toile)
  /** Une fonction de plus et son appel, dans la branche qui joue : un noeud neuf. La meme encore : elle s'en va, avec ses appels. */
  function mien(nom, corps) {
    fermeMenu(); if (sien(nom)) { m.siens = m.siens.filter(s => s.nom !== nom); for (const q of ['alors', 'sinon']) m[q] = m[q].filter(p => p.f !== nom); return maj() }
    m.siens.push({ nom, corps }); const p = pas(nom, null); m[actif()].push(p); maj(1700); noeuds.get(p.id).classList.add('neuf'); montre(p.id)
  }
  return { code: () => ecris(m), a: nom => !!sien(nom), mien, range, lance, arrete: () => arrete(), libre(v) { toile.classList.toggle('libre', v) }, recoit(t) { const x = lis(t, m); if (x.faute || x.libre) return x; m = x; monte(); range(); clearTimeout(minuteur); minuteur = setTimeout(lance, 800); return null } }
}
