// A l'affut : accroupie au bord de la fenetre, la grenouille suit les noms des yeux. On en choisit un, elle l'attrape d'un coup de langue.
import { pantin, el, met, mel, borne, doux, LANGUE } from './pantin.js'
const { sin: S, cos: C, PI, abs, max, min, exp, hypot, atan2 } = Math
export const TAPIE = { x: 0, hx: 0, hh: 74, lean: 46, cb: -32, p1x: 80, p1y: 0, g1: 1, p2x: -16, p2y: 0, g2: 1, h1: .16, h2: .12, ir: 1 }, MAINS = [298, 238], SORT = .13, COLLE = .05, RENTRE = .22, ARME = .09
export function affut(svg, calque, { place = 330, echelle = .33 } = {}) {
  const ombre = el('ellipse', svg, { cy: 803, ry: 9, fill: '#0F5C50', opacity: 0 }), p = pantin(svg, { gueule: true }), lan = el('path', calque, { fill: 'none', stroke: LANGUE, 'stroke-width': 11, 'stroke-linecap': 'round' }), bout = el('ellipse', calque, { fill: LANGUE }), mot = el('text', calque, { 'text-anchor': 'middle', 'dominant-baseline': 'central', 'font-family': 'Nunito, sans-serif', 'font-weight': 800, fill: '#138A7A' })
  let t = 0, q = 9, proie = null, avale = null, vue = null, gorge = 9, haut = 0
  const boite = () => calque.getBoundingClientRect(), centre = e => { const r = e.getBoundingClientRect(), b = boite(); return [r.left + r.width / 2 - b.left, r.top + r.height / 2 - b.top] }
  const ecran = ([x, y]) => { const r = svg.getBoundingClientRect(), b = boite(); return [r.left - b.left + (x + place) * echelle, r.bottom - b.top - (806 - y) * echelle] }
  function cadre(l, h) { svg.setAttribute('viewBox', `${-place} ${806 - h / echelle} ${l / echelle} ${h / echelle}`) }
  function cache() { met(lan, 'd', 'M0,0'); met(lan, 'opacity', 0); met(bout, 'opacity', 0); met(mot, 'opacity', 0) }
  function fini() { const f = avale; avale = null; if (proie) proie.style.opacity = ''; proie = null; f?.() }
  function image(dt) {
    t += dt; q += dt; gorge += dt; const T = ARME + SORT + COLLE + RENTRE, chasse = !!proie, but = proie || vue
    let deg = -8 + 3 * S(t * .7), loin = 0, oeil = [6 + 8 * S(t * .43), -2 + 5 * S(t * .61)]
    if (but?.isConnected) { const c = centre(but), m = ecran(p.ici(420, 190)), a = atan2(c[1] - m[1], c[0] - m[0]); deg = a * 180 / PI; loin = 1; oeil = [15 * C(a), 15 * S(a)] }
    const vise = borne(deg + 11 - TAPIE.lean * .3, -52, 14), ouvre = chasse ? (q < ARME + SORT + COLLE + RENTRE * .86 ? 1 : 0) : 0, elan = chasse && q < ARME ? 1 : 0, avaleT = borne(1 - gorge / .5, 0, 1)
    p.vers({ ...TAPIE, lean: TAPIE.lean - 7 * elan + (chasse && !elan ? 9 : 0) + .8 * S(t * 1.7) + 4 * avaleT, hh: TAPIE.hh - 14 * elan + (chasse && !elan ? 16 : 0) + 2.5 * S(t * 1.7), tete: chasse ? vise - 6 * elan : mel(-12, vise, .55 * loin), gueule: ouvre, px: oeil[0], py: oeil[1], ferme: gorge < .26 ? 1 : 0, ir: chasse ? 1.16 : vue ? 1.07 : 1, cb: TAPIE.cb - 16 * S(PI * borne(gorge / .42, 0, 1)) }, dt, { _: 13, gueule: 42, tete: chasse ? 30 : 9, lean: chasse ? 26 : 10, px: 20, py: 20, ferme: 60, ir: 18 })
    { const L = p.P.lean * PI / 180, ex = p.P.hx + 270 * S(L) - 2, ey = -p.P.hh - 270 * C(L) + 102; p.P.m1x = MAINS[0] - ex; p.P.m2x = MAINS[1] - ex; p.P.m1y = -ey + 4; p.P.m2y = -ey - 4 }   // les mains restent posees
    p.pas(dt); met(ombre, 'cx', 60); met(ombre, 'rx', 150)
    if (!chasse) return
    if (q >= T) { cache(); gorge = 0; p.P.ec = .55; fini(); return }
    const m = ecran(p.bouche), c = centre(proie); let e, porte = false; if (q < ARME) e = 0; else if (q < ARME + SORT) { const z = (q - ARME) / SORT; e = 1 - (1 - z) ** 3 } else if (q < ARME + SORT + COLLE) { e = 1; porte = true } else { const z = (q - ARME - SORT - COLLE) / RENTRE; e = 1 - z * z * (.35 + .65 * z); porte = true }
    if (!e) { cache(); return } const P = [mel(m[0], c[0], e), mel(m[1], c[1], e)], d = [c[0] - m[0], c[1] - m[1]], L = hypot(...d) || 1, no = [-d[1] / L, d[0] / L], pli = (porte ? -1 : 1) * 34 * (1 - e) * S(PI * e) + (porte && e < 1 ? 16 * S(q * 60) * (1 - e) : 0), k = [mel(m[0], P[0], .5) + no[0] * pli, mel(m[1], P[1], .5) + no[1] * pli]
    met(lan, 'opacity', 1); met(lan, 'd', `M${m}Q${k} ${P}`); met(bout, 'opacity', 1); const a = atan2(P[1] - k[1], P[0] - k[0]) * 180 / PI, plat = porte && e === 1 ? 1 : 0; met(bout, 'rx', 11 - 4 * plat); met(bout, 'ry', 9.5 + 6 * plat); met(bout, 'transform', `translate(${P}) rotate(${a.toFixed(1)})`)
    if (porte) { proie.style.opacity = 0; const g = mel(.35, 1, min(1, e * 1.5)); met(mot, 'opacity', 1); met(mot, 'transform', `translate(${P}) rotate(${((1 - e) * -14).toFixed(1)}) scale(${g.toFixed(3)} ${(g * (1 - .22 * plat)).toFixed(3)})`) }
  }
  const calme = matchMedia('(prefers-reduced-motion: reduce)').matches; let av = 0, vu = false, marche = false; const boucle = w => { if (!vu) { marche = false; fini(); cache(); return } image(borne((w - av) / 1000, .004, .034)); av = w; requestAnimationFrame(boucle) }
  cache(); for (let i = 0; i < 60; i++) image(1 / 60)
  return {
    cadre, image, pantin: p, tire: (a, f) => p.tire(a, f), regarde(e) { vue = e },
    attrape(e, fait) { fini(); if (calme || !vu) { fait(); return } mot.textContent = e.textContent; met(mot, 'font-size', getComputedStyle(e).fontSize); proie = e; avale = fait; q = 0 },
    force(e, fait) { fini(); mot.textContent = e.textContent; met(mot, 'font-size', getComputedStyle(e).fontSize); proie = e; avale = fait; q = 0 },
    demarre() { if (calme) return; new IntersectionObserver(e => { vu = e[e.length - 1].isIntersecting; if (vu && !marche) { marche = true; requestAnimationFrame(w => { av = w; boucle(w) }) } }, { rootMargin: '150px' }).observe(svg) },
  }
}
