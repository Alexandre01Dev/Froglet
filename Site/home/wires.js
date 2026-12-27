// The wires of the section on languages, as Tadpole draws them: one from the pin of a language to its file, one between that file and the
// Froglet program. They are supple: ends and bends follow with springs, and a signal runs along them when something is chosen.
const NS = 'http://www.w3.org/2000/svg', { max, min, abs, hypot, atan2, PI } = Math
const make = (n, a, p) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p?.append(e); return e }
const calm = matchMedia('(prefers-reduced-motion: reduce)')

/** A supple wire: from, bend, bend, to; each one a spring towards where it should be. */
function supple(svg) {
  const ghost = make('path', { class: 'wire' }, svg), spark = make('path', { class: 'wire-spark', pathLength: 1 }, svg), P = Array.from({ length: 4 }, () => ({ x: 0, y: 0, vx: 0, vy: 0, tx: 0, ty: 0 }))
  const K = [[430, 31], [150, 12], [150, 12], [430, 31]]
  return {
    P, path: ghost,
    to(...q) { q.forEach(([x, y], i) => { P[i].tx = x; P[i].ty = y }) }, rest() { for (const p of P) Object.assign(p, { x: p.tx, y: p.ty, vx: 0, vy: 0 }) },
    push(d) { P[1].vy += d; P[2].vy += d * .8 },
    step(dt) { let fast = 0; P.forEach((p, i) => { const [k, z] = K[i]; p.vx += ((p.tx - p.x) * k - p.vx * z) * dt; p.vy += ((p.ty - p.y) * k - p.vy * z) * dt; p.x += p.vx * dt; p.y += p.vy * dt; fast = max(fast, hypot(p.vx, p.vy), hypot(p.tx - p.x, p.ty - p.y) * 4) }); return fast },
    at(t) { const u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t; return [P[0].x * a + P[1].x * b + P[2].x * c + P[3].x * d, P[0].y * a + P[1].y * b + P[2].y * c + P[3].y * d] },
    draw(s) { const d = `M${P.map(p => p.x.toFixed(1) + ',' + p.y.toFixed(1)).join(' ').replace(' ', 'C')}`; ghost.setAttribute('d', d); spark.setAttribute('d', d); const on = s > -.12 && s < 1.12; spark.style.opacity = on ? 1 : 0; if (on) spark.style.strokeDashoffset = (.12 - s * 1.12).toFixed(4) },
    show(v) { ghost.style.display = spark.style.display = v ? '' : 'none' },
  }
}

