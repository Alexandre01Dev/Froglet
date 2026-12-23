// The patch cords of the section on languages. The first goes from the jack of a language to its file, the second from that file to the line
// of Froglet that brings it in. They hang, swing, and lie on the windows. The first plug can be pulled out and carried to another jack.
const NS = 'http://www.w3.org/2000/svg', { hypot, min, max, abs, atan2, sin, cos, exp, PI } = Math
const make = (n, a, p) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p?.append(e); return e }
const calm = matchMedia('(prefers-reduced-motion: reduce)'), DT = 1 / 480, G = 2300, N = 21, clamp = (v, a, b) => max(a, min(b, v)), f1 = v => v.toFixed(1)
const between = (a, b) => ((b - a + PI) % (2 * PI) + 2 * PI) % (2 * PI) - PI     // from one angle to another, the short way

/** A cord: points that keep their distance, a little stiff, that lie on what they meet. An end is { x, y, ux, uy, k }: its place, and how firmly it leaves which way. */
function cord() {
  const x = new Float64Array(N), y = new Float64Array(N), px = new Float64Array(N), py = new Float64Array(N); let long = 0, seg = 0
  const link = (i, free) => { const dx = x[i] - x[i - 1], dy = y[i] - y[i - 1], l = hypot(dx, dy) || 1, a = i > 1 ? 1 : free ? .16 : 0, b = i < N - 1 ? 1 : 0, k = (l - seg) / l / (a + b || 1); x[i - 1] += dx * k * a; y[i - 1] += dy * k * a; x[i] -= dx * k * b; y[i] -= dy * k * b }
  const lies = (i, b, r) => {                                                     // out of a window, by its nearest side; the corners are round
    const R = 14, cx = (b.l + b.r) / 2, cy = (b.t + b.b) / 2, sx = x[i] < cx ? -1 : 1, sy = y[i] < cy ? -1 : 1, dx = abs(x[i] - cx) - (b.r - b.l) / 2 + R, dy = abs(y[i] - cy) - (b.b - b.t) / 2 + R; let ox = 0, oy = 0
    if (dx > R + r || dy > R + r) return; if (dx > 0 && dy > 0) { const l = hypot(dx, dy), d = R + r - l; if (d <= 0) return; ox = sx * dx / l * d; oy = sy * dy / l * d } else if (dx > dy) ox = sx * (R + r - dx); else oy = sy * (R + r - dy)
    const l = hypot(ox, oy), k = min(1, 2.4 / (l || 1)); x[i] += ox * k; y[i] += oy * k; px[i] += ox * k + (x[i] - px[i]) * .05; py[i] += oy * k + (y[i] - py[i]) * .05
  }
  return {
    x, y,
    lay(a, b, want) { long = want; for (let i = 0; i < N; i++) { const t = i / (N - 1); x[i] = px[i] = a.x + (b.x - a.x) * t; y[i] = py[i] = a.y + (b.y - a.y) * t + 24 * sin(PI * t) } },
    step(a, b, want, boxes) {
      const reel = clamp((long - want) / 60, 0, 1), keep = exp(-(3.6 + reel * 16) * DT); long += (want - long) * .034; seg = long / (N - 1); let fast = 0, lx = x[0] - px[0], ly = y[0] - py[0]     // it calms down while it is reeled in
      for (let i = a.free ? 0 : 1; i < N - 1; i++) { let vx = x[i] - px[i], vy = y[i] - py[i]; const mx = (lx + x[i + 1] - px[i + 1]) / 2, my = (ly + y[i + 1] - py[i + 1]) / 2; lx = vx; ly = vy; vx = (vx + (mx - vx) * .13) * keep; vy = (vy + (my - vy) * .13) * keep; px[i] = x[i]; py[i] = y[i]; x[i] += vx; y[i] += vy + G * DT * DT; fast = max(fast, hypot(vx, vy) / DT) }
      for (let n = 0; n < 3; n++) {
        if (!a.free) { px[0] = x[0]; py[0] = y[0]; x[0] = a.x; y[0] = a.y; x[1] += (a.x + a.ux * seg - x[1]) * a.k; y[1] += (a.y + a.uy * seg - y[1]) * a.k } px[N - 1] = x[N - 1]; py[N - 1] = y[N - 1]; x[N - 1] = b.x; y[N - 1] = b.y; x[N - 2] += (b.x + b.ux * seg - x[N - 2]) * b.k; y[N - 2] += (b.y + b.uy * seg - y[N - 2]) * b.k
        for (let i = 1; i < N - 1; i++) { const dx = ((x[i - 1] + x[i + 1]) / 2 - x[i]) * .24, dy = ((y[i - 1] + y[i + 1]) / 2 - y[i]) * .24; x[i] += dx; y[i] += dy; if (i > 1) { x[i - 1] -= dx / 2; y[i - 1] -= dy / 2 } if (i < N - 2) { x[i + 1] -= dx / 2; y[i + 1] -= dy / 2 } }
        for (let i = 1; i < N; i++) link(i, a.free); for (let i = N - 1; i > 0; i--) link(i, a.free)
      }
      for (const w of boxes) for (let i = a.free ? 0 : 2; i < N - 2; i++) lies(i, w, i ? 4.6 : 11); return fast
    },
    /** Its drawing; lag: how far its middle is behind, when the page scrolls. */
    d(lag) { const Y = i => y[i] + lag * sin(PI * i / (N - 1)); let s = `M${f1(x[0])},${f1(y[0])}`; for (let i = 0; i < N - 1; i++) { const a = max(0, i - 1), c = i + 1, e = min(N - 1, i + 2); s += `C${f1(x[i] + (x[c] - x[a]) / 6)},${f1(Y(i) + (Y(c) - Y(a)) / 6)} ${f1(x[c] - (x[e] - x[i]) / 6)},${f1(Y(c) - (Y(e) - Y(i)) / 6)} ${f1(x[c])},${f1(Y(c))}` } return s },
  }
}

