// Lying in wait. The frog sits on the edge of the window and follows the names with her eyes; choose one, and her tongue
// brings it back. She is built from joints: the hands and the feet stay on the ground, the rest follows.
import { lisse as tube, bras as limb } from './marche.js'
import { el, met as set, mel as mix, borne as clamp, LANGUE as TONGUE, TETE as HEAD, MENTON as CHIN, CHARN as HINGE } from './pantin.js'
const { sin: S, cos: C, PI, max, min, hypot, atan2, exp } = Math
const G = '#86C440', FAR = '#6FAE33', EDGE = '#5B9A28', YELLOW = '#FFD25A', PUPIL = '#173D2B', GROUND = 800
const AIM = .09, OUT = .13, STICK = .05, BACK = .22          // the four times of a catch, in seconds
let count = 0
const near = (a, b, dt, k) => mix(a, b, 1 - exp(-dt * k))
/** A hand or a foot flat on the ground: a palm and three fingers with round tips. */
const paw = (x, y, s, spread) => [[1, -9], [.8, 4], [.46, 11]].map(([a, b]) => { const tx = x + spread * a, ty = y + b * s, r = (11.5 * s).toFixed(1); return tube([[x - 12 * s, y - 14 * s], [x + spread * a * .5, y - 12 * s + b * .5], [tx, ty]], [36 * s, 17 * s, 13 * s], 5) + `M${(tx - r).toFixed(1)},${ty.toFixed(1)}a${r},${r} 0 1 0 ${2 * r},0a${r},${r} 0 1 0 ${-2 * r},0Z` }).join('')

