// Under the water line of the top, the sides of the page go down into the pond: eggs near the surface, tadpoles, then tadpoles with
// legs, and froglets at the bottom, with white bubbles that rise. Every plant has its root out of the screen and comes in by the side:
// its foot is never seen. Everything stays in the margins, behind the page, pale and slow; a tadpole goes away from the pointer.
// Nothing is drawn when the margins are too thin, and nothing moves out of the screen or without movement.
import { el } from './puppet.js'
const { sin, cos, min, max, hypot, atan2, PI, exp, random } = Math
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
const late = i => `style="animation-delay:-${f(i * 1.7)}s"`

// Each one comes from the left edge, in a box of 280 by its height; the right side is the same, turned over.
const FERN = [[-40, 380], [70, 300], [128, 36]], PADS = [[[-40, 330], [70, 300], [120, 150]], [[-40, 360], [90, 380], [168, 296]], [[-40, 250], [20, 200], [44, 70]]]
const GROWS = {
  eggs: [250, () => `<g class="berce">${many(17, i => { const a = i * 2.4, r = 17 * Math.sqrt(i), x = 104 + r * cos(a) * 1.12, y = 118 + r * sin(a); return `<circle cx="${f(x)}" cy="${f(y)}" r="19" fill="#fff" stroke="${EGG}" stroke-width="2"/><circle cx="${f(x + 3 * cos(a))}" cy="${f(y + 3)}" r="6.5" fill="${BODY}"/>` })}</g>`],
  weed: [430, () => many(6, i => `<g class="berce" ${late(i)}>${blade(-46, 400 - i * 12, -1.28 + i * .19, 350 - (i % 3) * 62, 30, i % 2 ? -26 : 22, i % 2 ? PALE : LEAF)}</g>`)],
  fern: [420, () => `<g class="berce">${stem(FERN, DEEP, 5)}${many(12, i => { const [x, y, a] = along(FERN, .16 + i * .07), l = 74 - i * 4.4; return blade(x, y, a - .95, l, 11, -5, i % 2 ? LEAF : PALE) + blade(x, y, a + .95, l, 11, 5, i % 2 ? LEAF : PALE) })}</g>`],
  pads: [420, () => PADS.map((line, i) => { const [x, y] = line[2], r = [46, 34, 27][i]; return `<g class="berce" ${late(i * 2)}>${stem(line, i === 1 ? DEEP : PALE, 7 - i)}<g transform="translate(${x} ${y}) rotate(${[-24, 18, -60][i]})"><path d="M0 0L${f(r * .94)} ${f(-r * .34)}A${r} ${r} 0 1 0 ${f(r * .94)} ${f(r * .34)}z" fill="${i === 1 ? PALE : LEAF}"/><path d="M0 0L${f(-r * .8)} 0M0 0L${f(-r * .4)} ${f(-r * .68)}M0 0L${f(-r * .4)} ${f(r * .68)}" stroke="#fff" stroke-opacity=".6" stroke-width="2.500" stroke-linecap="round"/></g></g>` }).join('')],
  snail: [330, () => `<g class="berce"><path d="M-40 300Q62 286 104 182" fill="none" stroke="${PALE}" stroke-width="9" stroke-linecap="round"/><path d="M20 184Q100 142 206 176 112 214 20 184z" fill="${LEAF}"/><g transform="translate(104 158)"><path d="M-46 8Q-36-4-14-4H18Q27-6 30-20 34-31 43-28 52-23 47-10 41 6 24 9H-40z" fill="#9DBB8C"/><path d="M40-27l1-14M46-25l8-11" stroke="#9DBB8C" stroke-width="3.500" stroke-linecap="round"/><circle cx="-4" cy="-24" r="25" fill="#E6D3AE"/><path d="M-4-24a5 5 0 0 1 9 3 11 11 0 0 1-20 1 16 16 0 0 1 27-13 18 18 0 0 1 4 18" fill="none" stroke="#C4AB7C" stroke-width="4" stroke-linecap="round"/><circle cx="43" cy="-19" r="2.500" fill="#24382E"/></g></g>`],
}
const ORDER = ['pads', 'eggs', 'weed', 'fern', 'snail', 'weed', 'pads', 'fern']

