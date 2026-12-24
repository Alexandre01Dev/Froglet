// La grenouille de trois quarts, tout entiere en articulations : hanche, dos, tete, deux jambes, deux bras. On lui donne une pose, elle y va en douceur.
import { lisse, bras, genou } from './marche.js'
const NS = 'http://www.w3.org/2000/svg', { sin: S, cos: C, PI, abs, max, min, exp, hypot } = Math
export const el = (n, p, a = {}) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p?.append(e); return e }
export const met = (e, k, v) => e.setAttribute(k, v), mel = (a, b, t) => a + (b - a) * t, borne = (x, a, b) => max(a, min(b, x)), doux = t => t * t * (3 - 2 * t), vers = (a, b, dt, k) => mel(a, b, 1 - exp(-dt * k))
let numero = 0; const BORD = '#5B9A28', G = '#86C440', G2 = '#6FAE33', JAUNE = '#FFD25A', PUP = '#173D2B'
export const TETE = 'M84,300 C90,262 100,225 112,186 C123,142 140,123 176,121 L540,112 C574,111 583,132 560,152 C492,210 332,274 210,316 C188,324 150,330 118,322 C92,314 86,290 84,300 Z'
export const MENTON = 'M188,290 C300,256 462,190 530,136 C554,128 560,146 540,157 C474,208 330,275 212,311 C194,314 178,300 188,290 Z', CHARN = [200, 306]; export const LANGUE = '#FF6F61'
export const DEBOUT = { x: 0, y: 0, hx: 0, hh: 240, lean: 2, cb: 0, tete: 2, px: 6, py: 0, ir: 1, ferme: 0, p1x: 60, p1y: 0, g1: 1, p2x: -46, p2y: 0, g2: 1, m1x: 60, m1y: 178, h1: .08, c1: 0, m2x: -52, m2y: 174, h2: -.08, c2: 0, rot: 0, sx: 1, ec: 0, gueule: 0 }
export function pantin(svg, { sol = 800, casque = false, deuxYeux = true, gueule = false } = {}) {
  const tout = el('g', svg), derriere = el('g', tout), brasF = el('path', tout, { fill: G2 }), jambeF = el('path', tout, { fill: G2 }), objetF = el('g', tout), corps = el('path', tout, { fill: G }), tete = el('g', tout)
  const loin = el('g', tete, deuxYeux ? {} : { display: 'none' }); el('circle', loin, { cx: 338, cy: 118, r: 50, fill: JAUNE }); const pupF = el('g', loin); el('rect', pupF, { x: -21, y: -21, width: 42, height: 42, rx: 7, fill: PUP }); el('circle', pupF, { cx: 10, cy: -10, r: 6.5, fill: '#fff' }); const loinF = el('circle', tete, { cx: 338, cy: 118, r: 49, fill: G, opacity: 0 })
  const palais = gueule && el('path', tete, { fill: '#B8443B' }), base = gueule && el('path', tete, { fill: 'none', stroke: LANGUE, 'stroke-width': 36, 'stroke-linecap': 'round' }), menton = gueule && el('path', tete, { d: MENTON, fill: G })
  el('path', tete, { d: TETE, fill: G }); const oeil = el('g', tete), iris = el('circle', oeil, { cx: 258, cy: 142, r: 62, fill: JAUNE }), pup = el('g', oeil); el('rect', pup, { x: -27, y: -27, width: 54, height: 54, rx: 8, fill: PUP }); el('circle', pup, { cx: 13, cy: -13, r: 8.5, fill: '#fff' })
  const ferme = el('g', tete, { opacity: 0 }); el('circle', ferme, { cx: 258, cy: 142, r: 61, fill: G }); el('path', ferme, { d: 'M224,140C238,166 278,166 292,140', fill: 'none', stroke: PUP, 'stroke-width': 11, 'stroke-linecap': 'round' })
  if (casque) { el('path', tete, { d: 'M146,236C112,176 130,104 204,92', fill: 'none', stroke: '#FF6F61', 'stroke-width': 24, 'stroke-linecap': 'round' }); el('circle', tete, { cx: 150, cy: 240, r: 45, fill: '#FF6F61' }); el('circle', tete, { cx: 150, cy: 240, r: 24, fill: '#E2574A' }) }
  const surTete = el('g', tete), objet = el('g', tout), defs = el('defs', tout), nom = 'bord' + ++numero, coupe = el('path', el('clipPath', defs, { id: nom + 'c' })), fondu = el('linearGradient', defs, { id: nom + 'g', gradientUnits: 'userSpaceOnUse' }), bord = el('path', el('g', tout, { 'clip-path': `url(#${nom}c)` }), { fill: 'none', stroke: `url(#${nom}g)`, 'stroke-width': 17, 'stroke-linejoin': 'round' }), brasD = el('path', tout, { fill: G }), devant = el('g', tout)
  for (const [o, a] of [[0, 0], [.16, .85], [.3, 1]]) el('stop', fondu, { offset: o, 'stop-color': BORD, 'stop-opacity': a })   // le bras de devant a un bord la ou il passe sur le corps, et l'epaule reste fondue
  const P = { ...DEBOUT }; let cil = 2, tir = 0, saut = 0, vs = 0
  const membre = (a, b, h, c, W, l = 118) => { if (c < .5) return bras(a, b, h, W); const [k, m] = genou(a, b, l); return lisse([a, [(a[0] + k[0]) / 2, (a[1] + k[1]) / 2], k, [(m[0] + k[0]) / 2, (m[1] + k[1]) / 2], m], [W[0], W[0], W[1], W[1], W[2]], 7) }
  const pli = (H, F, g, l) => { const [k, b] = genou(H, F, l), d = [(H[0] + b[0]) / 2, (H[1] + b[1]) / 2], k2 = [d[0] + (k[0] - d[0]) * g, d[1] + (k[1] - d[1]) * g]; return [[(H[0] + b[0]) / 4 + k2[0] / 2, (H[1] + b[1]) / 4 + k2[1] / 2], b] }
  let mains = [[0, 0], [0, 0]], tp = [0, 0], siege = 0, bouche = [530, 160]
  function dessine() {
    const L = P.lean * PI / 180, bas = max(0, tir), haut = max(0, -tir), hh = P.hh - 70 * bas, H = [P.hx, sol - 17 - hh], T = 270, N = [H[0] + T * S(L), H[1] - T * C(L)], dos = [(H[0] + N[0]) / 2 - 8 + P.cb, (H[1] + N[1]) / 2]
    const f1 = [P.p1x, sol - 17 - P.p1y], f2 = [P.p2x, sol - 17 - P.p2y]
    met(jambeF, 'd', lisse([[dos[0] + 8, dos[1] + 52], [H[0] + 4, H[1] - 6], ...pli([H[0] + 2, H[1]], f2, P.g2, 123)], [54, 60, 46, 34])); met(corps, 'd', lisse([[N[0] + 46, N[1] - 104], [N[0] + 14, N[1] - 48], [N[0] - 2, N[1] + 12], dos, H, ...pli(H, f1, P.g1, 123)], [112, 108, 98, 86, 72, 50, 36]))
    met(tete, 'transform', `translate(${(N[0] - 128).toFixed(1)} ${(N[1] - 298).toFixed(1)}) rotate(${(P.tete + P.lean * .3 + 24 * bas - 12 * haut).toFixed(2)} 135 285)`); const f = P.ferme > .5 || cil < 0 && P.ir < 1.1; met(oeil, 'opacity', f ? 0 : 1); met(ferme, 'opacity', f ? 1 : 0); met(loin, 'opacity', f ? 0 : 1); met(loinF, 'opacity', f && deuxYeux ? 1 : 0); met(iris, 'r', (62 * P.ir).toFixed(1))
    if (gueule) { const a = 25 * P.gueule * PI / 180, q = (x, y) => [CHARN[0] + (x - CHARN[0]) * C(a) - (y - CHARN[1]) * S(a), CHARN[1] + (x - CHARN[0]) * S(a) + (y - CHARN[1]) * C(a)], b = q(540, 158), m = q(330, 246), l = [(526 + b[0]) / 2 - 14, (150 + b[1]) / 2 + 8]; met(menton, 'transform', `rotate(${(25 * P.gueule).toFixed(2)} ${CHARN})`); met(palais, 'd', `M200,300L540,136Q${mel(536, 330, .55)},${mel(134, 240, .55) + 20 * P.gueule} ${b}L${m}Z`); met(base, 'd', `M262,272Q${(262 + l[0]) / 2},${(272 + l[1]) / 2 - 6} ${l}`); met(base, 'opacity', P.gueule > .12 ? 1 : 0); bouche = l }
    const py = borne(P.py + 16 * tir, -18, 18); met(pup, 'transform', `translate(${(274 + P.px).toFixed(1)} ${(143 + py).toFixed(1)})`); met(pupF, 'transform', `translate(${(350 + P.px * .8).toFixed(1)} ${(116 + py * .7).toFixed(1)})`)
    const ep = [N[0] - 2, N[1] + 102], a = [ep[0] + P.m1x, ep[1] + P.m1y - 150 * haut + 40 * bas], b = [ep[0] + P.m2x, ep[1] + P.m2y - 150 * haut + 40 * bas]; const dB = membre(ep, a, P.h1, P.c1, [58, 49, 42]); met(brasD, 'd', dB); met(bord, 'd', dB); met(coupe, 'd', corps.getAttribute('d')); met(fondu, 'x1', ep[0].toFixed(1)); met(fondu, 'y1', ep[1].toFixed(1)); met(fondu, 'x2', a[0].toFixed(1)); met(fondu, 'y2', a[1].toFixed(1)); met(brasF, 'd', membre([ep[0] + 10, ep[1] - 4], b, P.h2, P.c2, [51, 43, 37])); mains = [a, b]; tp = N; siege = P.y + saut - 16 * haut + sol + (H[1] - sol) * (1 - .22 * P.ec)
    met(tout, 'transform', `translate(${P.x.toFixed(1)} ${(P.y + saut - 16 * haut).toFixed(1)}) translate(0 ${sol}) rotate(${P.rot.toFixed(2)} 0 -400) scale(${((1 + .16 * P.ec) * P.sx).toFixed(3)} ${(1 - .22 * P.ec).toFixed(3)}) translate(0 ${-sol})`)
  }
  dessine()
  return {
    P, devant, derriere, objet, objetF, surTete, tout, dessine, get mains() { return mains }, get cou() { return tp }, get siege() { return siege }, get bouche() { return this.ici(...bouche) },   // la hauteur de la hanche dans la scene, ecrasement et saut compris
   
    ici(xt, yt) { const r = (P.tete + P.lean * .3) * PI / 180, dx = xt - 135, dy = yt - 285, X = 135 + dx * C(r) - dy * S(r) + tp[0] - 128, Y = 285 + dx * S(r) + dy * C(r) + tp[1] - 298; return [P.x + X * P.sx, P.y + saut + Y] },   // un point de la tete, dans la scene
    dehors: q => [P.x + q[0] * P.sx, P.y + saut + q[1]],
    vers(cible, dt, k = 14) { for (const c in cible) P[c] = vers(P[c], cible[c], dt, typeof k === 'number' ? k : k[c] ?? k._ ?? 14) },
    pas(dt) { P.ec *= exp(-dt * 9); cil -= dt; if (cil < -.12) cil = Math.random() < .25 ? .16 : 1.5 + 2.6 * Math.random(); if (vs || saut) { vs += 6200 * dt; saut += vs * dt; if (saut >= 0) { if (vs > 500) P.ec = min(1, vs / 1900); saut = vs = 0 } } dessine() },
    tire(k, force = 0) { tir = borne(k, -1, 1); if (force < -260 && !saut) vs = max(-1700, force * .85) }, get enLair() { return saut < -4 },
  }
}
