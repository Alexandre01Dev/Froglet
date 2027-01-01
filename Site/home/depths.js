// Under the water line of the top, the sides of the page go down into the pond: eggs near the surface, tadpoles, then tadpoles with
// legs, and froglets at the bottom, with white bubbles that rise. Every plant has its root out of the screen and comes in by the side:
// its foot is never seen. Everything stays in the margins, behind the page, pale and slow; a tadpole goes away from the pointer.
// Nothing is drawn when the margins are too thin, and nothing moves out of the screen or without movement.
import { el } from './puppet.js'
const { sin, cos, min, max, hypot, atan2, floor, PI, exp, random } = Math
const PALE = '#D6E9CB', LEAF = '#C2DEB4', DEEP = '#AFD2A6', EGG = '#BBDDEC', BODY = '#86A595', FIN = '#CBDFD3'
const many = (n, draw) => Array.from({ length: n }, (_, i) => draw(i)).join(''), f = v => v.toFixed(1)

/** A leaf from its root x, y, towards an angle: long, wide, and bent. */
function blade(x, y, angle, long, wide, bend, fill) {
  const nx = -sin(angle), ny = cos(angle), mx = x + cos(angle) * long * .5, my = y + sin(angle) * long * .5, side = v => `${f(mx + nx * (bend + v))} ${f(my + ny * (bend + v))}`
  return `<path d="M${f(x + nx * wide * .35)} ${f(y + ny * wide * .35)}Q${side(wide)} ${f(x + cos(angle) * long)} ${f(y + sin(angle) * long)}Q${side(-wide)} ${f(x - nx * wide * .35)} ${f(y - ny * wide * .35)}z" fill="${fill}"/>`
}
/** The point and the direction at the part k of a curve. */
const along = ([a, b, c], k) => { const at = i => (1 - k) ** 2 * a[i] + 2 * k * (1 - k) * b[i] + k * k * c[i], to = i => 2 * (1 - k) * (b[i] - a[i]) + 2 * k * (c[i] - b[i]); return [at(0), at(1), atan2(to(1), to(0))] }
const stem = ([a, b, c], fill, wide) => `<path d="M${a}Q${b} ${c}" fill="none" stroke="${fill}" stroke-width="${wide}" stroke-linecap="round"/>`

// Each one comes from the left edge, in a box of 280 by its height; the right side is the same, turned over.
const FERN = [[-40, 380], [70, 300], [128, 36]], PADS = [[[-40, 330], [70, 300], [120, 150]], [[-40, 360], [90, 380], [168, 296]], [[-40, 250], [20, 200], [44, 70]]]
// How tall each plant is, and its parts: each rocks in its own time (LATE).
const GROWS = {
  eggs: [250, () => `<g>${many(17, i => { const a = i * 2.4, r = 17 * Math.sqrt(i), x = 104 + r * cos(a) * 1.12, y = 118 + r * sin(a); return `<circle cx="${f(x)}" cy="${f(y)}" r="19" fill="#fff" stroke="${EGG}" stroke-width="2"/><circle cx="${f(x + 3 * cos(a))}" cy="${f(y + 3)}" r="6.5" fill="${BODY}"/>` })}</g>`],
  weed: [430, () => Array.from({ length: 6 }, (_, i) => `<g>${blade(-46, 400 - i * 12, -1.28 + i * .19, 350 - (i % 3) * 62, 30, i % 2 ? -26 : 22, i % 2 ? PALE : LEAF)}</g>`)],
  fern: [420, () => `<g>${stem(FERN, DEEP, 5)}${many(12, i => { const [x, y, a] = along(FERN, .16 + i * .07), l = 74 - i * 4.4; return blade(x, y, a - .95, l, 11, -5, i % 2 ? LEAF : PALE) + blade(x, y, a + .95, l, 11, 5, i % 2 ? LEAF : PALE) })}</g>`],
  pads: [420, () => PADS.map((line, i) => { const [x, y] = line[2], r = [46, 34, 27][i]; return `<g>${stem(line, i === 1 ? DEEP : PALE, 7 - i)}<g transform="translate(${x} ${y}) rotate(${[-24, 18, -60][i]})"><path d="M0 0L${f(r * .94)} ${f(-r * .34)}A${r} ${r} 0 1 0 ${f(r * .94)} ${f(r * .34)}z" fill="${i === 1 ? PALE : LEAF}"/><path d="M0 0L${f(-r * .8)} 0M0 0L${f(-r * .4)} ${f(-r * .68)}M0 0L${f(-r * .4)} ${f(r * .68)}" stroke="#fff" stroke-opacity=".6" stroke-width="2.500" stroke-linecap="round"/></g></g>` })],
  snail: [330, () => `<g><path d="M-40 300Q62 286 104 182" fill="none" stroke="${PALE}" stroke-width="9" stroke-linecap="round"/><path d="M20 184Q100 142 206 176 112 214 20 184z" fill="${LEAF}"/><g transform="translate(104 158)"><path d="M-46 8Q-36-4-14-4H18Q27-6 30-20 34-31 43-28 52-23 47-10 41 6 24 9H-40z" fill="#9DBB8C"/><path d="M40-27l1-14M46-25l8-11" stroke="#9DBB8C" stroke-width="3.500" stroke-linecap="round"/><circle cx="-4" cy="-24" r="25" fill="#E6D3AE"/><path d="M-4-24a5 5 0 0 1 9 3 11 11 0 0 1-20 1 16 16 0 0 1 27-13 18 18 0 0 1 4 18" fill="none" stroke="#C4AB7C" stroke-width="4" stroke-linecap="round"/><circle cx="43" cy="-19" r="2.500" fill="#24382E"/></g></g>`],
}
const LATE = { weed: 1.7, pads: 3.4 }, ORDER = ['pads', 'eggs', 'weed', 'fern', 'snail', 'weed', 'pads', 'fern']