/** svg covers the section. names holds the buttons, each with an <i> for its pin; pick(i) is called when a wire is dropped on another one. */
export function wires(svg, names, pick) {
  const hint = make('path', { class: 'wire-hint' }, svg), one = supple(svg), two = supple(svg), way = make('path', { class: 'wire-way', d: 'M-5.5,-7.5L7,0L-5.5,7.5Z' }, svg), pins = [0, 1, 2].map(() => make('circle', { class: 'wire-pin', r: 7.5 }, svg)), grip = make('circle', { class: 'wire-grip', r: 16 }, svg)
  let at = 0, back = false, turned = 0, tall = false, awake = false, seen = false, last = 0, run = -1, stops = [], quiet = 0, held = null, near = -1, over = -1, top = [0, 0]
  const from = e => { const o = svg.getBoundingClientRect(), r = e.getBoundingClientRect(); return { l: r.left - o.left, r: r.right - o.left, t: r.top - o.top, b: r.bottom - o.top, x: r.left - o.left + r.width / 2, y: r.top - o.top + r.height / 2 } }
  const pinOf = i => { const p = from(names.children[i].querySelector('i')); return [p.x, p.y] }, down = ([a, b], [c, d]) => { const k = max(26, (d - b) * .9); return [[a, b], [a, b + k], [c, d - k], [c, d]] }
  function draw() {
    one.draw(run); two.draw(back ? 2 - run : run - 1); const [x, y] = two.at(.5), [a, b] = two.at(.46), [c, d] = two.at(.54); way.setAttribute('transform', `translate(${x.toFixed(1)},${y.toFixed(1)}) rotate(${(atan2(d - b, c - a) * 180 / PI + turned * 180).toFixed(1)})`)
    ;[one.P[3], two.P[0], two.P[3]].forEach((p, i) => { pins[i].setAttribute('cx', p.x.toFixed(1)); pins[i].setAttribute('cy', p.y.toFixed(1)) }); grip.setAttribute('cx', one.P[0].x); grip.setAttribute('cy', one.P[0].y)
  }
  function frame(now) {
    if (!awake) return; let dt = min(.034, (now - last) / 1000 || .016); last = now; let fast = 0
    turned += ((back ? 1 : 0) - turned) * min(1, dt * 11); if (run >= 0) { run += dt * 3.6; while (stops.length && run >= stops[0][0]) stops.shift()[1](); if (run >= 2.12) run = -1 }
    for (let n = 0; n < 3; n++) fast = max(one.step(dt / 3), two.step(dt / 3)); draw(); quiet = fast < 4 && run < 0 && !held && abs((back ? 1 : 0) - turned) < .004 ? quiet + 1 : 0; if (quiet > 8) { awake = false; return } requestAnimationFrame(frame)
  }
  const wake = () => { quiet = 0; if (awake || !seen || document.hidden || calm.matches) return; awake = true; last = performance.now(); requestAnimationFrame(frame) }

  // the end of the first wire can be carried to another language, as in Tadpole
  grip.addEventListener('pointerdown', e => { e.preventDefault(); grip.setPointerCapture(e.pointerId); held = true; names.classList.add('carried'); wake() })
  grip.addEventListener('pointermove', e => { if (!held) return; const o = svg.getBoundingClientRect(), x = e.clientX - o.left, y = e.clientY - o.top; let best = 46; near = -1; [...names.children].forEach((b, i) => { if (b.hidden) return; const [a, c] = pinOf(i), d = hypot(a - x, (c - y) * .7); if (d < best) { best = d; near = i } }); [...names.children].forEach((b, i) => b.classList.toggle('near', i === near)); one.to(...down(near >= 0 ? pinOf(near) : [x, y], top)); wake() })
  for (const n of ['pointerup', 'pointercancel', 'lostpointercapture']) grip.addEventListener(n, () => { if (!held) return; held = null; names.classList.remove('carried'); for (const b of names.children) b.classList.remove('near'); const to = near; near = -1; if (to >= 0 && to !== at) pick(to); else { one.to(...down(pinOf(at), top)); wake() } })
  const preview = i => { over = i; if (i < 0 || i === at || tall || held) hint.removeAttribute('d'); else hint.setAttribute('d', `M${down(pinOf(i), top).map(p => p.map(v => v.toFixed(1)).join(',')).join(' ').replace(' ', 'C')}`) }
  names.addEventListener('pointerover', e => preview([...names.children].indexOf(e.target.closest('button')))); names.addEventListener('pointerleave', () => preview(-1))

  new IntersectionObserver(e => { seen = e[e.length - 1].isIntersecting; if (seen) wake() }).observe(svg)
  return {
    /** Everything has moved: theirs and froglet are the two windows, a and b the places of the word they share. */
    measure(i, theirs, froglet, a, b, now) {
      at = i; const T = from(theirs), F = from(froglet), A = from(a), B = from(b); tall = F.t > T.b - 4; one.show(!tall); grip.style.display = pins[0].style.display = tall ? 'none' : ''; top = [T.l + min(210, (T.r - T.l) * .5), T.t]
      one.to(...down(pinOf(i), top)); if (tall) { const x = T.l + 74, k = (F.t - T.b) * .6; two.to([x, T.b], [x, T.b + k], [x + 44, F.t - k], [x + 44, F.t]) } else { const k = max(44, (F.l - T.r) * .62); two.to([T.r, A.y], [T.r + k, A.y], [F.l - k, B.y], [F.l, B.y]) }
      preview(over); if (now || calm.matches) { one.rest(); two.rest(); turned = back ? 1 : 0; draw() } else wake()
    },
    /** A signal leaves the language; first() when it reaches the file, second() when it has gone through the other wire. */
    signal(first, second) { if (calm.matches || !seen) { first(); second(); return } stops = [[tall ? 0 : .95, first], [1.98, second]]; run = tall ? .9 : 0; wake() },
    reverse(v, now) { back = v; if (now) turned = v ? 1 : 0 }, tire(s, d) { if (abs(d) < 60 || !seen) return; const p = max(-60, min(60, -d * .05)); one.push(p); two.push(p); wake() },
  }
}
