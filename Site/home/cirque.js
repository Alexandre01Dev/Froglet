// En equilibre sur une roue : elle avance d'un tour, et le trait qu'elle laisse derriere elle mesure ce tour. C'est ce que calcule turn(0.3).
import { pantin, el, met, mel, borne, doux } from './puppet.js'
const { sin: S, cos: C, PI, abs, max, min, exp } = Math, SOL = 800, R = 158, TOUR = 2 * PI * R
export function cirque(svg, { nombre = '1,88 m' } = {}) {
  const sol = el('g', svg), roue = el('g', svg), qui = el('g', svg), X0 = -TOUR / 2
  const regle = el('g', sol); for (let i = 0; i <= 18; i++) el('path', regle, { d: `M${X0 + TOUR * i / 18},${SOL + 24}v${i % 9 ? 13 : 26}`, stroke: '#C9D8CF', 'stroke-width': 5, 'stroke-linecap': 'round' }); const ombre = el('ellipse', sol, { cy: SOL + 12, rx: 120, ry: 11, fill: '#E4EBDD' }), trait = el('path', sol, { fill: 'none', stroke: '#138A7A', 'stroke-width': 13, 'stroke-linecap': 'round' }), mesure = el('text', sol, { y: SOL + 112, 'text-anchor': 'middle', fill: '#15261D', 'font-size': 62, 'font-weight': 850, 'font-family': 'Nunito, sans-serif', opacity: 0 }); mesure.textContent = nombre
  el('circle', roue, { r: R, fill: '#138A7A' }); el('circle', roue, { r: R - 26, fill: 'none', stroke: '#45B7A6', 'stroke-width': 9 }); for (let i = 0; i < 12; i++) { const a = i * PI / 6; if (i % 6 === 0 || i % 6 === 1 || i % 6 === 5) continue; el('path', roue, { d: `M${(R - 60) * C(a)},${(R - 60) * S(a)}L${(R - 40) * C(a)},${(R - 40) * S(a)}`, stroke: '#45B7A6', 'stroke-width': 10, 'stroke-linecap': 'round' }) }
  const nom = el('text', roue, { y: 19, 'text-anchor': 'middle', fill: '#fff', 'font-size': 58, 'font-weight': 900, 'font-family': 'Nunito, sans-serif' }), p = pantin(qui, { sol: 0 })
  let t = 0, u = 0, sens = 1, etat = 'pause', q = 0, x = X0, th = 0, saut = 0, suivant = null, ph = 0, avant = X0, v = 0, taille = 1, depart = X0
  function image(dt) {
    t += dt; q += dt
    if (etat === 'pause') { if (suivant) { etat = 'change'; q = 0; depart = x } else if (q > 1.5) { etat = 'roule'; q = 0 } }
    else if (etat === 'roule') { const z = min(1, q / 2.9), e = z < .5 ? 2 * z * z : 1 - 2 * (1 - z) * (1 - z); x = sens > 0 ? X0 + TOUR * e : X0 + TOUR * (1 - e); th = (x - X0) / R; if (z >= 1) { etat = 'pause'; q = 0; sens = -sens } if (suivant) { etat = 'change'; q = 0; depart = x } }
    else { const z = min(1, q / .95); saut = 175 * 4 * z * (1 - z); taille = abs(C(PI * min(1, z * 1.25))); if (z > .4 && suivant) { nom.textContent = suivant; met(nom, 'font-size', suivant.length > 5 ? 56 : 66); suivant = null; sens = 1 } x = mel(depart, X0, doux(z)); th = (x - X0) / R; if (z >= 1) { saut = 0; taille = 1; p.P.ec = .9; etat = 'pause'; q = .4 } }
    v = mel(v, (x - avant) / dt, 1 - exp(-dt * 12)); avant = x; ph += abs(v) * dt / 120
    // il trottine sur la roue pour rester en haut, les bras ecartes
    const allure = borne(abs(v) / 420, 0, 1), o = S(t * 2.1) * 5 + S(t * 5.3) * 2, pas = k => { const a = 2 * PI * (ph + k); return [mel(k ? -34 : 40, 46 * C(a), allure), max(0, S(a)) * 62 * allure + (k ? 0 : 0)] }, [a1, b1] = pas(0), [a2, b2] = pas(.5), air = saut > 20
    p.vers({ x, hx: 6 * S(t * 2.1), hh: 218 - 14 * allure - 12 * abs(S(t * 2.1)), lean: -v / 62 + o, cb: -o * 2, tete: 2 - o * .8 + (etat === 'change' ? -8 : 0), p1x: air ? 70 : a1, p1y: air ? 44 : b1, p2x: air ? -80 : a2, p2y: air ? 50 : b2, m1x: 212, m1y: -26 - o * 7 - (air ? 120 : 0), h1: .1, m2x: -196, m2y: -18 + o * 7 - (air ? 120 : 0), h2: -.1, px: etat === 'pause' ? (q < .8 ? -15 : 6) : borne(v / 40, -14, 14), py: allure > .3 ? 13 : 0, ir: air ? 1.15 : 1 }, dt, { _: 18, x: 200 })
    p.pas(dt); met(qui, 'transform', `translate(0 ${(SOL - 2 * R + 6 - saut).toFixed(1)})`); met(roue, 'transform', `translate(${x.toFixed(1)} ${SOL - R}) rotate(${(th * 180 / PI).toFixed(2)}) scale(${taille.toFixed(3)} 1)`); met(ombre, 'cx', x.toFixed(1)); met(trait, 'd', `M${X0},${SOL + 5}H${max(X0 + .1, x).toFixed(1)}`); const fini = borne((x - X0) / TOUR * 12 - 11, 0, 1); met(mesure, 'opacity', fini.toFixed(2)); met(mesure, 'x', 0)
  }
  const cadre = l => svg.setAttribute('viewBox', `${-l / 2} -390 ${l} 1320`); cadre(1560); nom.textContent = 'Rust'; met(nom, 'font-size', 66); image(.001)
  const calme = matchMedia('(prefers-reduced-motion: reduce)').matches; let av = 0, vu = false, marche = false; const boucle = w => { if (!vu) { marche = false; return } image(min(.034, (w - av) / 1000 || .016)); av = w; requestAnimationFrame(boucle) }
  return { cadre, langage(n) { if (calme) nom.textContent = n; else suivant = n }, tire: (a, f) => p.tire(a, f), fige(s) { for (let i = 0; i < s * 60; i++) image(1 / 60) }, demarre() { if (calme) return; new IntersectionObserver(e => { vu = e[e.length - 1].isIntersecting; if (vu && !marche) { marche = true; requestAnimationFrame(w => { av = w; boucle(w) }) } }, { rootMargin: '150px' }).observe(svg) } }
}
