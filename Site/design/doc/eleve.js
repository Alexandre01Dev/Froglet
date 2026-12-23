// Celle qui regarde votre exercice : elle attend, elle hesite avec vous, et elle saute de joie quand c'est juste.
import { pantin, el, met, borne } from '../accueil/pantin.js?v=47'
const { sin: S, cos: C, PI, abs, min, max, random: alea } = Math
export function eleve(svg) {
  const sol = el('ellipse', svg, { cy: 808, rx: 96, ry: 13, fill: '#E4EBDD' }), qui = el('g', svg), conf = el('g', svg), p = pantin(qui, { sol: 800 }); svg.setAttribute('viewBox', '-430 -80 860 900'); let t = 0, h = 9, etat = 'attend'
  function image(dt) {
    t += dt; h += dt; const w = S(t * 1.6); let v = { x: 60, y: 0, hh: 238 - 5 * w, lean: 4 + w, tete: 8 + 2 * w, m1x: 96, m1y: 120, h1: .14, m2x: -52, m2y: 168, h2: -.1, p1x: 58, p2x: -46, p1y: 0, p2y: 0, px: 4, py: 14, ferme: 0, ir: 1, sx: -1 }, k = 9
    if (etat === 'juste' && h < 3.4) { const z = (h * 1.5) % 1, a = h < 2.6 ? 4 * z * (1 - z) : 0; v = { ...v, y: -170 * a, direct: 1, hh: a > .05 ? 236 : 200, lean: 0, tete: -11, m1x: 190, m1y: -170, m2x: -180, m2y: -180, p1x: 70 + 60 * a, p2x: -60 - 60 * a, p1y: 40 * a, p2y: 40 * a, py: -8, ferme: h > 1 ? 1 : 0 }; k = { _: 22, y: 200 } }
    else if (etat === 'faux' && h < 2.4) v = { ...v, tete: 4 + 9 * S(h * 9) * max(0, 1 - h / 1.4), m1x: 170, m1y: 20, h1: -.14, m2x: -150, m2y: 20, h2: .14, px: h > 1 ? 4 : -15, py: 3 }
    else if (etat === 'pense' || etat === 'faux') v = { ...v, m1x: 58, m1y: -104 + 5 * S(t * 7), h1: .34, tete: 3 + 2 * w, px: S(t * .8) > 0 ? 12 : 3, py: S(t * .8) > 0 ? -13 : 13 }
    const { direct, ...c } = v; p.vers(c, dt, k); p.pas(dt); met(sol, 'cx', 60); met(sol, 'rx', (96 + p.P.y * .2).toFixed(1))
    for (const e of [...conf.childNodes]) { const q = e.v; q[4] += dt; q[3] += 700 * dt; q[2] *= 1 - dt * 1.2; q[0] += q[2] * dt; q[1] += q[3] * dt; const z = q[4] / 1.8; if (z > 1) { e.remove(); continue } met(e, 'transform', `translate(${q[0].toFixed(1)} ${q[1].toFixed(1)}) rotate(${(q[4] * 340 + q[5] * 60).toFixed(0)})`); met(e, 'opacity', (1 - z * z).toFixed(2)) }
  }
  image(.001); for (let i = 0; i < 50; i++) image(1 / 60)
  const calme = matchMedia('(prefers-reduced-motion: reduce)').matches; let av = 0, vu = false, marche = false; const b = q => { if (!vu) { marche = false; return } image(min(.034, (q - av) / 1000 || .016)); av = q; requestAnimationFrame(b) }
  if (!calme) new IntersectionObserver(e => { vu = e[e.length - 1].isIntersecting; if (vu && !marche) { marche = true; requestAnimationFrame(q => { av = q; b(q) }) } }).observe(svg)
  return { est(n) { if (n === etat && n !== 'juste') return; etat = n; h = 0; if (n === 'juste' && !calme) for (let i = 0; i < 26; i++) { const a = -PI / 2 + (alea() - .5) * 2.2, f = 380 + 480 * alea(), e = el('rect', conf, { x: -11, y: -11, width: 22, height: 22, rx: 5, fill: ['#FFD25A', '#FF6F61', '#138A7A', '#86C440'][i % 4] }); e.v = [60, 300, C(a) * f, S(a) * f, 0, alea() * 6] } } }
}