/** A tadpole, its head to the right: legs is 0, 2 or 4, and tail its length. The beats of its tail are drawn once, side by side on a strip
 *  that slides behind a window: the graphics card moves it, and the page has nothing to draw while it swims. A strip is 2.7 MB: each
 *  kind (its legs) has one, drawn the first time and shown by all of them, the page built again or not. */
const BEATS = 24, WIDE = 104, HIGH = 68, STRIPS = {}
const stripOf = legs => STRIPS[legs] ??= new Promise(done => {
  const strip = document.createElement('canvas'), sharp = min(2, devicePixelRatio || 1), pen = strip.getContext('2d'), size = legs === 4 ? 32 : legs ? 48 : 54; strip.width = BEATS * WIDE * sharp; strip.height = HIGH * sharp
  const wave = (u, wide, fill) => { pen.beginPath(); for (const side of [-1, 1]) for (let i = 0; i <= 8; i++) { const k = (side < 0 ? i : 8 - i) / 8; pen.lineTo(-8 - size * k, sin(u - k * 4.6) * 9 * k + side * wide * (1 - k) ** .7) } pen.fillStyle = fill; pen.fill() }
  const round = (x, y, rx, ry, fill) => { pen.beginPath(); pen.ellipse(x, y, rx, ry, 0, 0, 2 * PI); pen.fillStyle = fill; pen.fill() }
  for (let n = 0; n < BEATS; n++) {
    const u = n / BEATS * 2 * PI; pen.setTransform(sharp, 0, 0, sharp, (n * WIDE + 70) * sharp, 34 * sharp); pen.lineWidth = 4.5; pen.lineCap = pen.lineJoin = 'round'; pen.strokeStyle = BODY; wave(u, 13, FIN); wave(u, 5, BODY)
    for (let i = 0; i < legs; i++) { const side = i % 2 ? 1 : -1, kick = 4 * sin(u + i); let a = i < 2 ? -8 : 12, b = side * (i < 2 ? 8 : 9); pen.beginPath(); pen.moveTo(a, b); for (const [dx, dy] of i < 2 ? [[-10 - kick, side * 9], [-9, side * -3 - kick * .4]] : [[5, side * 8 + kick * .4], [7, -side]]) pen.lineTo(a += dx, b += dy); pen.stroke() }
    round(4, 0, 19, legs ? 12 : 14, BODY); for (const side of [-1, 1]) { round(14, side * 8, 4.2, 4.2, '#FFE08A'); round(15, side * 8, 2, 2, '#24382E') }
  }
  strip.toBlob(picture => { done(URL.createObjectURL(picture)); strip.width = strip.height = 0 })
})
function tadpole(place, legs) {
  const pane = document.createElement('div'), strip = new Image(BEATS * WIDE, HIGH); pane.className = 'tetard'; strip.alt = ''; strip.style.cssText = 'display:block;max-width:none'; pane.append(strip); place.append(pane); stripOf(legs).then(url => { strip.src = url })
  // (each beat is held, then the next: written so, and not with steps(), Safari gives it to the graphics card too)
  const slides = Array.from({ length: BEATS }, (_, n) => [n, n + .999].map(at => ({ offset: at / BEATS, transform: `translateX(${-n * WIDE}px)` }))).flat(); slides.at(-1).offset = 1
  return { body: pane, beats: strip.animate(slides, { duration: 2 * PI / 5 * 1000, iterations: Infinity }) }
}