export function figure(svg) {
  const id = 'amb' + ++count, all = el('g', svg), defs = el('defs', all), clips = {}
  const shadow = el('ellipse', all, { cx: 110, cy: GROUND + 2, rx: 250, ry: 10, fill: '#0F5C50', opacity: .09 })
  const part = (fill, p = all) => el('path', p, { fill, 'stroke-linejoin': 'round' })
  // a line where one part passes over another: seen only inside the part below
  let seams = 0; const seam = (under, from = .12, to = .5) => {                   // it fades in from the joint, as a fold of skin does
    if (!clips[under]) clips[under] = el('path', el('clipPath', defs, { id: id + under })); const n = id + 'f' + ++seams, fade = el('linearGradient', defs, { id: n, gradientUnits: 'userSpaceOnUse' }); for (const [o, a] of [[0, 0], [from, 0], [to, 1]]) el('stop', fade, { offset: o, 'stop-color': EDGE, 'stop-opacity': a })
    const line = el('path', el('g', all, { 'clip-path': `url(#${id}${under})` }), { fill: 'none', stroke: `url(#${n})`, 'stroke-width': 12, 'stroke-linejoin': 'round' }); return (d, a, b) => { set(line, 'd', d); if (a) { set(fade, 'x1', a[0]); set(fade, 'y1', a[1]); set(fade, 'x2', b[0]); set(fade, 'y2', b[1]) } } }
  const legF = part(FAR), armF = part(FAR), body = part(G)
  const head = el('g', all), eyeF = el('g', head); el('circle', eyeF, { cx: 338, cy: 118, r: 50, fill: YELLOW }); const pupF = el('g', eyeF); el('rect', pupF, { x: -21, y: -21, width: 42, height: 42, rx: 7, fill: PUPIL }); el('circle', pupF, { cx: 10, cy: -10, r: 6.5, fill: '#fff' }); const lidF = el('circle', head, { cx: 338, cy: 118, r: 49, fill: G, opacity: 0 })
  const throat = el('path', head, { fill: G }), palate = el('path', head, { fill: '#B8443B' }), root = el('path', head, { fill: 'none', stroke: TONGUE, 'stroke-width': 36, 'stroke-linecap': 'round' }), chin = el('path', head, { d: CHIN, fill: G })
  el('path', head, { d: HEAD, fill: G }); const eye = el('g', head), iris = el('circle', eye, { cx: 258, cy: 142, r: 62, fill: YELLOW }), pup = el('g', eye); el('rect', pup, { x: -27, y: -27, width: 54, height: 54, rx: 8, fill: PUPIL }); el('circle', pup, { cx: 13, cy: -13, r: 8.5, fill: '#fff' })
  const lid = el('g', head, { opacity: 0 }); el('circle', lid, { cx: 258, cy: 142, r: 61, fill: G }); el('path', lid, { d: 'M224,140C238,166 278,166 292,140', fill: 'none', stroke: PUPIL, 'stroke-width': 11, 'stroke-linecap': 'round' })
  const shinSeam = seam('body', 0, .01), shin = part(G), footSeam = seam('shin', 0, .01), foot = part(G), thighSeamLow = seam('shin', 0, .3), thighSeam = seam('body', .16, .62), thigh = part(G), armSeam = seam('body', .1, .42), arm = part(G)
  const P = { rise: 0, dx: 0, tilt: -10, mouth: 0, px: 6, py: 0, iris: 1, shut: 0, breath: 0, gulp: 0 }; let blink = 2, mouthAt = [530, 160], N = [0, 0], turn = 0
  function draw() {
    const r = P.rise, b = P.breath, H = [-28 + 26 * r, 702 - 34 * r], K = [138 + 18 * r, 648 - 40 * r]
    N = [214 + 40 * r + P.dx, 548 - 34 * r - 4 * b]
    const at = (t, x, y) => [mix(N[0], H[0], t) + x, mix(N[1], H[1], t) + y]
    const dBody = tube([[N[0] + 34, N[1] - 92], [N[0] + 18, N[1] - 16], at(.40, 6, 6), at(.76, 2, 0), [H[0] - 16, H[1] + 10]], [88, 134, 170 + 7 * b, 178 + 5 * b, 138], 14); set(body, 'd', dBody); set(clips.body, 'd', dBody)
    // the hind leg, folded: hip at the back, knee up in front, heel back under the hip, and a long foot
    const heel = [-46, GROUND - 26], ball = [96, GROUND - 12]
    const dShin = tube([K, [mix(K[0], heel[0], .5) + 4, mix(K[1], heel[1], .5) + 14], heel], [70, 58, 46], 8); set(shin, 'd', dShin); set(clips.shin, 'd', dShin); shinSeam(dShin, K, heel)
    const dFoot = tube([heel, [22, GROUND - 17], ball], [46, 34, 34], 7) + paw(ball[0], GROUND - 9, 1, 92); set(foot, 'd', dFoot); footSeam(dFoot, heel, ball)
    const hip = [H[0] - 4, H[1] + 4], dThigh = tube([hip, [mix(H[0], K[0], .5) + 2, mix(H[1], K[1], .5) - 6], K], [150, 126, 76], 10); set(thigh, 'd', dThigh); thighSeam(dThigh, hip, K); thighSeamLow(dThigh, hip, K)
    set(legF, 'd', tube([[K[0] + 42, K[1] + 20], [mix(K[0] + 42, 16, .5), 742], [16, GROUND - 28]], [72, 54, 42], 6) + tube([[16, GROUND - 28], [92, GROUND - 20], [158, GROUND - 16]], [42, 34, 32], 5) + paw(158, GROUND - 13, .94, 88))
    const sh = [N[0] - 2, N[1] + 58], hand = [252, GROUND - 18], shF = [N[0] + 44, N[1] + 44], handF = [356, GROUND - 20]
    const dArm = limb(sh, hand, .15 + .05 * r, [80, 52, 38]) + paw(hand[0], GROUND - 9, .96, 78); set(arm, 'd', dArm); armSeam(dArm, sh, hand)
    set(armF, 'd', limb(shF, handF, .12 + .05 * r, [66, 46, 34]) + paw(handF[0], GROUND - 12, .9, 72))
    turn = P.tilt; set(head, 'transform', `translate(${(N[0] - 128).toFixed(1)} ${(N[1] - 298).toFixed(1)}) rotate(${turn.toFixed(2)} 135 285)`)
    const shut = P.shut > .5 || blink < 0; set(eye, 'opacity', shut ? 0 : 1); set(lid, 'opacity', shut ? 1 : 0); set(eyeF, 'opacity', shut ? 0 : 1); set(lidF, 'opacity', shut ? 1 : 0); set(iris, 'r', (62 * P.iris).toFixed(1)); set(pup, 'transform', `translate(${(274 + P.px).toFixed(1)} ${(143 + P.py).toFixed(1)})`); set(pupF, 'transform', `translate(${(350 + P.px * .8).toFixed(1)} ${(116 + P.py * .7).toFixed(1)})`)
    // the mouth: the chin turns around its hinge
    const m = P.mouth, a = 25 * m * PI / 180, q = (x, y) => [HINGE[0] + (x - HINGE[0]) * C(a) - (y - HINGE[1]) * S(a), HINGE[1] + (x - HINGE[0]) * S(a) + (y - HINGE[1]) * C(a)], e = q(540, 158), f = q(330, 246), l = [(526 + e[0]) / 2 - 14, (150 + e[1]) / 2 + 8]
    set(chin, 'transform', `rotate(${(25 * m).toFixed(2)} ${HINGE})`); set(palate, 'd', `M200,300L540,136Q${mix(536, 330, .55)},${mix(134, 240, .55) + 20 * m} ${e}L${f}Z`); set(root, 'd', `M262,272Q${(262 + l[0]) / 2},${(272 + l[1]) / 2 - 6} ${l}`); set(root, 'opacity', m > .12 ? 1 : 0); mouthAt = l
    // the throat swells as she breathes, and when she swallows
    const g = 14 + 9 * b + 34 * P.gulp; set(throat, 'd', `M96,300C120,${330 + g} 190,${342 + g} 262,300C300,284 240,250 180,262Z`)
  }
  const point = (x, y) => { const a = turn * PI / 180, dx = x - 135, dy = y - 285; return [135 + dx * C(a) - dy * S(a) + N[0] - 128, 285 + dx * S(a) + dy * C(a) + N[1] - 298] }
  draw()
  return { P, draw, all, shadow, point, get mouth() { return point(...mouthAt) }, step(dt) { blink -= dt; if (blink < -.12) blink = Math.random() < .25 ? .16 : 1.6 + 2.8 * Math.random(); draw() }, to(t, dt, k = 12) { for (const c in t) P[c] = near(P[c], t[c], dt, typeof k === 'number' ? k : k[c] ?? k._) } }
}

