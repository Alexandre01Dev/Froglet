// Tadpole en petit : le meme programme en code et en noeuds. Chaque geste sur un noeud reecrit le code, chaque ligne de code redessine les noeuds.
import { lisse } from './marche.js?v=14'
const NS = 'http://www.w3.org/2000/svg', { sin, cos, max, min, hypot, atan2, PI } = Math
const el = (n, p, a = {}) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p?.append(e); return e }
const div = (c, p, h = '') => { const e = document.createElement('div'); e.className = c; e.innerHTML = h; p?.append(e); return e }
const PAS = { jump: { pin: 'times', type: 'Int', a: 3 }, turn: { pin: null, a: null }, croak: { pin: 'what', type: 'String', a: 'Coâ !' }, drink: { pin: 'what', type: 'String', a: 'hot chocolate' } }
const dors = ms => new Promise(r => setTimeout(r, ms)), calme = matchMedia('(prefers-reduced-motion: reduce)').matches
let cle = 0; const pas = (f, a = PAS[f].a) => ({ id: ++cle, f, a })
export const ecris = m => {
  const l = b => m[b].map(p => `        ${p.f}(${p.a === null ? '' : PAS[p.f].type === 'Int' ? p.a : JSON.stringify(p.a)});`).join('\n')
  return `import pond.{jump, turn, croak, drink}\n\nfun morning(cold: Bool) {\n    if (cold) {\n${l('alors')}\n    } else {\n${l('sinon')}\n    }\n}\n\nmorning(cold: ${m.froid});`
}
export function lis(t, avant) {                                                  // le code vers les noeuds ; une faute rend { faute: [ligne, message] }
  const m = { froid: null, alors: [], sinon: [] }; let bloc = null; const vieux = [...avant.alors, ...avant.sinon], L = t.split('\n')
  for (let i = 0; i < L.length; i++) {
    const s = L[i].trim(); let x; if (!s || /^(import|\/\/)/.test(s) || /^fun morning\(cold: Bool\) \{$/.test(s) || s === '}') { if (s === '}' && bloc) bloc = null; continue }
    if (/^if \(cold\) \{$/.test(s)) bloc = 'alors'; else if (/^\} else \{$/.test(s)) bloc = 'sinon'; else if ((x = s.match(/^morning\((?:cold: )?(true|false)\);$/))) m.froid = x[1] === 'true'
    else if ((x = s.match(/^(\w+)\((.*)\);$/))) {
      const [, f, a] = x, d = PAS[f]; if (!d) return { faute: [i + 1, `${f} n’existe pas`] }; if (!bloc) return { faute: [i + 1, 'à placer dans le if ou dans le else'] }
      let v = null; if (d.type === 'Int') { if (!/^\d+$/.test(a.replace(/^times: /, ''))) return { faute: [i + 1, `${f} attend un nombre entier`] }; v = +a.replace(/^times: /, '') } else if (d.type) { const q = a.replace(/^what: /, '').match(/^"([^"]*)"$/); if (!q) return { faute: [i + 1, `${f} attend un texte entre guillemets`] }; v = q[1] } else if (a) return { faute: [i + 1, `${f} n’attend rien`] }
      const k = vieux.findIndex(p => p.f === f); m[bloc].push(k < 0 ? pas(f, v) : { ...vieux.splice(k, 1)[0], a: v })
    } else return { faute: [i + 1, /;$/.test(s) || /[{}]$/.test(s) ? 'je ne comprends pas cette ligne' : 'il manque un point-virgule'] }
  }
  return m.froid === null ? { faute: [L.length, 'il faut appeler morning'] } : m
}
export function tadpole(toile, { change, joue, ligne }) {
  const plan = div('plan', toile); let Z = 1
  const fils = el('svg', plan, { class: 'fils', 'aria-hidden': 'true' }), gFils = el('g', fils), provisoire = el('path', fils, { class: 'fil provisoire' }), gTetards = el('g', fils)
  let m = { froid: true, alors: [pas('drink'), pas('croak')], sinon: [pas('jump'), pas('turn')] }, noeuds = new Map(), place = {}, W = 0, H = 0, bas = false, course = 0, chemins = {}
  const pose = (id, x, y) => { place[id] = [x, y]; noeuds.get(id).style.transform = `translate(${x}px,${y}px)` }
  // ---------- les noeuds
  function monte() {
    const vus = new Set(['entree', 'si', ...m.alors.map(p => p.id), ...m.sinon.map(p => p.id)]); for (const [id, n] of noeuds) if (!vus.has(id)) { n.remove(); noeuds.delete(id); delete place[id] }
    const fais = (id, c, h) => { let n = noeuds.get(id); if (!n) { n = div('noeud ' + c, plan, h); n.dataset.id = id; noeuds.set(id, n) } return n }
    const e = fais('entree', 'n-entree', '<b>morning</b><label><span>cold</span><button type="button" class="bascule" aria-label="cold"></button></label><i class="broche-s" data-de="entree"></i>'); const bt = e.querySelector('.bascule'); bt.textContent = m.froid; bt.classList.toggle('oui', m.froid); bt.onclick = () => { m.froid = !m.froid; maj() }
    fais('si', 'n-si', '<i class="broche-e"></i><b>if</b><label><span>cold</span></label><p>true<i class="broche-s" data-de="alors"></i></p><p>false<i class="broche-s" data-de="sinon"></i></p>')
    for (const b of ['alors', 'sinon']) for (const p of m[b]) {
      const d = PAS[p.f], n = fais(p.id, 'n-pas', `<i class="broche-e"></i><b>${p.f}</b>${d.pin ? `<label><span>${d.pin}</span>${d.type === 'Int' ? '<span class="nombre"><button type="button" aria-label="moins">−</button><input inputmode="numeric" size="2"><button type="button" aria-label="plus">+</button></span>' : '<input class="mots" spellcheck="false">'}</label>` : ''}<button type="button" class="ote" aria-label="Enlever ${p.f}">×</button><i class="broche-s" data-de="${p.id}"></i>`)
      const vif = () => [...m.alors, ...m.sinon].find(q => q.id === p.id), i = n.querySelector('input'); if (i) { if (document.activeElement !== i) i.value = p.a; i.oninput = () => { const v = vif(); if (d.type === 'Int') { const k = +i.value.replace(/\D/g, ''); v.a = min(40, k) } else v.a = i.value.replace(/["\\]/g, ''); maj(700) }; const [mo, pl] = n.querySelectorAll('.nombre button'); if (mo) { mo.onclick = () => { const v = vif(); v.a = max(0, v.a - 1); i.value = v.a; maj() }; pl.onclick = () => { const v = vif(); v.a = min(40, v.a + 1); i.value = v.a; maj() } } }
      n.querySelector('.ote').onclick = () => { for (const q of ['alors', 'sinon']) m[q] = m[q].filter(x => x.id !== p.id); maj() }
    }
  }
  // ---------- ou ils se posent : de gauche a droite, ou de haut en bas sur un telephone
  function range() {
    const R = toile.clientWidth; bas = R < 560; toile.classList.toggle('bas', bas); const k = max(1, m.alors.length, m.sinon.length)
    if (bas) { Z = 1; W = R; const c = (W - 14) / 2; pose('entree', 0, 0); pose('si', W - noeuds.get('si').offsetWidth, 26); for (const [b, X] of [['alors', 0], ['sinon', c + 14]]) m[b].forEach((p, i) => { noeuds.get(p.id).style.width = c + 'px'; pose(p.id, X, 178 + i * 104) }); H = 178 + k * 104 + 54 }
    else { const l = 118, lp = 172, g = 30, tout = l * 2 + k * lp + (k + 1) * g; Z = min(1, R / tout); W = R / Z; H = 372; const g1 = min(60, (W - l * 2 - k * lp) / (k + 1)); for (const [b, Y] of [['alors', 14], ['sinon', 196]]) m[b].forEach((p, i) => { noeuds.get(p.id).style.width = lp + 'px'; pose(p.id, l * 2 + g1 * 2 + i * (lp + g1), Y) }); pose('entree', 0, 104); pose('si', l + g1, 84) }
    plan.style.cssText = `width:${W}px;height:${H}px;transform:scale(${Z})`
    toile.style.height = H * Z + 'px'; fils.setAttribute('viewBox', `0 0 ${W} ${H}`); trace()
  }
  const bout = (id, q) => { const n = noeuds.get(id), p = q ? n.querySelector(`.broche-s[data-de="${q}"]`) : n.querySelector('.broche-e'), a = p.getBoundingClientRect(), r = plan.getBoundingClientRect(); return [(a.left - r.left + a.width / 2) / Z, (a.top - r.top + a.height / 2) / Z] }
  const courbe = ([a, b], [c, d]) => { if (bas) { const k = max(26, Math.abs(d - b) * .5); return `M${a},${b}C${a},${b + k} ${c},${d - k} ${c},${d}` } const k = max(30, Math.abs(c - a) * .5); return `M${a},${b}C${a + k},${b} ${c - k},${d} ${c},${d}` }
  function trace() {
    gFils.replaceChildren(); chemins = {}; const lie = (de, q, a) => { const p = el('path', gFils, { class: 'fil', d: courbe(bout(de, q), bout(a)) }); chemins[q + '>' + a] = p; return p }
    lie('entree', 'entree', 'si'); for (const b of ['alors', 'sinon']) { let de = 'si', q = b; for (const p of m[b]) { const f = lie(de, q, p.id); if ((b === 'alors') !== m.froid) f.classList.add('dort'); de = p.id; q = String(p.id) } }
    for (const b of ['alors', 'sinon']) for (const p of m[b]) noeuds.get(p.id).classList.toggle('dort', (b === 'alors') !== m.froid)
  }
  // ---------- chaque geste reecrit le code
  let minuteur; function maj(attente = 260) { monte(); range(); change(ecris(m)); clearTimeout(minuteur); minuteur = setTimeout(lance, attente) }
  function apres(id, q) {                                                       // poser le noeud id juste apres la sortie q
    let p; for (const b of ['alors', 'sinon']) { const i = m[b].findIndex(x => x.id === id); if (i >= 0) p = m[b].splice(i, 1)[0] } if (!p) return
    if (q === 'alors' || q === 'sinon') m[q].unshift(p); else for (const b of ['alors', 'sinon']) { const i = m[b].findIndex(x => String(x.id) === q); if (i >= 0) { m[b].splice(i + 1, 0, p); break } }
  }
  toile.addEventListener('pointerdown', ev => {
    const s = ev.target.closest('.broche-s'), n = ev.target.closest('.noeud'); if (ev.target.closest('button,input') || !n) return; ev.preventDefault(); const r = plan.getBoundingClientRect()
    if (s && s.dataset.de !== 'entree') { const q = s.dataset.de, a = bout(n.dataset.id, q); let vise = null; const bouge = e => { const p = [(e.clientX - r.left) / Z, (e.clientY - r.top) / Z]; provisoire.setAttribute('d', courbe(a, p)); const c = document.elementFromPoint(e.clientX, e.clientY)?.closest('.n-pas'); if (vise !== c) { vise?.classList.remove('vise'); vise = c && c.dataset.id !== q ? c : null; vise?.classList.add('vise') } }; const fin = () => { removeEventListener('pointermove', bouge); provisoire.removeAttribute('d'); if (vise) { vise.classList.remove('vise'); apres(+vise.dataset.id, q); maj() } }; addEventListener('pointermove', bouge); addEventListener('pointerup', fin, { once: true }) }
    else { const id = isNaN(+n.dataset.id) ? n.dataset.id : +n.dataset.id, [x, y] = place[id], dx = ev.clientX, dy = ev.clientY; n.classList.add('tenu'); const bouge = e => { pose(id, max(0, min(W - n.offsetWidth, x + (e.clientX - dx) / Z)), max(0, min(H - n.offsetHeight, y + (e.clientY - dy) / Z))); trace() }; addEventListener('pointermove', bouge); addEventListener('pointerup', () => { removeEventListener('pointermove', bouge); n.classList.remove('tenu') }, { once: true }) }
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
  async function lance() {
    const moi = ++course; joue(null); for (const n of noeuds.values()) n.classList.remove('actif'); const b = m.froid ? 'alors' : 'sinon', debut = m.froid ? 5 : 7 + m.alors.length, vif = async (id, n, f) => { const x = noeuds.get(id); x?.classList.add('actif'); ligne(n); await f; x?.classList.remove('actif') }
    if (calme) { for (const [i, p] of m[b].entries()) await vif(p.id, debut + i, dors(300)); ligne(0); return }
    await vif('entree', 3, dors(240)); if (moi !== course) return; await suis('entree>si', moi); if (moi !== course) return; await vif('si', 4, dors(260)); let q = b
    for (const [i, p] of [...m[b]].entries()) { if (moi !== course) return; await suis(q + '>' + p.id, moi); if (moi !== course) return; await vif(p.id, debut + i, joue(p.f, p.a)); q = String(p.id) }
    if (moi === course) { ligne(0); tet.but = null }
  }
  let avant = 0, vu = false, tourne = false, deja = false; const boucle = q => { if (!vu) { tourne = false; return } nage(min(.034, (q - avant) / 1000 || .016)); avant = q; requestAnimationFrame(boucle) }
  monte(); range(); nage(.016)
  new IntersectionObserver(e => { const x = e[e.length - 1]; vu = x.isIntersecting; if (vu && !tourne && !calme) { tourne = true; requestAnimationFrame(q => { avant = q; boucle(q) }) } if (x.intersectionRatio > .6 && !deja) { deja = true; setTimeout(lance, 500) } }, { threshold: [0, .6] }).observe(toile)
  return { code: () => ecris(m), range, lance, ajoute(f) { m[m.froid ? 'alors' : 'sinon'].push(pas(f)); maj() }, recoit(t) { const x = lis(t, m); if (x.faute) return x.faute; m = x; monte(); range(); clearTimeout(minuteur); minuteur = setTimeout(lance, 800); return null } }
}