export function depths(home, top) {
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches, layer = document.createElement('div'); layer.className = 'profondeur'; layer.setAttribute('aria-hidden', 'true'); home.append(layer)
  const LONG = 20, RATE = 10                                                       // seconds of a way that is given at once, and its points a second
  let built = false, swimmers = [], margin = 0, tall = 0
  const eye = new IntersectionObserver(seen => { for (const e of seen) { e.target.toggleAttribute('data-la', e.isIntersecting); const one = swimmers.find(s => s.place === e.target); if (one) { one.here = e.isIntersecting; rest(one) } } }, { rootMargin: '80px' })
  function grow(what, at, right, scale) {
    const [high, draw] = GROWS[what], plant = document.createElement('div'), parts = [draw()].flat(); plant.className = right ? 'pousse a-droite' : 'pousse'; plant.style.cssText = `top:${at}px;width:${280 * scale}px;height:${high * scale}px`; layer.append(plant); eye.observe(plant)
    parts.forEach((part, i) => { const svg = el('svg', plant, { viewBox: `0 0 280 ${high}`, class: 'berce' }); svg.style.animationDelay = `-${f(i * (LATE[what] ?? 0))}s`; svg.innerHTML = part }); return high * scale
  }
  function build() {
    const from = top.offsetTop + top.offsetHeight, wide = (home.clientWidth - 1120) / 2, high = home.offsetHeight - from; layer.style.top = `${from}px`
    if (built && wide === margin && Math.abs(high - tall) < 700) return; built = true; margin = wide; tall = high                 // a tab that opens moves the bottom only
    eye.disconnect(); swimmers = []; layer.replaceChildren(); if (margin < 58) return
    const scale = min(1.15, max(.34, (margin - 14) / 250)), step = max(430, 620 * scale)
    for (let at = 60, i = 0; at < tall - 430 * scale - 40; at += step, i++) grow(ORDER[i] ?? ORDER[2 + (i - 2) % (ORDER.length - 2)], at + (i < 2 ? 0 : 40 * sin(i * 2.1)), i % 2 === 1, scale)
    for (let at = 0, i = 0; at < tall - 700; at += 520, i++) {                    // the bubbles rise all along the page, on one side then on the other
      const stream = document.createElement('div'), right = i % 2 === 0; stream.className = 'bulles'; stream.style.cssText = `top:${at}px;${right ? 'right' : 'left'}:0;width:${margin}px`
      stream.innerHTML = many(6, k => { const r = 7 + (k * 7 + i * 3) % 17, x = 12 + (k * 37 + i * 23) % 72; return `<i style="left:${x}%;width:${r}px;height:${r}px;--ici:${-60 - (k * 97 + i * 40) % 520}px;animation-duration:${11 + (k * 5 + i) % 8}s;animation-delay:-${(k * 3.7 + i * 1.3) % 17}s"></i>` }); layer.append(stream); eye.observe(stream)
    }
    const n = max(3, Math.round(tall / 1500)); for (let i = 0; i < n; i++) {
      const place = document.createElement('div'), k = (i + .55) / n, legs = k < .5 ? 0 : k < .78 ? 2 : 4, right = i % 2 === 0; place.className = 'nage'; place.style.cssText = `top:${tall * (.045 + .9 * k)}px;${right ? 'right' : 'left'}:0;width:${margin - 10}px`; layer.append(place)
      const one = { place, ...tadpole(place, legs), size: min(.95, max(.42, margin / 260)) * (legs === 4 ? .9 : 1), t: i * 7, x: (margin - 10) / 2, y: 150, turn: right ? PI : 0, fast: 0, goal: null, here: false }; one.beats.pause(); one.body.style.transform = at(one); swimmers.push(one); eye.observe(place)
    }
  }
  const at = ({ x, y, turn, size }) => `translate(${x.toFixed(1)}px,${y.toFixed(1)}px) rotate(${turn.toFixed(3)}rad) scale(${size})`
  /** One small step of its way: it aims at a goal, turns towards it, and slows down after a fright. */
  function step(one, dt) {
    const w = margin - 10, edge = 34 * one.size + 6; one.t += dt; if (!one.goal || hypot(one.goal[0] - one.x, one.goal[1] - one.y) < 24) one.goal = [edge + random() * max(1, w - 2 * edge), 30 + random() * 240]
    const [gx, gy] = one.goal, want = atan2(gy - one.y, gx - one.x), off = atan2(sin(want - one.turn), cos(want - one.turn)); one.fast *= exp(-dt * 1.3); one.turn += off * min(1, dt * (1.4 + 6 * one.fast)); const speed = (15 + 170 * one.fast) * (.75 + .25 * sin(one.t * .8))
    one.x = min(w - edge, max(edge, one.x + cos(one.turn) * speed * dt)); one.y = min(320, max(10, one.y + sin(one.turn) * speed * dt))
  }
  /** Its way for the next seconds, computed at once and given to the graphics card. It comes back here only at the end of it. */
  function swim(one) {
    const way = [{ ...one }]; for (let n = 0; n < LONG * RATE; n++) { for (let k = 0; k < 6; k++) step(one, 1 / RATE / 6); way.push({ x: one.x, y: one.y, turn: one.turn, fast: one.fast, size: one.size, t: one.t, goal: one.goal }) }
    one.way = way; one.beats.playbackRate = 1; const old = one.moves; one.moves = one.body.animate(way.map(p => ({ transform: at(p) })), { duration: LONG * 1000, fill: 'forwards' }); old?.cancel(); one.moves.onfinish = () => swim(one)
  }
  /** Where it is now, from the way it was given. */
  const now = one => { const u = min(LONG * RATE, (one.moves.currentTime ?? 0) / 1000 * RATE), i = min(LONG * RATE - 1, floor(u)), a = one.way[i], b = one.way[i + 1]; return { ...a, x: a.x + (b.x - a.x) * (u - i), y: a.y + (b.y - a.y) * (u - i), turn: a.turn + (b.turn - a.turn) * (u - i) } }
  const rest = one => { const go = one.here && !still && !asleep; for (const it of [one.moves, one.beats]) if (go) it?.play(); else it?.pause(); if (go && !one.moves) swim(one) }
  let asleep = false, checked = 0
  // the mouse that comes close frightens it: it leaves the other way
  addEventListener('pointermove', e => {
    if (e.pointerType !== 'mouse' || e.timeStamp - checked < 60) return; checked = e.timeStamp
    for (const one of swimmers) if (one.here && one.moves) {
      const box = one.place.getBoundingClientRect(), it = now(one), mx = e.clientX - box.x - it.x, my = e.clientY - box.y - it.y; if (hypot(mx, my) > 90 || it.fast > .8) continue
      const w = margin - 10, edge = 34 * one.size + 6; Object.assign(one, it, { fast: 1, goal: [min(w - edge, max(edge, it.x - mx * 2)), it.y - my * 3 - 20] }); swim(one); one.beats.playbackRate = 4; setTimeout(() => { one.beats.playbackRate = 1 }, 1100)
    }
  }, { passive: true })
  new MutationObserver(() => { asleep = 'repos' in document.documentElement.dataset; layer.toggleAttribute('data-dort', asleep); swimmers.forEach(rest) }).observe(document.documentElement, { attributeFilter: ['data-repos'] })
  let later = 0; new ResizeObserver(() => { clearTimeout(later); later = setTimeout(build, 250) }).observe(home)
}
