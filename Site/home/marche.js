// La grenouille et sa roue. Rien n'est une suite d'images : la jambe d'appui porte le corps, les mains suivent la roue,
// l'effort vient de la hauteur dont le cote suivant doit se lever. Toutes les positions sont lissees : rien ne saute.
import { geometrie, polygone } from './forme.js'
const NS = 'http://www.w3.org/2000/svg', { sin: S, cos: C, PI, abs, max, min, exp, hypot, random: alea } = Math
const G = '#86C440', G2 = '#6FAE33', JAUNE = '#FFD25A', PUP = '#173D2B', EAU = '#138A7A'
const TETE = 'M84,300 C90,262 100,225 112,186 C123,142 140,123 176,121 L540,112 C574,111 583,132 560,152 C492,210 332,274 210,316 C188,324 150,330 118,322 C92,314 86,290 84,300 Z'
const ROND = 29.5, TROP = 60.5                // a partir de 30 cotes elle roule, et il joue avec ; au-dela de 60, il la perd (le nombre de cotes est mesure sur la forme : 29,99 pour 30)
const mel = (a, b, t) => a + (b - a) * t, doux = t => t * t * (3 - 2 * t), borne = (x, a, b) => max(a, min(b, x)), vers = (a, b, dt, k) => mel(a, b, 1 - exp(-dt * k))
const p1 = p => p[0].toFixed(1) + ',' + p[1].toFixed(1)
export function contour(P, w) {                      // le bord d'un trait dont la largeur change, bouts ronds
  const A = [], B = [], n = P.length
  for (let i = 0; i < n; i++) { const a = P[max(0, i - 1)], b = P[min(n - 1, i + 1)], l = hypot(b[0] - a[0], b[1] - a[1]) || 1, x = -(b[1] - a[1]) / l * w[i], y = (b[0] - a[0]) / l * w[i]; A.push([P[i][0] + x, P[i][1] + y]); B.push([P[i][0] - x, P[i][1] - y]) }
  const e = w[n - 1].toFixed(1), s = w[0].toFixed(1)
  return `M${A.map(p1).join('L')}A${e},${e} 0 0 0 ${p1(B[n - 1])}L${B.reverse().map(p1).join('L')}A${s},${s} 0 0 0 ${p1(A[0])}Z`
}
export function lisse(Q, W, pas = 9) {               // une courbe par des points, une largeur a chaque point
  const P = [], w = [], n = Q.length - 1, g = i => Q[max(0, min(n, i))]
  for (let i = 0; i < n; i++) for (let j = 0; j < pas + (i === n - 1); j++) {
    const t = j / pas, [a, b, c, d] = [g(i - 1), g(i), g(i + 1), g(i + 2)], f = k => .5 * (2 * b[k] + (c[k] - a[k]) * t + (2 * a[k] - 5 * b[k] + 4 * c[k] - d[k]) * t * t + (3 * b[k] - a[k] - 3 * c[k] + d[k]) * t * t * t)
    P.push([f(0), f(1)]); w.push(mel(W[i], W[i + 1], doux(t)) / 2)
  }
  return contour(P, w)
}
export function bras(a, b, h, W) {                   // un bras souple : un seul arrondi
  const dx = b[0] - a[0], dy = b[1] - a[1], c = [a[0] + dx * .5 + dy * h * 2, a[1] + dy * .5 - dx * h * 2], P = [], w = []
  for (let i = 0; i <= 14; i++) { const t = i / 14, u = 1 - t; P.push([u * u * a[0] + 2 * u * t * c[0] + t * t * b[0], u * u * a[1] + 2 * u * t * c[1] + t * t * b[1]]); w.push((t < .5 ? mel(W[0], W[1], doux(t * 2)) : mel(W[1], W[2], doux(t * 2 - 1))) / 2) }
  return contour(P, w)
}
export function genou(a, b, l) {                     // deux os egaux : ou va le genou, vers l'avant
  let dx = b[0] - a[0], dy = b[1] - a[1], d = hypot(dx, dy); if (d > 2 * l - 1) { const m = (2 * l - 1) / d; b = [a[0] + dx * m, a[1] + dy * m]; dx *= m; dy *= m; d = 2 * l - 1 }
  const h = Math.sqrt(max(0, l * l - d * d / 4)); return [[a[0] + dx / 2 + dy / d * h, a[1] + dy / 2 - dx / d * h], b]
}
export function scene(svg, { largeur = 5400, sol = 800, x = 3300, fondDecor = svg, eau = 1100, vide = 900, gauche = 400, quand = () => {}, teinte = [EAU, '#45B7A6'], seule = false } = {}) {
  const el = (n, p, a = {}) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p.append(e); return e }, met = (e, k, v) => e.setAttribute(k, v)
  const decor = el('g', fondDecor), tout = el('g', svg), grains = el('g', tout), fond = el('g', tout), roue = el('g', tout), devant = el('g', tout), signes = el('g', tout)
  const brasF = el('path', fond, { fill: G2 }), jambeF = el('path', fond, { fill: G2 }), corps = el('path', fond, { fill: G })
  const poly = el('path', roue, { fill: teinte[0], stroke: teinte[0], 'stroke-width': 30, 'stroke-linejoin': 'round' }), rayons = el('path', roue, { fill: 'none', stroke: teinte[1], 'stroke-width': 15, 'stroke-linecap': 'round' }), moyeu = el('circle', roue, { r: 34, fill: '#FBFCF9' })
  const porteur = el('g', roue), boite = el('foreignObject', porteur, { overflow: 'visible' }); let porte = null; met(porteur, 'display', 'none')   // un element de page, tel quel, a la place de la roue
  const tete = el('g', devant); el('path', tete, { d: TETE, fill: G }); const oeil = el('g', tete), iris = el('circle', oeil, { cx: 258, cy: 142, r: 62, fill: JAUNE }), pup = el('g', oeil); el('rect', pup, { x: -27, y: -27, width: 54, height: 54, rx: 8, fill: PUP }); el('circle', pup, { cx: 13, cy: -13, r: 8.5, fill: '#fff' })
  const ferme = el('g', tete, { opacity: 0 }); el('circle', ferme, { cx: 258, cy: 142, r: 61, fill: G }); const cil = el('path', ferme, { fill: 'none', stroke: PUP, 'stroke-width': 11, 'stroke-linecap': 'round' })
  const brasD = el('path', devant, { fill: G })
  if (seule) met(roue, 'display', 'none')
  const gorge = el('circle', fond, { r: 0, fill: '#A9DA6C' }), tasse = el('g', devant, { opacity: 0 }); tasse.innerHTML = '<path fill="#FF6F61" fill-rule="evenodd" d="M35,0A35,35 0 1 1 -35,0A35,35 0 1 1 35,0ZM18,0A18,18 0 1 0 -18,0A18,18 0 1 0 18,0Z"/><path fill="#FF6F61" d="M9,-49L125,-49L124,21C123,42 107,58 86,58L48,58C28,58 11,42 10,21Z"/><ellipse cx="67" cy="-49" rx="58" ry="15" fill="#E2574A"/><ellipse cx="67" cy="-48" rx="48" ry="10" fill="#6B3F2A"/><circle cx="52" cy="-52" r="9" fill="#FFF8EA"/><circle cx="78" cy="-50" r="8" fill="#FFF8EA"/><path d="M46,-82C34,-98 56,-106 44,-126M86,-82C74,-98 96,-106 84,-126" fill="none" stroke="#D6F3EA" stroke-width="9" stroke-linecap="round"/>'
  let TOUR, touffes = []; const plante = () => { if (seule) return; for (const c of touffes) c.remove(); TOUR = largeur + 900; touffes = Array.from({ length: Math.round(TOUR / 420) }, (_, i) => { const k = i % 3, c = el('path', decor, { d: k === 0 ? 'M0,0C-6,-34 -20,-52 -34,-60C-20,-34 -14,-16 -12,0ZM8,0C6,-46 16,-74 34,-92C32,-54 26,-24 24,0ZM30,0C34,-26 46,-40 62,-46C52,-28 46,-12 44,0Z' : k === 1 ? 'M0,0C0,-20 16,-30 36,-30C58,-30 72,-18 72,0Z' : 'M0,0C-4,-22 -14,-34 -26,-40C-16,-24 -12,-10 -10,0ZM10,0C10,-30 18,-48 32,-58C32,-34 28,-14 26,0Z', fill: k === 1 ? '#DDE6D5' : '#BFDCA0' }); c.b = i * 420 + (i * 197) % 260; return c }) }; plante()
  const R = 270; let g = geometrie(polygone(4)), RT = R + 15, ECART = RT + 398; const prend = q => { g = q; RT = q.R + 15; ECART = RT + 398; e.n = q.n }   // g.D : 1 pour un carre, presque 0 pour un rond
  const e = { t: 0, fin: 0, deb: 0, n: 4, th: 0, X: x, wy: 0, f: x - ECART + 80, fy: 0, fa: 0, cam: 0, ph: 0, amp: 60, v: 0, o: 0, ef: 0, lean: 5, tete: 3, ecrase: 0, secousse: 0, cil: 2, essai: 0, chute: 0, m1: null, m2: null, h1: .06, h2: .06, px: 0, py: 0, ir: 1, pu: 1, ferme: 0 }
  let serre = 1, mode = null, acte = { nom: 'rien', t: 0, d: 2.2 }, veut = {}
  // ---------- la roue
  // d'une forme a l'autre : le bord passe de l'ancienne a la nouvelle, avec un petit rebond
  const NR = 240, GRAND = r => r <= 400 ? r : 400 + 130 * (1 - exp((400 - r) / 400)); let mue = null   // tres grande, elle reste plus haute que lui sans sortir de la page
  function rayonsDe(pts, th) {
    const c = C(th), s = S(th), Q = pts.map(p => [p[0] * c - p[1] * s, p[0] * s + p[1] * c]), r = new Float64Array(NR)
    for (let i = 0; i < NR; i++) { const f = i * 2 * PI / NR, x_ = C(f), y_ = S(f); let m = 0; for (let j = 0; j < Q.length; j++) { const a = Q[j], b = Q[(j + 1) % Q.length], dx = b[0] - a[0], dy = b[1] - a[1], q = x_ * dy - y_ * dx; if (abs(q) < 1e-9) continue; const u = (a[0] * dy - a[1] * dx) / q, t = (a[0] * y_ - a[1] * x_) / q; if (u > m && t >= -1e-9 && t <= 1 + 1e-9) m = u } r[i] = m }
    return r
  }
  const elan = t => t >= 1 ? 1 : 1 - exp(-5.5 * t) * C(7.5 * t), entre = () => { const k = elan(mue.t / mue.d); return mue.de.map((r, i) => max(4, mel(r, mue.a[i], k))) }
  function change(pts, th, de) { const a = rayonsDe(pts, th), avant_ = de || (mue ? entre() : rayonsDe(g.pts, e.th + (e.bal || 0))); return { de: avant_, a, t: 0, d: .62, R0: max(...avant_), R1: max(...a), R: max(...avant_) } }
  function forme() { if (mue) { const r = entre(), P = Array.from(r, (l, i) => [l * C(i * 2 * PI / NR), l * S(i * 2 * PI / NR)]), y = sol - 15 - max(...P.map(p => p[1])) + e.wy + (e.rh || 0); return { P: P.map(p => [e.X + p[0], y + p[1]]), y, main: max(446, y - .55 * mue.R) } }
    const th = e.th + (e.bal || 0), y = sol - 15 - g.haut(th) + e.wy + (e.rh || 0), c = C(th), s = S(th); return { P: g.pts.map(p => [e.X + p[0] * c - p[1] * s, y + p[0] * s + p[1] * c]), y, main: max(446, y - .55 * g.R) } }
  const bord = (P, y) => { let m = Infinity; for (let i = 0; i < P.length; i++) { const a = P[i], b = P[(i + 1) % P.length]; if ((a[1] - y) * (b[1] - y) <= 0 && a[1] !== b[1]) m = min(m, a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1])) } return (m === Infinity ? e.X - R * .7 : m) - 15 }
  const roule = d => { e.X += d; e.th += d / RT }, bascule = dth => { const [x, t] = g.avance(e.th, dth); e.X += x; e.th = t }
  const place = (F, plus = 0) => bord(F.P, F.main) - 398 + plus, courbe = F => (F.main - 446) / 330                 // une petite roue : il se penche pour l'atteindre
  // ---------- poussiere, gouttes, point d'exclamation
  const grain = (gx, gy, k) => { const c = el('circle', grains, { cx: gx, cy: gy, r: 9, fill: '#CBD8C2' }); c.v = [(-60 - 120 * alea()) * k, -60 - 90 * alea(), 0]; if (grains.childNodes.length > 30) grains.firstChild.remove() }
  const goutte = () => { const c = el('path', signes, { d: 'M0,-20C12,-4 14,4 14,10A14,14 0 0 1 -14,10C-14,4 -12,-4 0,-20Z', fill: '#7CC7D9' }); c.v = [e.f + 150, 120, -150 - 90 * alea(), -190 - 60 * alea(), 0, .7] }
  const oh = () => { const c = el('path', signes, { d: 'M-13,-80L13,-80L7,-18L-7,-18ZM0,-7A11,11 0 0 1 0,15A11,11 0 0 1 0,-7Z', fill: '#FF6F61' }); c.v = [e.f + 300, -30, 0, -60, 0, .75] }
  function particules(dt) {
    for (const c of [...grains.childNodes]) { c.v[2] += dt; c.v[1] += 260 * dt; const q = c.v[2] / .55; if (q > 1) { c.remove(); continue } met(c, 'cx', +c.getAttribute('cx') + c.v[0] * dt); met(c, 'cy', min(sol - 5, +c.getAttribute('cy') + c.v[1] * dt)); met(c, 'r', 9 + 16 * q); met(c, 'opacity', (1 - q) * .8) }
    for (const c of [...signes.childNodes]) { c.v[4] += dt; if (c.v[5] < .72) c.v[3] += 620 * dt; else c.v[3] *= exp(-dt * 4); c.v[0] += c.v[2] * dt; c.v[1] += c.v[3] * dt; const q = c.v[4] / c.v[5]; if (q > 1) { c.remove(); continue } met(c, 'transform', `translate(${c.v[0]} ${c.v[1]})`); met(c, 'opacity', 1 - q * q * q) }
  }
  // ---------- ou veulent aller ses mains
  const M = {
    roue: (ep, F) => [[bord(F.P, F.main) + 10, F.main], [bord(F.P, F.main - 40) + 10, F.main - 40]],
    coups: (ep, F) => [0, .5].map(d => {                                         // chaque main accompagne la jante, lache, et revient
      const q = ((e.ph + d) % 1 + 1) % 1, pt = (a, r) => [e.X + r * C(a), F.y + r * S(a)]
      if (q < .58) return pt(PI * mel(.945, 1.215, doux(q / .58)), RT + 6)
      const t = doux((q - .58) / .42); return pt(PI * mel(1.215, .945, t), RT + 6 + 96 * S(PI * t)) }),
    ballant: ep => [[ep[0] + 34, ep[1] + 190], [ep[0] - 8, ep[1] + 186]],
    court: ep => [[ep[0] + 238, ep[1] - 46 + 46 * S(2 * PI * e.ph)], [ep[0] + 214, ep[1] - 14 - 46 * S(2 * PI * e.ph)]],
    haut: ep => [[ep[0] + 220, ep[1] - 62], [ep[0] - 132, ep[1] - 168]],
    ecarte: ep => [[ep[0] + 214, ep[1] - 34], [ep[0] - 150, ep[1] + 40]],
    moulin: ep => [[ep[0] + 212 * C(e.t * 9), ep[1] - 30 + 212 * S(e.t * 9)], [ep[0] - 212 * C(e.t * 9), ep[1] - 30 - 212 * S(e.t * 9)]],
  }
  if (seule) M.roue = M.ballant
  // ---------- ce qu'il fait
  const base = () => { veut = { mains: M.roue, k: 26, o: 0, ef: 0, lean: 5, tete: 3, h: [.06, .06], px: 0, py: 0, ir: 1, pu: 1, ferme: 0, recul: 0 } }
  function repos(dt) {                                                           // quand rien ne se passe, il s'occupe
    acte.t += dt
    if (acte.t > acte.d) { const L = [['rien', 2.4], ['nous', 1.5], ['ciel', 1.7], ['code', 1.8], [seule ? 'nous' : 'tapote', 1.3], ['gratte', 1.9], ['etire', 1.9], ['soupir', 1.6]], q = acte.nom === 'rien' ? L[1 + Math.floor(alea() * 7)] : L[0]; acte = { nom: q[0], t: 0, d: q[1] * (.85 + .4 * alea()) } }
    const t = acte.t, q = t / acte.d, a = min(1, min(q, 1 - q) * 5), s = acte.nom; const F0 = seule ? null : forme(); if (F0) { veut.lean += 26 * courbe(F0); veut.tete += 8 * courbe(F0) }
    if (s === 'nous') { veut.px = -17 * a; veut.tete = 3 - 3 * a } else if (s === 'ciel') { veut.px = 7 * a; veut.py = -15 * a; veut.tete = 3 - 11 * a }
    else if (s === 'code') { veut.px = 2 * a; veut.py = 15 * a; veut.tete = 3 + 11 * a } else if (s === 'tapote') { veut.mains = (ep, F) => { const m = M.roue(ep, F); m[0] = [m[0][0] - 26 * abs(S(t * 13)) * a, m[0][1] - 40 * abs(S(t * 13)) * a]; return m } }
    else if (s === 'gratte') { veut.mains = (ep, F) => [[ep[0] - 44 + 13 * S(t * 24) * a, ep[1] - 206 + 9 * S(t * 24) * a], M.roue(ep, F)[0]]; veut.h = [.38, .06]; veut.py = -11 * a; veut.tete = 8 }
    else if (s === 'etire') { veut.mains = ep => [[ep[0] + 240, ep[1] - 58], [ep[0] - 150, ep[1] - 172]]; veut.ferme = q > .2 && q < .8 ? 1 : 0; veut.lean = -4; veut.tete = -9 } else if (s === 'soupir') { e.ecrase = .30 * S(PI * q); veut.tete = 3 + 9 * a; veut.py = 8 * a }
    const r = g.pose(e.th) - e.th; if (r) e.th += abs(r) < 1e-4 ? r : borne(r, -dt * 1.4, dt * 1.4)
    if (!seule) e.f = vers(e.f, place(forme()), dt, 6)
  }
  function force(dt) {                                                           // trois ou quatre cotes : il s'arc-boute, elle retombe
    const c0 = e.essai % 2.8, k = g.cran(e.th); if (e.rep === undefined || abs(e.th - e.rep) > .5) e.rep = g.pose(e.th); const r = e.rep; e.essai += dt; const c = e.essai % 2.8, haut = min(.27, (k.top - k.a) * .36) * (k.d > 1.2 ? .4 : 1)
    if (c < 1.55) { veut.ef = doux(borne(c / .8, 0, 1)); veut.o = 1; e.th = r + haut * doux(borne(c / 1.55, 0, 1)) + (c > .8 ? .010 * S(e.t * 46) : 0); if (c > .75) { e.ph += 1.7 * dt; if (alea() < dt * 9) grain(e.f + 40, sol - 8, 1); if (alea() < dt * 2.6) goutte() } e.chute = 0 }
    else { e.chute += dt * 16; const av = e.th; e.th = max(r, e.th - e.chute * dt); if (av > r && e.th === r) { e.secousse = 1; for (let i = 0; i < 4; i++) grain(e.X - R * .6 + alea() * R, sol - 6, alea() - .5) } veut.py = 7; if (c > 2.1) { veut.px = -15; veut.tete = 6 } }
    const F = forme(); veut.lean = 7 + 19 * e.ef + 20 * courbe(F); veut.recul = 1; e.f = vers(e.f, place(F, 14 * e.ef), dt, 7); if (c < c0) e.chute = 0
  }
  const plat = () => !!porte && g.n < 3.95                                       // un element large et bas : il ne se leve pas, il glisse
  function glisse(dt) {                                                          // il s'arc-boute, le pousse par a-coups, et souffle
    const c = (e.t - e.deb) % 2.6, q = c < 2 ? c % 1 : 0, v = c < 2 ? 330 * S(PI * borne(q / .86, 0, 1)) ** 2 : 0; veut.ef = c < 2 ? .5 + .5 * v / 330 : 0; veut.o = c < 2 ? 1 : 0; veut.recul = 1; e.th = vers(e.th, g.pose(e.th), dt, 9)
    e.X += v * dt; const F = forme(); veut.lean = (c < 2 ? 22 : 6) + 16 * courbe(F); veut.k = 18; e.f = vers(e.f, place(F, 12 * e.ef), dt, 14); if (v > 120 && alea() < dt * 16) grain(e.X - g.R * .7 + 60 * alea(), sol - 6, 1); if (c > 2 && c < 2.1 && alea() < dt * 30) goutte()
  }
  function face(dt) {                                                            // cinq a vingt-neuf cotes : une face apres l'autre
    const k = g.cran(e.th), d = min(1, k.d), psi = e.th < k.top ? (e.th - k.top) / (k.top - k.a) : (e.th - k.top) / (k.b - k.top), monte = max(0, -psi), tombe = max(0, psi); veut.o = 1; veut.ef = psi < 0 ? d * (.45 + .75 * monte) : 0; veut.recul = 1; e.rep = undefined
    const w = (e.hy ? .3 : 1) * (1.35 + .55 * (1 - d)) * (1 - .8 * min(1, d * 1.35) * monte) * (1 + 1.9 * d * tombe) * borne((e.t - e.deb) * 1.6, .15, 1); bascule(w * dt)
    if (e.th >= k.b && d > .08) { e.secousse = d; for (let i = 0; i < 1 + d * 5; i++) grain(e.X + R * .4 + 60 * alea(), sol - 6, d * (alea() - .3)); if (d > .4 && alea() < .5) goutte() }
    const F = forme(); veut.lean = 7 + 19 * e.ef + 20 * courbe(F); if (e.n >= 12) veut.mains = M.coups; if (!e.hy) e.f = vers(e.f, place(F, 14 * e.ef), dt, 7)
  }
  function rond(dt) {                                                            // il donne l'elan, la regarde filer, et court la rattraper
    const m = mode, vif = .82 + .43 * borne((e.n - ROND) / 30, 0, 1); m.t += dt; const la = e.X - ECART, passe = k => { m.no = k; m.t = 0 }; veut.lean = 6; veut.o = 1
    if (m.no === 0) { const q = (e.ph * 2) % 1, el_ = q < .55 ? S(PI * q / .55) : 0; m.v = vers(m.v || 260, (440 + 260 * el_) * vif, dt, 9); veut.mains = M.coups; veut.lean = 6 + 6 * el_; veut.h = [.10, .10]; e.f = vers(e.f, la + 22 * el_, dt, 8); if (m.t > 2.3) passe(1) }
    else if (m.no === 1) { m.v = vers(m.v, m.t < .2 ? 330 : 1080 * vif, dt, 16); veut.ef = m.t < .2 ? .35 : 0; veut.lean = m.t < .2 ? 2 : 19; veut.mains = (ep, F) => { const a = PI * mel(1.0, 1.16, borne(m.t / .34, 0, 1)); return [[e.X + RT * C(a), F.y + RT * S(a)], [e.X + RT * C(a + .13), F.y + RT * S(a + .13)]] }; e.f = vers(e.f, la + (m.t < .2 ? -30 : 40), dt, 9); if (m.t > .36) { m.rf = e.f; passe(2) } }
    else if (m.no === 2) { m.v = vers(m.v, 660, dt, 1.3); veut.o = 0; veut.mains = m.t < .3 ? M.court : M.ballant; veut.h = [-.04, -.04]; veut.lean = 3; veut.tete = m.t > .55 ? -4 : 2; veut.px = 8; if (m.t > .95) veut.px = m.t > 1.15 ? 9 : -17; if (m.t > 1.3) { oh(); veut.ir = 1.16; passe(3) } }
    else { m.v = vers(m.v, 560 * vif, dt, 1.6); m.c = e.hy ? 0 : vers(m.c || 0, 1500, dt, 3.4); e.f += m.c * dt; veut.mains = M.court; veut.lean = 17; veut.tete = 0; veut.ir = 1.08; if (!e.hy && e.f > la) { m.c = 0; passe(0) } }
    roule(m.v * dt)
  }
  function surprise(dt) {                                                        // la roue a change sous ses mains
    const m = mode; m.t += dt; veut.mains = m.t < .85 ? M.haut : M.roue; veut.k = 20; veut.ir = m.t < .85 ? 1.22 : 1; veut.pu = m.t < .85 ? .72 : 1; veut.lean = m.t < .7 ? -13 : 4; veut.tete = m.t < .7 ? -7 : 9; veut.h = [.12, -.10]; if (m.t > .75) { veut.py = 8; veut.px = 4 }
    if (m.t < .34) e.fy = -92 * S(PI * m.t / .34); else if (e.fy) { e.fy = 0; e.ecrase = .7; for (let i = 0; i < 4; i++) grain(e.f + 40 + 130 * alea(), sol - 6, (alea() - .5) * 2) }
    e.f = m.t < .34 ? e.f - 520 * dt : m.t < 1.1 ? e.f : vers(e.f, place(forme()), dt, 5); if (m.t >= 1.1) veut.o = .7; if (m.t > 1.65) { mode = null; e.deb = e.t; e.essai = 0; e.fin = e.t + m.suite }
  }
  function suit(dt) {                                                            // elle change doucement : il garde les mains dessus et recule avec elle
    const m = mode, la = place(forme()); m.t += dt; veut.mains = M.roue; veut.k = 20; veut.ir = 1.1; veut.lean = 5; veut.o = .8; e.f = min(la + 14, vers(e.f, la, dt, 12)); if (!mue && m.t > .5) { mode = null; e.deb = e.t; e.essai = 0; e.fin = e.t + m.suite }
  }
  function ejecte(dt) {                                                          // elle grossit d'un coup : elle l'envoie hors de la page, et il revient d'un saut
    const m = mode, bord_ = e.cam - gauche - 760, envol = () => { if (e.f + m.vx * -2 * m.vy / 5200 < e.cam + 40) m.vy = min(m.vy, -2600 * (bord_ - e.f) / m.vx) };   // le sol s'arrete a gauche : le dernier rebond l'emporte jusqu'au bord de l'ecran
    m.t += dt; veut.ir = 1.24; veut.pu = .7; veut.k = 24
    if (m.no === 0) { const la = place(forme()); veut.mains = M.haut; if (e.f > la) e.f = la; if (m.t > .1) { m.no = 1; m.vx = -(1500 + 3.2 * m.force); m.vy = -1750; envol(); e.ecrase = .8; for (let i = 0; i < 6; i++) grain(e.f + 60 + 120 * alea(), sol - 6, 1.4) } }
    else if (m.no === 1) {
      m.vy += 5200 * dt; e.f += m.vx * dt; e.fy = min(0, e.fy + m.vy * dt); e.pivot = 420; e.fa -= 620 * dt; veut.mains = M.haut; veut.o = .5; e.ph += dt * 1.4
      if (e.fy === 0 && m.vy > 0) { m.vy *= -.42; envol(); e.ecrase = .8; for (let i = 0; i < 4; i++) grain(e.f + 40 + 130 * alea(), sol - 6, (alea() - .5) * 2) } if (e.f < bord_) { m.no = 2; m.t = 0 }
    } else { e.f = bord_; e.fy = e.fa = e.pivot = 0; e.m1 = e.m2 = null; veut.mains = M.ballant; if (m.t > .75) { mode = { quoi: 'revient', t: .45, suite: m.suite }; e.tour = 1 } }
  }
  const basse = () => sol - 15 - g.haut(g.pose(e.th)) - .55 * g.R > 618         // plus bas que ses mains
  const larme = () => { const c = el('path', signes, { d: 'M0,-20C12,-4 14,4 14,10A14,14 0 0 1 -14,10C-14,4 -12,-4 0,-20Z', fill: '#7CC7D9' }), k = e.tour ?? 1; c.v = [e.f + 104 + 190 * k, 330, 14 * k, 60, 0, .71] }
  function triste(dt) {                                                          // il essaie de l'atteindre, n'y arrive pas, et s'en va la tete basse
    const m = mode, passe = () => { m.no++; m.t = 0 }; m.t += dt; const F = forme(), t = m.t; veut.recul = 0
    if (m.no === 0) { e.f = vers(e.f, e.X - g.R - 15 - 330, dt, 6); veut.o = .5; veut.tete = 12; veut.py = 14; if (t > .5) passe() }
    else if (m.no === 1) { const u = t / 1.25, k = Math.floor(u), a = S(PI * min(1, (u - k) * 1.15)); veut.lean = 8 + 27 * a; veut.tete = 14 + 8 * a; veut.py = 16; veut.px = 8; const haut = F.y - g.R - 34; veut.mains = ep => [[mel(ep[0] + 150, e.X - 6, a), mel(ep[1] + 150, haut - 9 * abs(S(t * 30)), a)], [mel(ep[0] + 110, e.X - 46, a), mel(ep[1] + 150, haut - 9 * abs(C(t * 30)), a)]]; veut.h = [.03, .03]; e.ecrase = max(e.ecrase, .5 * a); veut.ir = 1.05; if (a > .8 && alea() < dt * 5) goutte(); if (u >= 2) passe() }
    else if (m.no === 2) { veut.mains = M.ballant; veut.lean = 6; veut.tete = t < .7 ? 2 : 26; veut.px = t < .7 ? -17 : 2; veut.py = t < .7 ? 3 : 18; e.ecrase = max(e.ecrase, .34 * doux(borne((t - .5) / .5, 0, 1))); if (t > 1 && !m.l1) { m.l1 = 1; larme() } if (t > 1.6 && !m.l2) { m.l2 = 1; larme() } if (t > 2.2) passe() }
    else if (m.no === 3) { e.tour = C(PI * min(1, t / .4)); veut.mains = M.ballant; veut.tete = 24; veut.py = 18; if (t > .4) { e.tour = -1; m.x0 = e.f; passe() } }
    else { const loin = m.x0 - e.f, marche = loin < 520; if (marche) e.f -= 170 * dt; e.tour = -1; veut.o = marche ? .75 : 0; veut.mains = M.ballant; veut.lean = 9; veut.tete = 25; veut.py = 18; veut.px = 2; e.ecrase = max(e.ecrase, .16 + (marche ? 0 : .12 * max(0, S(t * 1.6)))); m.p = (m.p || 0) + dt; if (m.p > 2.6 && alea() < dt) { m.p = 0; larme() } }
  }
  function revient(dt) {
    const m = mode, la = place(forme())
    if (m.s === undefined) { const x0 = e.f - e.cam, d = 150 - x0; m.s = x0 < 0 ? { x0, d: borne(d / 2300, .62, 1.15), t: 0 } : 0 }   // hors de la page il n'y a pas de sol : il bondit jusqu'a sa plateforme
    if (m.s) {
      const s = m.s, avant_ = s.t; s.t += dt; const q = min(1, s.t / s.d); e.pivot = 420; e.tour = 1; veut.k = 20; veut.ir = 1.1
      if (q < 1) { e.f = e.cam + mel(s.x0, 150, q); e.fy = arc(260, 0, 650 * s.d * s.d + 120, q); e.fa = mel(-12, 8, q); veut.o = 0; e.bond = q < .14 ? q / .14 : q > .8 ? (1 - q) / .2 : 1; veut.mains = q < .62 ? M.haut : M.ecarte; veut.lean = mel(14, 2, q); veut.py = q > .5 ? 12 : 0; return }
      if (avant_ < s.d) { e.f = e.cam + 150; e.fy = e.bond = 0; e.ecrase = 1; for (let i = 0; i < 6; i++) grain(e.f + 30 + 150 * alea(), sol - 6, (alea() - .5) * 2.4) }
      e.fa = vers(e.fa, 0, dt, 16); veut.o = 0; veut.mains = M.ecarte; veut.lean = 9; if (s.t < s.d + .2) return; m.s = 0; e.fa = e.pivot = 0; m.t = .45; m.c = 250
    }
    m.t += dt; if (m.t < .45) { e.tour = -C(PI * min(1, m.t / .3)); veut.mains = M.haut; veut.ir = 1.2; veut.tete = -6 } else { e.tour = 1; m.c = vers(m.c || 0, 1150, dt, 5); e.f = min(la, e.f + m.c * dt); veut.o = 1; veut.lean = 15; veut.mains = M.court; veut.ir = 1.08; if (e.f >= la - 1) { mode = null; e.deb = e.t; e.essai = 0; e.fin = e.t + m.suite } }
  }
  const arc = (a, b, H, t) => mel(a, b, t) - 4 * H * t * (1 - t)
  function flotte(p, dt) {                                                       // la roue tombe, touche l'eau, puis flotte
    p.y = p.y || 0
    if (!p.mouille) { p.y += 6200 * dt; e.wy += p.y * dt; p.v = vers(p.v, 420, dt, 4); roule(p.v * dt); if (e.wy > eau) { p.mouille = 1; p.y *= .34; quand('plouf', e.X - e.cam, 1) } }
    else { p.y += (-26 * (e.wy - eau - g.R * .8) - 3.2 * p.y) * dt; e.wy += p.y * dt; e.X = vers(e.X, largeur + e.cam + min(vide * .62, 640), dt, 1.4); e.th += .25 * C(e.t * 1.3) * dt }
  }
  function perdue(dt) {                                                          // trop ronde : elle file, il court, le bout du ponton arrive, et plouf
    const p = mode, bout = largeur + e.cam, passe = () => { p.no++; p.t = 0 }; p.t += dt; veut.o = 1; veut.lean = 6
    if (p.no === 0) { const q = (e.ph * 2) % 1, el_ = q < .55 ? S(PI * q / .55) : 0; p.v = vers(p.v || 260, 480 + 260 * el_, dt, 9); roule(p.v * dt); veut.mains = M.coups; veut.lean = 6 + 6 * el_; veut.h = [.1, .1]; e.f = vers(e.f, e.X - ECART + 22 * el_, dt, 8); if (p.t > 1.5) passe() }
    else if (p.no === 1) { roule(160 * dt); e.f -= 150 * dt; veut.ef = .5; veut.lean = 0; if (p.t > .28) { p.v = 1250 + 420 * Math.log10(e.n / 100); passe() } }
    else if (p.no === 2) {
      if (p.y === undefined) { p.v = min(1900 + 700 * Math.log10(max(1, e.n / 100)), p.v + 520 * dt); roule(p.v * dt); if (e.X > bout + 50) p.y = 0 } else flotte(p, dt)
      veut.mains = M.court; veut.ir = p.t < .6 ? 1.18 : 1.06; veut.lean = p.t < .2 ? 20 : p.t < .6 ? 1 : 18; if (p.t > .3 && !p.oh) { p.oh = 1; oh() }
      if (e.hy) p.sol = p.t; const ts = p.t - (p.sol || 0); p.c = e.hy ? 0 : ts < .16 && !p.vol ? 900 : ts < .5 ? vers(p.c, 120, dt, 12) : vers(p.c, 1300, dt, 3); e.f += p.c * dt; if (e.f + 104 > bout - 210) passe()
    } else if (p.no === 3) {
      const t = p.t, but = bout - 118; veut.o = t < .3 ? .6 : 0; e.f = t < .3 ? vers(e.f, but, dt, 13) : but; if (t < .28 && alea() < dt * 40) grain(e.f + 110, sol - 8, 1)
      veut.mains = t < .9 ? M.ecarte : M.moulin; veut.k = t < .9 ? 14 : 20; veut.h = [.05, -.05]; veut.lean = t < .35 ? -9 : 3; veut.ir = t > .4 ? 1.15 : 1; if (t > .4) { veut.py = 17; veut.px = 6; veut.tete = 13 }
      const w = borne((t - .9) / .35, 0, 1); e.fa = w * (4.5 - 5.5 * C((t - .9) * 5.2)) + (t > 2.05 ? 9 * (t - 2.05) : 0); flotte(p, dt); if (t > 2.3) { p.a = 26; p.g = 0; passe() }
    } else if (p.no === 4) {                                                     // il bascule, la tete la premiere
      veut.mains = e.fa > 40 ? M.haut : M.moulin; veut.k = 18; veut.o = e.fa > 40 ? .8 : 0; if (e.fa > 40) e.ph += dt * 1.5; veut.h = [.05, -.05]; veut.ir = 1.2; flotte(p, dt)
      p.a = p.plouf ? p.a * exp(-dt * 6) : p.a + (260 + p.a * 1.5) * dt; e.fa = min(172, e.fa + p.a * dt); if (e.fa > 40) { p.g = p.plouf ? vers(p.g, 1500, dt, 5) : p.g + 6000 * dt; e.fy += p.g * dt; e.f += (p.plouf ? 60 : 330) * dt }
      if (!p.plouf && e.fy - 640 * C(e.fa * PI / 180) > eau) { p.plouf = 1; quand('plouf', e.f + 260 - e.cam, 1.35) } if (e.fy > eau + 520) passe()
    } else if (p.no === 5) {                                                     // sous l'eau : quelques bulles
      veut.o = 0; flotte(p, dt); if (!p.b) { p.b = 1; quand('bulles', e.f + 240 - e.cam) } if (p.t > .7) { e.fa = 0; e.ph = 0; p.g = -1500; e.fy = eau + 1050; e.m1 = null; e.f = max(e.X - ECART, bout - 40); p.cil = 1; passe() }
    } else if (p.no === 6) {                                                     // il ressort, accroche a sa roue comme a une bouee, et vous regarde
      flotte(p, dt); p.g += (-60 * (e.fy - eau - 455) - 9 * p.g) * dt; e.fy += p.g * dt; e.f = vers(e.f, max(e.X - ECART + 20, bout - 40), dt, 6); veut.o = 0; veut.mains = ep => [[bord(forme().P, sol + eau - 170) + 60, sol + eau - 150], [bord(forme().P, sol + eau - 200) + 50, sol + eau - 190]].map(q => [min(q[0], ep[0] + 300), q[1]]); veut.k = 16
      if (!p.s && p.t > .08) { p.s = 1; quand('plouf', e.f + 200 - e.cam, .5) } veut.ferme = p.t < .45 ? 1 : 0; veut.lean = 2; veut.tete = 0; if (p.t > .75) { veut.px = -17; veut.ir = 1.05 } if (p.t > 1.35 && p.t < 1.5) veut.ferme = 1
      if (p.t > 2.1) { p.r = [e.X, e.wy, e.th]; p.o = [e.f, e.fy]; quand('plouf', e.X - e.cam, .7); passe() }
    } else {                                                                     // la roue saute sur le ponton, lui aussi, avec un salto arriere
      const but = e.cam + x, q = min(1, p.t / .95), z = borne((p.t - .4) / 1.0, 0, 1)
      if (q < 1) { e.X = mel(p.r[0], but, Math.pow(q, 1.35)); e.wy = arc(p.r[1], 0, 1650, q); e.th = p.r[2] - 7 * q; p.y = 2600 }
      else { if (!p.pose) { p.pose = 1; e.X = but; e.th = 0; e.wy = 0; e.secousse = 1; for (let i = 0; i < 6; i++) grain(e.X - 90 + 180 * alea(), sol - 6, (alea() - .5) * 2.4); p.y = -900 } p.y += 6000 * dt; e.wy = min(0, e.wy + p.y * dt); if (e.wy === 0) p.y = 0 }
      if (z > 0 && !p.saut) { p.saut = 1; quand('plouf', p.o[0] + 200 - e.cam, .8) }
      if (z > 0 && z < 1) { e.f = mel(p.o[0], but - ECART, Math.pow(z, 1.7)); e.fy = arc(p.o[1], 0, 1750, z); e.fa = -360 * doux(borne((z - .12) / .74, 0, 1)); e.pivot = 420; veut.mains = M.haut; veut.o = .7; e.ph += dt * .7; veut.ir = 1.12 }
      else if (z >= 1) { if (!p.la) { p.la = 1; e.f = but - ECART; e.fy = e.fa = e.pivot = 0; e.ecrase = 1; for (let i = 0; i < 5; i++) grain(e.f + 40 + 130 * alea(), sol - 6, (alea() - .5) * 2) } veut.o = 0; veut.mains = p.t < 1.75 ? M.ballant : M.roue; if (p.t > 1.7) veut.px = -17 }
      else { veut.o = 0; veut.py = -10; e.fy = p.o[1] + 40 * S(p.t * 9); veut.mains = M.court }
      if (p.t > 2.6) { mode = null; e.wy = e.fy = e.fa = e.pivot = 0; e.fin = e.t; acte = { nom: 'rien', t: 0, d: 1.6 } }
    }
  }
  function action(dt) {                                                          // un pas de danse : sauter, tourner, coasser, boire
    const a = mode; a.t += dt; const t = a.t; let fini = false; a.tasse = 0; a.gorge = 0; e.tour = 1; veut.mains = M.ballant
    if (a.nom === 'jump') {
      const n = borne(Math.round(a.arg), 0, 40), d = n > 6 ? .4 : .62, k = Math.floor(t / d), q = (t % d) / d
      if (k >= n) { e.fy = 0; if (a.sol !== k) { a.sol = k; if (n) { e.ecrase = .9; for (let i = 0; i < 4; i++) grain(e.f + 40 + 130 * alea(), sol - 6, (alea() - .5) * 2) } } fini = t > n * d + .25 }
      else { if (a.sol !== k) { a.sol = k; if (k) for (let i = 0; i < 4; i++) grain(e.f + 40 + 130 * alea(), sol - 6, (alea() - .5) * 2) } if (q < .26) { e.fy = 0; e.ecrase = max(e.ecrase, .95 * S(PI * q / .26)) } else { const z = (q - .26) / .74; e.fy = -460 * 4 * z * (1 - z); veut.mains = z < .8 ? M.haut : M.ballant; veut.o = .45; veut.ir = 1.08; veut.k = 34 } }
    } else if (a.nom === 'turn') { e.tour = C(2 * PI * doux(borne(t / .75, 0, 1))); veut.mains = M.ecarte; e.fy = -90 * S(PI * borne(t / .75, 0, 1)); fini = t > .95 }
    else if (a.nom === 'croak') { a.gorge = t < 1.1 ? abs(S(PI * t / .55)) : 0; veut.tete = -7 * a.gorge; veut.mains = M.ballant; veut.lean = 2; if (!a.dit) { a.dit = 1; quand('parole', a.arg) } fini = t > 1.45 }
    else if (a.nom === 'drink') { const q = borne(t / .3, 0, 1), b = doux(borne((t - .45) / .35, 0, 1)) * (1 - doux(borne((t - 1.75) / .35, 0, 1))); a.tasse = q * (1 - borne((t - 2.25) / .2, 0, 1)); veut.k = 18; veut.mains = ep => [[ep[0] + mel(214, 238, b), ep[1] + mel(34, -58, b)], [ep[0] + mel(196, 220, b), ep[1] + mel(70, -20, b)]]; veut.h = [.1, .1]; veut.tete = 3 + 9 * b; veut.ferme = b > .7 ? 1 : 0; a.penche = -24 * b; if (!a.dit) { a.dit = 1; quand('parole', a.arg) } fini = t > 2.5 }
    else fini = true
    if (fini) { e.tour = 1; e.fy = 0; mode = null; acte = { nom: 'rien', t: 0, d: 1.2 }; a.fin?.() }
  }
  // ---------- une image
  function pas(dt) {
    if (!(dt > 0)) return
    if (mue) { mue.t += dt; if (mue.t >= mue.d) mue = null; const r = mue ? mue.R = mel(mue.R0, mue.R1, elan(mue.t / mue.d)) : g.R; RT = r + 15; ECART = RT + 398 }
    e.t += dt; base(); const f0 = e.f, marche = e.t < e.fin
    const quoi = mode?.quoi, etape = quoi === 'perdue' ? mode.no : -1
    if (quoi !== 'action' && quoi !== 'ejecte' && etape < 3) {                                        // la page remonte d'un coup : la force le fait sauter, meme en pleine course
      const f = e.pousse || 0; if (f < -240 && (!e.hy || e.air < .06)) { if (!e.hy) e.air = 0; e.vy = min(e.vy || 0, max(-1950, f * .95)); if (f < -700 && !e.rh && etape < 2) e.rv = max(-1150, f * .5) }
      if (e.vy || e.hy) { e.air += dt; e.vy += 6200 * dt; e.hy = (e.hy || 0) + e.vy * dt; if (e.hy >= 0) { if (e.vy > 520) { e.ecrase = min(1, e.vy / 1800); for (let i = 0; i < 1 + e.vy / 500; i++) grain(e.f + 40 + 130 * alea(), sol - 6, (alea() - .5) * 2) } e.hy = e.vy = e.vol = 0 } }
      if (e.rv || e.rh) { e.rv += 6200 * dt; e.rh = (e.rh || 0) + e.rv * dt; if (e.rh >= 0 || etape > 1) { if (e.rv > 400) { e.secousse = max(e.secousse, .5); for (let i = 0; i < 3; i++) grain(e.X - 90 + 180 * alea(), sol - 6, (alea() - .5) * 2) } e.rh = e.rv = 0 } }
      e.bv = (e.bv || 0) + (-85 * (e.bal || 0) - 6.5 * (e.bv || 0) + (etape > 1 ? 0 : f) * (e.n < 12 ? .0062 : .0105)) * dt; e.bal = borne((e.bal || 0) + e.bv * dt, -.2, .2); if (abs(e.bal) < 1e-4 && abs(e.bv) < 1e-3) e.bal = e.bv = 0
      if (e.hy < -70 && !e.vol) {                                                // en l'air, il ne la touche plus : trop ronde, il la perd ; sinon il court la reprendre
        e.vol = 1; if (etape === 0 || etape === 1) mode = { quoi: 'perdue', no: 2, t: 0, v: max(1050, (mode.v || 0) * 1.15), c: 0, vol: 1 }; else if (quoi === 'rond') Object.assign(mode, { no: 3, t: 0, c: 0 }); else if (!quoi && marche && e.n < 5) e.essai = Math.floor(e.essai / 2.8) * 2.8 + 1.56
      }
    } else e.hy = e.vy = e.rh = e.rv = e.bal = e.bv = e.vol = 0
    if (mode?.quoi === 'action') action(dt)
    else if (mode?.quoi === 'surprise') surprise(dt)
    else if (mode?.quoi === 'suit') suit(dt)
    else if (mode?.quoi === 'ejecte') ejecte(dt)
    else if (mode?.quoi === 'triste') triste(dt)
    else if (mode?.quoi === 'revient') revient(dt)
    else if (marche && !mode && !seule && basse()) { mode = { quoi: 'triste', no: 0, t: 0 }; triste(dt) }
    else if (mode?.quoi === 'perdue') perdue(dt)
    else if (marche && e.n > TROP) { mode = { quoi: 'perdue', no: 0, t: 0 }; perdue(dt) }
    else if (marche && e.n >= ROND) { if (mode?.quoi !== 'rond') mode = { quoi: 'rond', no: 0, t: 0 }; rond(dt) }
    else if (mode?.quoi === 'rond' && e.n >= ROND && (mode.no > 0 || mode.v > 40)) { if (mode.no === 1 || mode.no === 2) mode.no = 3; if (mode.no === 3) rond(dt); else { mode.v = vers(mode.v, 0, dt, 2.4); roule(mode.v * dt); veut.o = min(1, mode.v / 200); veut.mains = mode.v > 160 ? M.coups : M.roue; e.f = vers(e.f, e.X - ECART, dt, 8) } }
    else { if (mode?.quoi === 'rond') mode = null; if (marche) plat() ? glisse(dt) : g.cran(e.th + 1e-6).d > .9 ? force(dt) : face(dt); else repos(dt) }
    if (e.hy < -40) { veut.mains = M.haut; veut.k = 22; veut.ir = 1.14; veut.o = min(veut.o, .4) }
    if (mode?.quoi !== 'perdue') e.cam = vers(e.cam, e.X - x, dt, 5); else if (mode.no === 0) e.cam = vers(e.cam, e.X - x, dt, 5)
    // le pas suit le deplacement : le pied d'appui ne glisse pas
    e.v = vers(e.v, (e.f - f0) / dt, dt, 18); e.amp = 58 + 86 * borne(abs(e.v) / 900, 0, 1); if (veut.o > .3 && !(mode?.quoi === 'perdue' && mode.no >= 3)) e.ph += max(0, (e.f - f0) * (e.tour < 0 ? -1 : 1)) / (2 * e.amp / .6)
    e.o = vers(e.o, veut.o, dt, 8); e.ef = vers(e.ef, veut.ef, dt, 9); e.lean = vers(e.lean, veut.lean, dt, 9); e.tete = vers(e.tete, veut.tete, dt, 8); e.recul = vers(e.recul || 0, veut.recul * 62 * e.ef, dt, 9)
    e.px = vers(e.px, veut.px + 4 * e.o, dt, 16); e.py = vers(e.py, veut.py + 5 * e.o, dt, 16); e.ir = vers(e.ir, veut.ir, dt, 18); e.pu = vers(e.pu, veut.pu, dt, 18); e.h1 = vers(e.h1, veut.h[0] + .05 * e.ef + .03 * e.o, dt, 10); e.h2 = vers(e.h2, veut.h[1] + .05 * e.ef + .04 * e.o, dt, 10)
    e.ecrase *= exp(-dt * 9); e.secousse *= exp(-dt * 13); e.cil -= dt; if (e.cil < -.12) e.cil = alea() < .25 ? .16 : 1.6 + 2.8 * alea(); e.ferme = veut.ferme || e.cil < 0 && e.ir < 1.1 || e.ef > .82
    particules(dt); dessine(dt)
  }
  function dessine(dt = 1) {
    const F = forme(), n = e.n, o = e.o, L = e.lean * PI / 180
    met(poly, 'd', 'M' + F.P.map(p1).join('L') + 'Z'); met(moyeu, 'cx', e.X); met(moyeu, 'cy', F.y); const th = e.th + (e.bal || 0), ray = g.cotes <= 12 ? g.som : Array.from({ length: 8 }, (_, i) => [g.R, i * PI / 4]); const ech_ = mue ? mue.R / g.R : 1; let r = ''; for (const [l_, f] of ray) { const b = f + th, i = min(78, l_ * .3), l = l_ * ech_; r += `M${p1([e.X + i * C(b), F.y + i * S(b)])}L${p1([e.X + (l - 62) * C(b), F.y + (l - 62) * S(b)])}` } if (porte) met(porteur, 'transform', `translate(${e.X.toFixed(1)} ${F.y.toFixed(1)}) rotate(${(th * 180 / PI).toFixed(2)}) scale(${(porte.k * porte.serre * ech_).toFixed(4)})`); met(moyeu, 'r', min(34, g.R * .13)); met(rayons, 'd', r)
    // la jambe d'appui reste presque droite et porte la hanche ; l'autre plie parce qu'elle se leve
    const LJ = 246, A = e.amp, pied = ph => { ph = ((ph % 1) + 1) % 1; if (ph < .6) return [A - 2 * A * ph / .6, 0]; const t = (ph - .6) / .4; return [-A + 2 * A * doux(t), (34 + .4 * A) * S(PI * Math.pow(t, .8))] }
    const saute = e.bond || 0, q1 = pied(e.ph), q2 = pied(e.ph + .5), dx = p => p.b ?? (p[0] - (e.recul || 0)) * o; if (saute) { q1.b = mel(dx(q1), 168, saute); q1.h = mel(q1[1] * o, 128, saute); q2.b = mel(dx(q2), -176, saute); q2.h = mel(q2[1] * o, 96, saute) } let h = LJ - 4; for (const p of [q1, q2]) if (!p[1] && !saute) h = min(h, Math.sqrt(max(22500, (LJ - 4) ** 2 - dx(p) ** 2))); const Ti = borne(e.tire || 0, -1, 1), bas = max(0, Ti), haut = max(0, -Ti); h -= 84 * bas
    const H = [e.f + 104 - 40 * e.ef, sol - 17 - h], T = 270 - 14 * e.ef, N = [H[0] + T * S(L), H[1] - T * C(L)], dos = [(H[0] + N[0]) / 2 - 10 - 20 * e.ef, (H[1] + N[1]) / 2]
    const patte = p => { const [k, b] = genou(H, [H[0] - 8 * (1 - o) + dx(p), sol - 17 - (p.h ?? p[1] * o)], LJ / 2); return [[(H[0] + b[0]) / 4 + k[0] / 2, (H[1] + b[1]) / 4 + k[1] / 2], b] }
    met(jambeF, 'd', lisse([[dos[0] + 6, dos[1] + 46], [H[0] + 4, H[1] - 8], ...patte(q2)], [54, 60, 46, 34])); met(corps, 'd', lisse([[N[0] + 46, N[1] - 104], [N[0] + 14, N[1] - 48], [N[0] - 2, N[1] + 12], dos, H, ...patte(q1)], [112, 108, 98, 86, 72, 52, 36]))
    met(tete, 'transform', `translate(${(N[0] - 128).toFixed(1)} ${(N[1] - 298).toFixed(1)}) rotate(${(e.tete + 5 * e.ef + e.lean * .3 + o * 1.4 * S(4 * PI * e.ph) + 27 * bas - 13 * haut).toFixed(2)} 135 285)`)
    met(oeil, 'opacity', e.ferme ? 0 : 1); met(ferme, 'opacity', e.ferme ? 1 : 0); met(iris, 'r', (62 * e.ir).toFixed(1)); met(pup, 'transform', `translate(${(274 + e.px).toFixed(1)} ${(143 + borne(e.py + 17 * Ti, -18, 18)).toFixed(1)}) scale(${e.pu.toFixed(3)})`); met(cil, 'd', 'M224,140C238,166 278,166 292,140')
    // les mains : on dit ou elles veulent aller, elles y vont ; elles ne sautent jamais
    const ep = [N[0] - 2, N[1] + 102], [a, b] = (veut.mains || M.roue)(ep, F), ra = [a[0] - ep[0], a[1] - ep[1]], rb = [b[0] - ep[0], b[1] - ep[1]], k = 1 - exp(-dt * (veut.k || 26))
    if (!seule && !e.o && (veut.mains || M.roue) === M.roue) rb[0] = mel(ra[0], rb[0], 0), rb[1] = ra[1]
    if (Ti && mode?.quoi !== 'action' && !(mode?.quoi === 'perdue' && mode.no > 1)) { const lib = seule || !e.o ? 1 : .45; ra[1] += (62 * bas - 215 * haut) * lib; rb[1] += (74 * bas - 235 * haut) * lib; ra[0] -= 26 * haut * lib; rb[0] -= 150 * haut * lib }
    const lim = v => { const d = hypot(v[0], v[1]), q = d > 330 ? 330 / d : 1; return [v[0] * q, v[1] * q] }; e.m1 = e.m1 ? e.m1.map((v, i) => mel(v, lim(ra)[i], k)) : lim(ra); e.m2 = e.m2 ? e.m2.map((v, i) => mel(v, lim(rb)[i], k)) : lim(rb)
    met(brasD, 'd', bras(ep, [ep[0] + e.m1[0], ep[1] + e.m1[1]], e.h1, [60, 50, 44])); met(brasF, 'd', bras([ep[0] + 8, ep[1] - 4], [ep[0] + e.m2[0], ep[1] + e.m2[1]], e.h2, [52, 44, 38]))
    const pvx = e.fa ? H[0] + 14 : H[0] + 10, t = `translate(0 ${(e.fy + (e.hy || 0) - 20 * haut).toFixed(1)}) rotate(${e.fa.toFixed(2)} ${pvx.toFixed(1)} ${sol - (e.pivot || 0)}) translate(${pvx.toFixed(1)} ${sol}) scale(${((1 + .16 * (e.ecrase + .42 * Ti)) * (e.tour ?? 1)).toFixed(3)} ${(1 - .24 * (e.ecrase + .42 * Ti)).toFixed(3)}) translate(${(-pvx).toFixed(1)} ${-sol})`; met(fond, 'transform', t); met(devant, 'transform', t)
    const ac = mode?.quoi === 'action' ? mode : 0; met(gorge, 'r', ((ac.gorge || 0) * 74).toFixed(1)); met(gorge, 'cx', (N[0] + 62).toFixed(1)); met(gorge, 'cy', (N[1] + 26).toFixed(1)); met(tasse, 'opacity', (ac.tasse || 0).toFixed(2)); if (ac.tasse) met(tasse, 'transform', `translate(${(ep[0] + e.m1[0] + 10).toFixed(1)} ${(ep[1] + e.m1[1]).toFixed(1)}) rotate(${(ac.penche || 0).toFixed(1)}) scale(${(.6 + .55 * ac.tasse).toFixed(2)})`)
    for (const c of touffes) met(c, 'transform', `translate(${((((c.b - e.cam) % TOUR) + TOUR) % TOUR - 450).toFixed(1)} ${sol + 2})`)
    met(tout, 'transform', `translate(${(-e.cam).toFixed(1)} ${(-14 * e.secousse * abs(S(e.t * 60))).toFixed(1)})`)
  }
  // ---------- la boucle : seulement quand on le voit
  const calme = matchMedia('(prefers-reduced-motion: reduce)').matches; let avant = 0, vu = false, tourne = false
  const boucle = t => { if (!vu) { tourne = false; return } pas(min(.034, (t - avant) / 1000)); quand('image', e.cam); avant = t; requestAnimationFrame(boucle) }
  base(); dessine()
  return {
    cadre(c) { largeur = c.largeur; x = c.x; eau = c.eau ?? eau; vide = c.vide ?? vide; gauche = c.gauche ?? gauche; plante(); dessine() }, get camera() { return e.cam }, tire(k, force = 0) { e.tire = k; e.pousse = force },
    fait(nom, arg) { return new Promise(r => { if (calme) { setTimeout(r, 350); return } if (mode?.quoi === 'action') mode.fin?.(); mode = { quoi: 'action', nom, arg, t: 0, fin: r } }) }, stop() { if (mode?.quoi === 'action') { const f = mode.fin; mode = null; e.fy = 0; e.tour = 1; f?.() } },
    demarre() { if (calme) return; new IntersectionObserver(v => { vu = v[v.length - 1].isIntersecting; if (vu && !tourne) { tourne = true; requestAnimationFrame(t => { avant = t; boucle(t) }) } }, { rootMargin: '700px' }).observe(svg) },
    /** L'element `noeud` (l sur h pixels, k fois plus grand dans la scene) prend la place du dessin de la roue ; sans rien, elle revient. */
    porte(noeud, l, h, k) {
      porte = noeud ? { k, serre } : null; boite.replaceChildren(...noeud ? [noeud] : []); met(porteur, 'display', noeud ? 'inline' : 'none'); for (const x of [poly, rayons, moyeu]) met(x, 'display', noeud ? 'none' : 'inline')
      if (noeud) { met(boite, 'x', -l / 2); met(boite, 'y', -h / 2); met(boite, 'width', l); met(boite, 'height', h) } dessine()
    },
    cotes(n, premier) { this.forme(polygone(n), premier) }, teinte(c) { met(poly, 'fill', c || teinte[0]); met(poly, 'stroke', c || teinte[0]); met(rayons, 'stroke', c ? 'rgba(255,255,255,.55)' : teinte[1]) }, get etat() { return { mode: mode?.quoi, no: mode?.no, x: e.f - e.cam, X: e.X - e.cam, R: mue ? mue.R : g.R } },
    forme(points, premier) {                                                    // les coins d'une forme, son centre n'importe ou ; rend false si on ne peut pas la rouler
      let q = geometrie(points); if (!q || q.R < 40) return false; serre = 1; if (q.R > 400) { const k = serre = GRAND(q.R) / q.R; q = geometrie(points.map(p => [p[0] * k, p[1] * k])) } if (abs(q.D - g.D) < 2e-3 && abs(q.R - g.R) < 1 && q.pts.length === g.pts.length && !premier) return true
      const pire = q.D - g.D > .05 && !premier, doux_ = !premier && !calme, R0 = mue ? mue.R : g.R, noye = mode?.quoi === 'perdue' && mode.no > 1; let th = q.pose(0); if (th > PI) th -= 2 * PI; const m_ = doux_ && !seule ? change(q.pts, th, noye ? new Float64Array(NR).fill(12) : null) : null, enfle = q.R - R0, fort = enfle > 95 && q.R > R0 * 1.28; prend(q); mue = m_; e.th = th; e.rep = undefined; e.essai = 0
      if (mode?.quoi === 'perdue' && mode.no > 1) { Object.assign(e, { wy: 0, fy: 0, fa: 0, pivot: 0, moulin: 0, X: e.cam + x, f: calme ? e.cam + x - ECART : e.cam - gauche - 760, m1: null, m2: null }) } const parti = mode?.quoi === 'triste'; if (parti && !basse() && !calme) { mode = mode.no > 2 ? { quoi: 'revient', t: 0, suite: 9 } : null; e.tour = mode ? -1 : 1; oh() } else if (parti && !calme) { if (mode.no > 2) return true; mode = null } else { const chez = !mode || mode.quoi !== 'ejecte' && mode.quoi !== 'revient'; if (noye && !calme) { mode = { quoi: 'revient', t: .45, suite: 5.6 }; e.tour = 1 } else if (doux_ && fort && chez && !seule) { mode = { quoi: 'ejecte', no: 0, t: 0, force: enfle, suite: 5.6 }; oh() } else if (chez) { mode = basse() || calme || premier ? null : pire ? { quoi: 'surprise', t: 0, suite: 5.6 } : { quoi: 'suit', t: 0, suite: 5.6 }; if (pire) oh() } } if (calme) dessine(); return true
    }, get n() { return g.n }, get glisse() { return plat() }, get basse() { return basse() },
    va(s = 9) { if (calme) return; if (['surprise', 'revient', 'suit', 'ejecte'].includes(mode?.quoi)) { mode.suite = s; return } if (mode?.quoi === 'triste') return; if (mode?.quoi === 'perdue') return; e.deb = e.t; e.fin = e.t + s; acte = { nom: 'rien', t: 0, d: 1.4 } },
    fige(s, dt = 1 / 60) { e.deb = e.t; e.fin = e.t + s + 1; for (let i = 0; i < s / dt; i++) pas(dt) }, simule(s, dt = 1 / 60) { for (let i = 0; i < s / dt; i++) pas(dt) }, joue(nom, d = 1.6) { acte = { nom, t: 0, d } },
  }
}