/** A plug, drawn as the round thing it is: a is the way of its cord on the screen, t how much one sees it from the side (0: from behind, as in its jack), in how much of the tip is hidden. */
const TIP = 17, NECK = 34
function plug(p) {
  const g = make('g', {}, p), part = c => make('path', { class: c }, g), tip = part('plug-tip'), ring = part('plug-ring'), collar = part('plug-collar'), body = part('plug-body'), face = make('ellipse', { class: 'plug-face' }, g), neck = part('plug-neck')
  return {
    g,
    set(x, y, a, t, hidden) {
      const ux = cos(a), uy = sin(a), f = sin(t), e = abs(cos(t)), deg = f1(a * 180 / PI), at = (s, r) => f1(x + ux * f * s - uy * r) + ',' + f1(y + uy * f * s + ux * r)
      const round = (s, z, r) => `M${at(s, r)}L${at(z, r)}A${f1(r * e)},${r},${deg},0,0,${at(z, -r)}L${at(s, -r)}A${f1(r * e)},${r},${deg},0,0,${at(s, r)}Z`, from = -TIP * (1 - hidden)
      tip.setAttribute('d', from < -1 ? round(from, 0, 3.3) : ''); ring.setAttribute('d', from < -11 ? round(-10, -8, 3.5) : ''); collar.setAttribute('d', round(0, 4.5, 11)); body.setAttribute('d', round(4.5, 24, 9.4)); neck.setAttribute('d', round(24, NECK, 4.4))
      face.setAttribute('transform', `translate(${at(24, 0)}) rotate(${deg})`); face.setAttribute('rx', f1(9.4 * e)); face.setAttribute('ry', 9.4)
    },
  }
}