const PLACE = 200, SCALE = .4                                 // where she sits in the drawing, and how big
/** `svg`: where she sits. `sky`: a drawing over the whole section, for the tongue and the name it carries. */
export function ambush(svg, sky, { place = PLACE, scale = SCALE } = {}) {
  const f = figure(svg), tongue = el('path', sky, { fill: 'none', stroke: TONGUE, 'stroke-width': 11, 'stroke-linecap': 'round' }), tip = el('ellipse', sky, { fill: TONGUE }), word = el('text', sky, { 'text-anchor': 'middle', 'dominant-baseline': 'central', 'font-family': 'Nunito, sans-serif', 'font-weight': 800, fill: '#138A7A' })
  let t = 0, q = 9, prey = null, done = null, seen = null, since = 9
  const box = () => sky.getBoundingClientRect(), middle = e => { const r = e.getBoundingClientRect(), b = box(); return [r.left + r.width / 2 - b.left, r.top + r.height / 2 - b.top] }
  const onPage = ([x, y]) => { const r = svg.getBoundingClientRect(), b = box(); return [r.left - b.left + (x + place) * scale, r.bottom - b.top - (806 - y) * scale] }
  const hide = () => { set(tongue, 'd', 'M0,0'); for (const e of [tongue, tip, word]) set(e, 'opacity', 0) }
  const finish = () => { const d = done; done = null; if (prey) prey.style.opacity = ''; prey = null; d?.() }
  function frame(dt) {
    t += dt; q += dt; since += dt; const all = AIM + OUT + STICK + BACK, hunts = !!prey, goal = prey || seen
    let tilt = -11 + 3 * S(t * .7), look = [6 + 8 * S(t * .43), -2 + 5 * S(t * .61)]
    if (goal?.isConnected) { const c = middle(goal), m = onPage(f.point(420, 190)), a = atan2(c[1] - m[1], c[0] - m[0]), aim = clamp(a * 180 / PI + 11, -44, 22); tilt = hunts ? aim : mix(-11, aim, .6); look = [15 * C(a), 15 * S(a)] }
    const aims = hunts && q < AIM, shoots = hunts && !aims, gulp = S(PI * clamp(since / .42, 0, 1))
    f.to({ rise: aims ? -.42 : shoots ? .62 : .1 * S(t * 1.1), dx: aims ? -16 : shoots ? 16 : 0, tilt: tilt - (aims ? 5 : 0), mouth: shoots && q < AIM + OUT + STICK + BACK * .86 ? 1 : 0, px: look[0], py: look[1], shut: since < .26 ? 1 : 0, iris: hunts ? 1.16 : seen ? 1.07 : 1, breath: hunts ? 0 : S(t * 1.9), gulp }, dt, { _: 13, mouth: 42, tilt: hunts ? 30 : 9, rise: hunts ? 24 : 9, dx: hunts ? 24 : 9, px: 20, py: 20, shut: 60, iris: 18, gulp: 30 })
    f.step(dt); if (!hunts) return
    if (q >= all) { hide(); since = 0; finish(); return }
    const m = onPage(f.mouth), c = middle(prey); let e, holds = false; if (aims) e = 0; else if (q < AIM + OUT) { const z = (q - AIM) / OUT; e = 1 - (1 - z) ** 3 } else if (q < AIM + OUT + STICK) { e = 1; holds = true } else { const z = (q - AIM - OUT - STICK) / BACK; e = 1 - z * z * (.35 + .65 * z); holds = true }
    if (!e) { hide(); return }
    const P = [mix(m[0], c[0], e), mix(m[1], c[1], e)], d = [c[0] - m[0], c[1] - m[1]], L = hypot(...d) || 1, no = [-d[1] / L, d[0] / L], bend = (holds ? -1 : 1) * 34 * (1 - e) * S(PI * e) + (holds && e < 1 ? 16 * S(q * 60) * (1 - e) : 0), k = [mix(m[0], P[0], .5) + no[0] * bend, mix(m[1], P[1], .5) + no[1] * bend], a = atan2(P[1] - k[1], P[0] - k[0]) * 180 / PI, flat = holds && e === 1 ? 1 : 0
    set(tongue, 'opacity', 1); set(tongue, 'd', `M${m}Q${k} ${P}`); set(tip, 'opacity', 1); set(tip, 'rx', 11 - 4 * flat); set(tip, 'ry', 9.5 + 6 * flat); set(tip, 'transform', `translate(${P}) rotate(${a.toFixed(1)})`)
    if (holds) { prey.style.opacity = 0; const g = mix(.35, 1, min(1, e * 1.5)); set(word, 'opacity', 1); set(word, 'transform', `translate(${P}) rotate(${((1 - e) * -14).toFixed(1)}) scale(${g.toFixed(3)} ${(g * (1 - .22 * flat)).toFixed(3)})`) }
  }
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches; let last = 0, visible = false, runs = false
  const loop = w => { if (!visible) { runs = false; finish(); hide(); return } frame(clamp((w - last) / 1000, .004, .034)); last = w; requestAnimationFrame(loop) }
  const take = (e, then) => { finish(); word.textContent = e.textContent; set(word, 'font-size', getComputedStyle(e).fontSize); prey = e; done = then; q = 0 }
  hide(); for (let i = 0; i < 60; i++) frame(1 / 60)
  return {
    frame, figure: f, cadre(l, h) { set(svg, 'viewBox', `${-place} ${806 - h / scale} ${l / scale} ${h / scale}`) }, tire() {}, regarde(e) { seen = e }, force: take,
    attrape(e, then) { if (still || !visible) { finish(); then() } else take(e, then) },
    demarre() { if (still) return; new IntersectionObserver(e => { visible = e[e.length - 1].isIntersecting; if (visible && !runs) { runs = true; requestAnimationFrame(w => { last = w; loop(w) }) } }, { rootMargin: '150px' }).observe(svg) },
  }
}