/** A tadpole, its head to the right: legs is 0, 2 or 4, and tail its length. */
function tadpole(place, legs) {
  const svg = el('svg', place, { viewBox: '-70 -34 104 68', class: 'tetard' }), size = legs === 4 ? 32 : legs ? 48 : 54, fin = el('path', svg, { fill: FIN }), tail = el('path', svg, { fill: BODY })
  const leg = Array.from({ length: legs }, () => el('path', svg, { fill: 'none', stroke: BODY, 'stroke-width': 4.5, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' })); el('ellipse', svg, { cx: 4, rx: 19, ry: legs ? 12 : 14, fill: BODY }); for (const side of [-1, 1]) { el('circle', svg, { cx: 14, cy: side * 8, r: 4.2, fill: '#FFE08A' }); el('circle', svg, { cx: 15, cy: side * 8, r: 2, fill: '#24382E' }) }
  const wave = (u, wide) => { const up = [], down = []; for (let i = 0; i <= 8; i++) { const k = i / 8, x = -8 - size * k, y = sin(u - k * 4.6) * 9 * k; up.push(`${x.toFixed(1)} ${(y - wide * (1 - k) ** .7).toFixed(1)}`); down.unshift(`${x.toFixed(1)} ${(y + wide * (1 - k) ** .7).toFixed(1)}`) } return `M${up.join('L')}L${down.join('L')}z` }
  return (u, x, y, turn, scale) => { fin.setAttribute('d', wave(u, 13)); tail.setAttribute('d', wave(u, 5)); leg.forEach((one, i) => { const side = i % 2 ? 1 : -1, back = i < 2, kick = 4 * sin(u * .5 + i); one.setAttribute('d', back ? `M-8 ${side * 8}l${-10 - kick} ${side * 9}l${-9} ${side * -3 - kick * .4}` : `M12 ${side * 9}l5 ${side * 8 + kick * .4}l7 ${side * -1}`) }); svg.style.transform = `translate(${x.toFixed(1)}px,${y.toFixed(1)}px) rotate(${turn.toFixed(3)}rad) scale(${scale})` }
}

export function depths(home, top) {
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches, layer = document.createElement('div'); layer.className = 'profondeur'; layer.setAttribute('aria-hidden', 'true'); home.append(layer)
  let built = false, swimmers = [], margin = 0, tall = 0, mouse = null, runs = false, last = 0
  const eye = new IntersectionObserver(seen => { for (const e of seen) { e.target.toggleAttribute('data-la', e.isIntersecting); const one = swimmers.find(s => s.place === e.target); if (one) one.here = e.isIntersecting } wake() }, { rootMargin: '80px' })
  function grow(what, at, right, scale) {
    const [high, draw] = GROWS[what], svg = el('svg', layer, { viewBox: `0 0 280 ${high}`, width: 280 * scale, height: high * scale, class: right ? 'pousse a-droite' : 'pousse' }); svg.style.top = `${at}px`; svg.innerHTML = draw(); eye.observe(svg); return high * scale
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
      const one = { place, draw: tadpole(place, legs), size: min(.95, max(.42, margin / 260)) * (legs === 4 ? .9 : 1), t: i * 7, x: (margin - 10) / 2, y: 150, turn: right ? PI : 0, fast: 0, goal: null, here: false }; swimmers.push(one); swim(one, 0); eye.observe(place)
    }
  }
  function swim(one, dt) {
    const w = margin - 10, edge = 34 * one.size + 6, box = one.here && mouse ? one.place.getBoundingClientRect() : null; one.t += dt; if (!one.goal || hypot(one.goal[0] - one.x, one.goal[1] - one.y) < 24) one.goal = [edge + random() * max(1, w - 2 * edge), 30 + random() * 240]
    let [gx, gy] = one.goal; if (box) { const mx = mouse[0] - box.x - one.x, my = mouse[1] - box.y - one.y; if (hypot(mx, my) < 90) { one.fast = 1; one.goal = [gx, gy] = [min(w - edge, max(edge, one.x - mx * 2)), one.y - my * 3 - 20] } } one.fast *= exp(-dt * 1.3)
    const want = atan2(gy - one.y, gx - one.x), off = atan2(sin(want - one.turn), cos(want - one.turn)); one.turn += off * min(1, dt * (1.4 + 6 * one.fast)); const speed = (15 + 170 * one.fast) * (.75 + .25 * sin(one.t * .8)); one.x = min(w - edge, max(edge, one.x + cos(one.turn) * speed * dt)); one.y = min(320, max(10, one.y + sin(one.turn) * speed * dt))
    one.beat = (one.beat ?? 0) + dt * (5 + 20 * one.fast); one.draw(one.beat, one.x, one.y, one.turn, one.size)
  }
  function wake() { if (!still && !runs && swimmers.some(one => one.here)) { runs = true; requestAnimationFrame(now => { last = now; turn(now) }) } }
  function turn(now) { const dt = min(.034, (now - last) / 1000); last = now; let any = false; for (const one of swimmers) if (one.here) { any = true; swim(one, dt) } if (any) requestAnimationFrame(turn); else runs = false }
  addEventListener('pointermove', e => { mouse = e.pointerType === 'mouse' ? [e.clientX, e.clientY] : null }, { passive: true })
  new MutationObserver(() => layer.toggleAttribute('data-dort', 'repos' in document.documentElement.dataset)).observe(document.documentElement, { attributeFilter: ['data-repos'] })
  let later = 0; new ResizeObserver(() => { clearTimeout(later); later = setTimeout(build, 250) }).observe(home)
}