/** svg covers the section. names holds the buttons, each with an <i> for its jack; pick(i, true) is called when somebody plugs by hand. */
export function patch(svg, names, pick) {
  const rails = document.createElement('div'); rails.className = 'rails'; names.before(rails)
  const onRails = make('clipPath', { id: 'on-rails' }, svg), shade = make('g', { class: 'cord-shade', 'clip-path': 'url(#on-rails)' }, svg), plugs = make('g', {}, svg), cords = make('g', {}, svg), ports = make('g', { class: 'port' }, svg)
  const [A, B] = [0, 1].map(() => ({ c: cord(), dark: make('path', { class: 'cord' }, shade), coats: [0, 1].map(() => { const g = make('g', { class: 'coat' }, cords); return { g, base: make('path', { class: 'cord', pathLength: 1 }, g), light: make('path', { class: 'cord-light', pathLength: 1 }, g) } }), spark: make('path', { class: 'cord-spark', pathLength: 1 }, cords) }))
  const one = plug(plugs), two = plug(plugs), [portA, portT, portF] = [0, 1, 2].map(() => make('rect', { rx: 5 }, ports)), way = make('g', { class: 'cord-way' }, svg), grip = make('circle', { class: 'plug-grip', r: 22 }, svg); make('circle', { r: 9.5 }, way); make('path', { d: 'M-2.2,-4L2.4,0L-2.2,4' }, way)
  let holes = [], at = 0, phase = 'park', time = 0, near = -1, tall = false, over = false, back = false, boxes = [], awake = false, seen = false, last = 0, left = 0, quiet = 0, run = -1, stops = [], told = null, tones = ['', ''], gone = false, lag = 0, lagV = 0, lagTo = 0
  const P = { x: 0, y: 0, vx: 0, vy: 0, a: 0, t: PI / 2, in: 0 }, Q = { x: 0, y: 0, vx: 0, vy: 0, a: PI, in: 1, tx: 0, ty: 0, ta: PI }, F = { x: 0, y: 0, vx: 0, vy: 0, tx: 0, ty: 0, ux: 1, uy: 0, k: .3 }, E = { x: 0, y: 0, ux: 0, uy: -1, k: .12 }, hand = { x: 0, y: 0 }, a = { x: 0, y: 0, ux: 0, uy: 0, k: 0, free: false }, b = { x: 0, y: 0, ux: 0, uy: 0, k: .4 }
  const spring = (o, tx, ty, k, z) => { o.vx += ((tx - o.x) * k - o.vx * z) * DT; o.vy += ((ty - o.y) * k - o.vy * z) * DT; o.x += o.vx * DT; o.y += o.vy * DT }
  const wantA = () => { const l = hypot(E.x - a.x, E.y - a.y); return l + min(30, 5600 / max(l, 60)) }, wantB = () => { const l = hypot(b.x - F.x, b.y - F.y); return l + 15 + l * .07 }

  function step() {
    time += DT; const h = holes[at], c = A.c, g = atan2(c.y[5] - P.y, c.x[5] - P.x), f = sin(P.t), ux = cos(P.a) * f, uy = sin(P.a) * f; let fast = 0
    if (!tall && h) {
      let ta = PI / 2 + clamp(between(PI / 2, g), -1.15, 1.15) * .72, tt = 1.1, hide = 0; a.free = false
      if (phase === 'park') { ta = 0; tt = PI / 2; spring(P, E.x - 62, E.y - 9, 400, 40) }
      else if (phase === 'out') { tt = .85; spring(P, h.x + ux * (TIP + 9), h.y + uy * (TIP + 9), 1500, 60); hide = max(0, 1 - hypot(P.x - h.x, P.y - h.y) / (TIP * f)); if (time > .11) { phase = 'fly'; time = 0 } }
      else if (phase === 'fly') { tt = clamp(hypot(P.x - h.x, P.y - h.y) / 90, .8, 1.25); spring(P, h.x + ux * TIP, h.y + uy * TIP, 190, 23); if (hypot(P.x - h.x - ux * TIP, P.y - h.y - uy * TIP) < 4 && hypot(P.vx, P.vy) < 160 || time > 1.3) { phase = 'in'; time = 0; told ??= () => {} } }
      else if (phase === 'in') { tt = .52; spring(P, h.x, h.y, 1500, 60); hide = 1 - min(1, max(0, (P.x - h.x) * ux + (P.y - h.y) * uy) / (TIP * f * f || 1)); if (told && hypot(P.x - h.x, P.y - h.y) < 1.6) { const t = told; told = null; const i = names.children[at]?.querySelector('i'); if (i) { i.classList.remove('pop'); void i.offsetWidth; i.classList.add('pop') } t() } }
      else if (phase === 'hand') { const n = holes[near]; tt = n ? .85 : 1.2; if (n) spring(P, n.x + ux * TIP * .8 + (hand.x - n.x) * .12, n.y + uy * TIP * .8 + (hand.y - n.y) * .12, 900, 52); else spring(P, hand.x - ux * 14, hand.y - uy * 14, 1500, 68) }
      else { a.free = true; ta = g; tt = 1.35; P.vx = (c.x[0] - ux * NECK - P.x) / DT; P.vy = (c.y[0] - uy * NECK - P.y) / DT; P.x = c.x[0] - ux * NECK; P.y = c.y[0] - uy * NECK; if (time > .62) { phase = 'fly'; time = 0; told = () => light(true); P.vx = clamp(P.vx, -900, 900); P.vy = clamp(P.vy, -900, 900) } }
      P.a += between(P.a, ta) * (phase === 'fall' ? .03 : .026); P.t += (tt - P.t) * (phase === 'in' ? .05 : .03); P.in += (hide - P.in) * .3
      const F2 = sin(P.t); if (!a.free) { a.x = P.x + cos(P.a) * F2 * NECK; a.y = P.y + sin(P.a) * F2 * NECK; a.ux = cos(P.a); a.uy = sin(P.a); a.k = .34 * F2 }
      fast = max(hypot(P.vx, P.vy), c.step(a, E, wantA(), phase === 'hand' ? [] : boxes), abs(tt - P.t) * 60)
    }
    spring(Q, Q.tx, Q.ty, 230, 28); spring(F, F.tx, F.ty, 230, 28); Q.a += between(Q.a, Q.ta) * .022; Q.in += ((hypot(Q.x - Q.tx, Q.y - Q.ty) < 5 && abs(between(Q.a, Q.ta)) < .1 ? 1 : 0) - Q.in) * .06
    b.ux = cos(Q.a); b.uy = sin(Q.a); b.x = Q.x + b.ux * NECK; b.y = Q.y + b.uy * NECK; return max(fast, hypot(Q.vx, Q.vy), hypot(F.vx, F.vy), B.c.step(F, b, wantB(), hypot(F.x - F.tx, F.y - F.ty) < 30 ? boxes : []))
  }
  const next = L => tones[L === A ? 0 : 1], dye = L => { L.tone = next(L); L.coats[0].g.style.setProperty('--tone', L.tone) }
  const light = on => { const h = holes[at]; for (const r of rails.children) { const mine = on && h && abs(+r.dataset.y - h.y) < 4; r.classList.toggle('lit', !!mine); if (h) r.style.setProperty('--at', f1(h.x - r.dataset.x) + 'px') } rails.style.setProperty('--tone', on ? tones[0] : '') }     // the rail takes the colour of what is plugged in
  function draw() {
    for (const [L, on, s, k] of [[A, !tall, run, 1], [B, !gone, back ? run : run - 1, .5]]) {
      const d = on ? L.c.d(lag * k) : '', go = on && run >= 0 && s > -.15 && s < 1.15, [old, coat] = L.coats, far = run < 0 ? 1 : clamp(s, 0, 1); for (const e of [L.dark, old.base, old.light, coat.base, coat.light, L.spark]) e.setAttribute('d', d); L.spark.style.opacity = go ? 1 : 0; if (go) L.spark.style.strokeDashoffset = (.15 - s * 1.15).toFixed(4)
      if (L.tone !== next(L) && far >= 1 && run !== 0) dye(L); coat.g.style.display = L.tone !== next(L) && far > 0 ? '' : 'none'; if (L.tone !== next(L) && far > 0) { coat.g.style.setProperty('--tone', next(L)); for (const e of [coat.base, coat.light]) { e.style.strokeDasharray = `${far.toFixed(4)} 9`; e.style.strokeDashoffset = 0 } }
    }
    one.g.style.display = grip.style.display = portA.style.display = tall ? 'none' : ''; if (!tall) { one.set(P.x, P.y, P.a, P.t, clamp(P.in, 0, 1)); const f = sin(P.t); grip.setAttribute('cx', f1(P.x + cos(P.a) * f * 14)); grip.setAttribute('cy', f1(P.y + sin(P.a) * f * 14)) } two.set(Q.x, Q.y, Q.a, PI / 2, clamp(Q.in, 0, 1)); for (const e of [two.g, portT, portF, way]) e.style.display = gone ? 'none' : ''
    const { x, y } = B.c, m = (N - 1) / 2; way.setAttribute('transform', `translate(${f1(x[m])},${f1(y[m] + lag * .5)}) rotate(${f1(atan2(y[m + 1] - y[m - 1], x[m + 1] - x[m - 1]) * 180 / PI)})`)
  }
  function frame(now) {
    if (!awake) return; const dt = min(.034, (now - last) / 1000 || .016); last = now; left += dt; lagV += ((lagTo - lag) * 85 - lagV * 7.5) * dt; lag += lagV * dt; lagTo *= exp(-6 * dt); let fast = abs(lagV) + abs(lag) * 9; while (left > DT) { fast = max(fast, step()); left -= DT }
    if (run >= 0) { run += dt * 4.2; while (stops.length && run >= stops[0][0]) stops.shift()[1](); if (run >= 2.2) run = -1 }
    draw(); quiet = fast < 6 && run < 0 && (phase === 'in' || phase === 'park' || tall) && !told ? quiet + 1 : 0; if (quiet > 16) { awake = false; return } requestAnimationFrame(frame)
  }
  const wake = () => { quiet = 0; if (awake || !seen || document.hidden || calm.matches) return; awake = true; last = performance.now(); requestAnimationFrame(frame) }
  function settle() {                                                             // at rest, at once
    const h = holes[at]; if (phase !== 'park') { phase = 'in'; if (h) Object.assign(P, { x: h.x, y: h.y, vx: 0, vy: 0, t: .52, in: 1, a: h.x < E.x ? 1.2 : 1.9 }) } else Object.assign(P, { x: E.x - 62, y: E.y - 9, vx: 0, vy: 0, a: 0, t: PI / 2, in: 0 })
    Object.assign(Q, { x: Q.tx, y: Q.ty, vx: 0, vy: 0, a: Q.ta, in: 1 }); Object.assign(F, { x: F.tx, y: F.ty, vx: 0, vy: 0 })
    a.x = P.x + cos(P.a) * sin(P.t) * NECK; a.y = P.y + sin(P.a) * sin(P.t) * NECK; b.x = Q.x + cos(Q.a) * NECK; b.y = Q.y + sin(Q.a) * NECK; A.c.lay(a, E, wantA()); B.c.lay(F, b, wantB()); for (let i = 0; i < 900; i++) step(); draw()
  }

  // by hand
  grip.addEventListener('pointerdown', e => { e.preventDefault(); grip.setPointerCapture(e.pointerId); const o = svg.getBoundingClientRect(); hand.x = e.clientX - o.left; hand.y = e.clientY - o.top; phase = 'hand'; light(false); near = -1; told = null; stops = []; run = -1; names.classList.add('carried'); wake() })
  grip.addEventListener('pointermove', e => { if (phase !== 'hand') return; const o = svg.getBoundingClientRect(); hand.x = e.clientX - o.left; hand.y = e.clientY - o.top; let best = 50; near = -1; holes.forEach((h, i) => { if (!h) return; const d = hypot(h.x - hand.x, h.y + 14 - hand.y); if (d < best) { best = d; near = i } }); [...names.children].forEach((n, i) => n.classList.toggle('near', i === near)); wake() })
  for (const n of ['pointerup', 'pointercancel', 'lostpointercapture']) grip.addEventListener(n, () => {
    if (phase !== 'hand') return; names.classList.remove('carried'); for (const n of names.children) n.classList.remove('near'); const to = near; near = -1; time = 0; if (to >= 0) { phase = 'fly'; pick(to, true) } else { phase = 'fall'; const c = A.c; c.x[0] = a.x; c.y[0] = a.y } wake()
  })
  new IntersectionObserver(e => { seen = e[e.length - 1].isIntersecting; if (seen) wake() }).observe(svg)

  return {
    /** Goes to jack i. The signal carries the colours, one for each cord; first() is called when it has reached the file, second() when it has reached the other window. */
    go(i, one, other, first, second) {
      at = i; const h = holes[i]; if (calm.matches || !seen) { if (phase === 'park') phase = 'in'; tones = [one, other]; dye(A); dye(B); first(); second(); settle(); light(true); return }
      const signal = () => { for (const L of [A, B]) if (L.tone !== next(L)) dye(L); tones = [one, other]; light(true); stops = [[tall ? 0 : .95, first], [back ? 1.1 : 1.96, second]]; run = tall ? .9 : 0; wake() }; if (tall || !h) { phase = 'in'; signal(); return }
      told = signal; if (phase === 'in' && hypot(P.x - h.x, P.y - h.y) > 3) { const old = { x: P.x, y: P.y }; phase = 'out'; time = 0; P.vx = cos(P.a) * 260; P.vy = sin(P.a) * 260; P.x = old.x } else if (phase === 'park' || phase === 'fall') { phase = 'fly'; time = 0 } wake()
    },
    /** The page has moved: theirs and froglet are the two windows, one and other the word they share in each. */
    measure(theirs, froglet, one, other, now) {
      const o = svg.getBoundingClientRect(), box = e => { const r = e.getBoundingClientRect(); return { l: r.left - o.left, r: r.right - o.left, t: r.top - o.top, b: r.bottom - o.top, x: r.left - o.left + r.width / 2, y: r.top - o.top + r.height / 2 } }, T = box(theirs), W = box(froglet), y1 = box(one).y, y2 = box(other).y
      const jacks = [...names.children].map(n => n.hidden ? null : box(n.querySelector('i'))), rows = [...new Set(jacks.filter(Boolean).map(j => Math.round(j.y)))], n = box(names); over = T.t > W.b - 4; tall = over || W.t > T.b - 4; boxes = [T, W]; holes = jacks
      rails.replaceChildren(...rows.map(y => { const r = document.createElement('i'); r.style.cssText = `left:${n.l}px;top:${y - 23}px;width:${n.r - n.l}px`; r.dataset.x = n.l; r.dataset.y = y; return r })); light(phase === 'in' && !told); onRails.replaceChildren(...rows.map(y => make('rect', { x: n.l, y: y - 23, width: max(0, n.r - n.l), height: 46, rx: 23 })))
      Object.assign(E, { x: T.l + (T.r - T.l) * .62, y: T.t - 3 }); const put = (r, x, y, w, h) => { for (const [k, v] of Object.entries({ x: f1(x), y: f1(y), width: w, height: h })) r.setAttribute(k, v) }; put(portA, E.x - 15, T.t - 7, 30, 10)
      const [K, k, M, m] = (tall ? over : W.l < T.l) ? [W, y2, T, y1] : [T, y1, W, y2]     // the first window as one reads, the word in it, and the other one
      const from = tall ? { x: K.l + 78, y: K.b + 6, a: PI / 2 } : { x: K.r + 6, y: k, a: 0 }, to = tall ? { x: M.l + 112, y: M.t - 6, a: -PI / 2 } : { x: M.l - 6, y: m, a: PI }
      if (tall) { put(portT, from.x - 15, K.b - 3, 30, 10); put(portF, to.x - 15, M.t - 7, 30, 10) } else { put(portT, K.r - 3, k - 15, 10, 30); put(portF, M.l - 7, m - 15, 10, 30) }
      Object.assign(F, { tx: from.x, ty: from.y, ux: cos(from.a), uy: sin(from.a) }); Object.assign(Q, { tx: to.x, ty: to.y, ta: to.a }); if (now || calm.matches) settle(); else wake()
    },
    /** The windows are about to change places: the second cord is taken away, then it leaves the first window again and goes into the other. */
    unplug() { gone = true; draw() },
    plugIn() { gone = false; if (calm.matches) { settle(); return } const a = atan2(F.uy, F.ux); Object.assign(F, { x: F.tx, y: F.ty, vx: 0, vy: 0 }); Object.assign(Q, { x: F.tx + cos(a) * 44, y: F.ty + sin(a) * 44, vx: 0, vy: 0, a: Q.ta, in: 0 }); b.x = Q.x + cos(Q.a) * NECK; b.y = Q.y + sin(Q.a) * NECK; B.c.lay(F, b, 30); wake() },
    /** The colours of the cords, at once. */
    dye(one, other) { tones = [one, other]; dye(A); dye(B) }, reverse(v) { back = v }, /** The page scrolls, at d pixels per second: the cords are a little late, by some thirty pixels at most, and swing back. */
    tire(s, d) { if (abs(d) < 60 || !seen || calm.matches) return; lagTo = clamp(-d * .02, -30, 30); wake() },
    get phase() { return phase },
  }
}
