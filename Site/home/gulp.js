// "Fast." The full stop of the word is a mouth: a tongue leaves it, takes the fly and brings it back, before the fly sees anything. The
// fly comes near the pointer, and a click calls the tongue at once. Once swallowed it is gone: another one comes a little later, from beyond
// the edge of the window. Without movement, the word and the fly stay where they are.
import { el } from './puppet.js'
const { sin, cos, min, max, hypot, PI } = Math
const FAR = 9000, AWAY = 2.6                                                      // the tongue's speed, in pixels a second; how long no fly is there, in seconds

export function gulp(box) {
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches, stop = box.querySelector('.rapide-point'), air = box.querySelector('svg')
  const tongue = el('path', air, { fill: 'none', stroke: '#FF6F61', 'stroke-linecap': 'round', opacity: 0 }), tip = el('circle', air, { fill: '#FF6F61', opacity: 0 }), fly = el('g', air)
  // seen from the front: a round body, two eyes, and two wings that leave the same point of its back
  const wings = [-1, 1].map(() => el('path', fly, { d: 'M0 0C-5-5-7.500-10-7.500-15.500A7.500 7.500 0 0 1 7.500-15.500C7.500-10 5-5 0 0z', fill: '#A9D3E2' })), beat = open => wings.forEach((wing, i) => wing.setAttribute('transform', `translate(0 -3) rotate(${((i ? 1 : -1) * open).toFixed(1)})`))
  el('ellipse', fly, { cy: 2, rx: 8.5, ry: 9.5, fill: '#2B2B33' }); for (const side of [-1, 1]) el('circle', fly, { cx: side * 4.6, cy: -4.6, r: 4.3, fill: '#E2574A' }); beat(56)
  let w = 0, h = 0, from = [0, 0], r = 8, near = null, t = 0, last = 0, seen = false, runs = false, at = [0, 0], base = null, shot = null, wait = 2.4, swallow = 9, edge = 0
  const size = () => { const b = box.getBoundingClientRect(), s = stop.getBoundingClientRect(); w = b.width; h = b.height; r = s.width / 2; from = [s.x - b.x + r, s.y - b.y + r]; edge = innerWidth - b.x + 40; air.setAttribute('viewBox', `0 0 ${w} ${h}`) }
  const home = () => [min(w - 30, from[0] + max(90, (w - from[0]) * .55)), h * .36]
  const put = (x, y, tilt = 0, size = 1.15) => { fly.setAttribute('opacity', 1); fly.setAttribute('transform', `translate(${x.toFixed(1)} ${y.toFixed(1)}) rotate(${tilt.toFixed(1)}) scale(${size.toFixed(2)})`) }, hide = () => fly.setAttribute('opacity', 0)
  const draw = (k, to) => {                                                       // the tongue, out to the part k of the way
    const x = from[0] + (to[0] - from[0]) * k, y = from[1] + (to[1] - from[1]) * k, bend = hypot(x - from[0], y - from[1]) * .1; for (const one of [tongue, tip]) one.setAttribute('opacity', k > .02 ? 1 : 0)
    tongue.setAttribute('d', `M${from[0]} ${from[1]}Q${(from[0] + x) / 2} ${(from[1] + y) / 2 + bend} ${x} ${y}`); tongue.setAttribute('stroke-width', r * 1.15); tip.setAttribute('cx', x); tip.setAttribute('cy', y); tip.setAttribute('r', r * .95); return [x, y]
  }
  const go = () => { if (!shot && base && at[0] < w + 10 && swallow > AWAY) shot = { t: 0, to: [...at], far: max(.05, hypot(at[0] - from[0], at[1] - from[1]) / FAR) } }
  function image(dt) {
    t += dt; swallow += dt; beat(56 + 17 * sin(t * 58))
    const want = near ?? home(); base ??= [edge, h * .2]; const pull = 1 - Math.exp(-dt * (near ? 5 : 2.2)); base = base.map((v, i) => v + (want[i] - v) * pull)
    if (shot) {
      shot.t += dt; const back = shot.t - shot.far - .05, k = shot.t < shot.far ? shot.t / shot.far : back < 0 ? 1 : max(0, 1 - (back / .2) ** 2), [x, y] = draw(k, shot.to)
      if (shot.t >= shot.far) put(x, y, 40 * (1 - k), .35 + .8 * k); if (back > .2) { shot = null; swallow = 0; base = null; wait = 4.4; hide(); draw(0, from) }
    } else if (swallow > AWAY) { const a = [base[0] + 34 * sin(t * 1.7) + 13 * sin(t * 4.3), base[1] + 20 * cos(t * 2.3) + 8 * sin(t * 5.1)]; put(at[0] = a[0], at[1] = max(12, min(h - 12, a[1])), 14 * cos(t * 1.7)); if ((wait -= dt) < 0) go() } else base = null
    stop.style.scale = swallow < .5 ? `${1 + .55 * Math.exp(-swallow * 7) * cos(swallow * 20)} ${1 + .55 * Math.exp(-swallow * 7) * sin(swallow * 20 + PI / 2)}` : shot ? '1.12' : ''
  }
  hide(); size(); addEventListener('resize', size); document.fonts.ready.then(() => { size(); if (still) put(...home()) }); if (still) return put(...home())
  const turn = now => { if (!seen) { runs = false; return } image(min(.034, (now - last) / 1000 || .016)); last = now; requestAnimationFrame(turn) }
  box.addEventListener('pointermove', e => { if (e.pointerType !== 'mouse') return; const b = box.getBoundingClientRect(), x = e.clientX - b.x, y = e.clientY - b.y; near = x > from[0] + 60 ? [x, y] : null }); box.addEventListener('pointerleave', () => { near = null }); box.addEventListener('click', go)
  new IntersectionObserver(e => { seen = e.at(-1).isIntersecting; if (seen && !runs) { runs = true; size(); requestAnimationFrame(now => { last = now; turn(now) }) } }, { threshold: .3 }).observe(box)
}
