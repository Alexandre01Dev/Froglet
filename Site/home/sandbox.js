// A real sandbox. A script tells the frog what to build, one call at a time: it is compiled and run for good, by the compiler and the machine
// of the page, then the scene plays its calls. The hourglass is the time the game gives it; the pinwheel is the game, which never stops.
import { pantin, el, met as set, mel as mix, borne as clamp, doux as smooth } from './puppet.js'
import { phrase, maison as home } from './words.js'
import { charge, la as ready, compile, lance_ as launch, dis as tell } from './compiler.js'
import { volet as pane } from './code.js'
const { sin, cos, PI, abs, max, min, exp, random } = Math, RAD = PI / 180
const SAND = '#E9C48F', LIGHT = '#F6E0B8', WET = '#DDAF6E', DEEP = '#C08D4F', WOOD = '#BC7B42', DARK = '#A56935', EDGE = '#D08F52', INSIDE = '#8E5A2D'

// ---------- where things stand, in the units of the drawing: for a wide place, and for a phone
const GROUND = 782, BACK = 706, FRONT = 852, BOARD = 50, SLANT = 44, COLUMNS = 7, ROWS = 8
const WIDE = { width: 1620, left: 258, right: 1594, frog: 448, bucket: 688, grid: 776, unit: 88, folder: 126, corner: 1504, glass: .9 }
const PHONE = { width: 1250, left: 176, right: 1232, frog: 332, bucket: 512, grid: 588, unit: 70, folder: 78, corner: 1152, glass: .76 }

/** What the frog does with the calls of a script: one throw for each line that asks for several blocks, one for each block of a loop that never ends. */
function throwsOf(calls, one) {
  const groups = []
  for (const c of calls) { const g = groups.at(-1); if (!one && g && g[0].line === c.line && g[0].what === c.what && g.length < COLUMNS) g.push(c); else groups.push([c]) }
  while (!one && groups.length > 12) {                                            // a long script: she takes several lines at a time
    let k = 0; for (let i = 1; i < groups.length - 1; i++) if (groups[i].length + groups[i + 1].length < groups[k].length + groups[k + 1].length) k = i
    groups.splice(k, 2, [...groups[k], ...groups[k + 1]])
  }
  return groups
}

export function scene(svg) {
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches
  const behind = el('g', svg), wheel = el('g', svg), yard = el('g', svg), castle = el('g', svg), rest = el('g', svg), who = el('g', svg), pail = el('g', svg), front = el('g', svg), glass = el('g', svg), outside = el('g', svg), air = el('g', svg)
  let P = WIDE

  // ---------- the box, the folder, the pinwheel
  let plank = null
  function build() {
    for (const g of [behind, yard, front, outside]) g.replaceChildren()
    const { left: L, right: R, folder: F } = P, l = L + SLANT, r = R - SLANT, top = BACK - BOARD
    el('ellipse', behind, { cx: (L + R) / 2, cy: 922, rx: (R - L) / 2 + 26, ry: 17, fill: '#E4EBDD' }); el('ellipse', behind, { cx: F, cy: 922, rx: 92, ry: 11, fill: '#E4EBDD' })
    // the back board, then the two sides as one sees them from a little above
    el('path', yard, { d: `M${l},${top}H${r}V${BACK + 8}H${l}Z`, fill: DARK })
    el('path', yard, { d: `M${r},${top}L${R},${FRONT - BOARD}V${FRONT}L${r},${BACK}Z`, fill: INSIDE })
    el('path', yard, { d: `M${l},${BACK}C${l + 180},${BACK - 15} ${l + 330},${BACK + 5} ${(l + r) / 2},${BACK - 6}S${r - 170},${BACK - 14} ${r},${BACK}L${R},${FRONT}H${L}Z`, fill: SAND })
    for (const [x, y, w] of [[.06, 22, 120], [.33, 34, 170], [.62, 15, 150], [.86, 44, 110]]) el('path', yard, { d: `M${l + (r - l) * x},${BACK + y}q${w / 2},-15 ${w},0`, fill: 'none', stroke: LIGHT, 'stroke-width': 11, 'stroke-linecap': 'round' })
    for (const [x, y] of [[.03, 52], [.12, 70], [.21, 16], [.29, 60], [.45, 22], [.52, 74], [.7, 60], [.78, 22], [.93, 66], [.97, 24]]) el('circle', yard, { cx: l + (r - l) * x, cy: BACK + y, r: 4.6, fill: DEEP, opacity: .55 })
    el('path', yard, { d: `M${l},${top - 6}H${r}`, stroke: EDGE, 'stroke-width': 17, 'stroke-linecap': 'round' }); el('path', yard, { d: `M${r},${top - 6}L${R - 8},${FRONT - BOARD - 8}`, stroke: EDGE, 'stroke-width': 19, 'stroke-linecap': 'round' })
    plank = el('g', yard)
    // the front board hides the feet of nothing: the sand comes up to it
    el('path', front, { d: `M${L},${FRONT - BOARD}H${R}V906a10,10 0 0 1 -10,10H${L + 10}a10,10 0 0 1 -10,-10Z`, fill: WOOD })
    el('path', front, { d: `M${L + 46},${FRONT + 8}H${R - 46}`, stroke: DARK, 'stroke-width': 6, 'stroke-linecap': 'round' })
    for (const x of [L + 64, R - 64]) for (const y of [FRONT - 18, FRONT + 36]) el('circle', front, { cx: x, cy: y, r: 5.5, fill: INSIDE })
    el('path', front, { d: `M${L + 6},${FRONT - BOARD}H${R - 6}`, stroke: EDGE, 'stroke-width': 20, 'stroke-linecap': 'round' })
    for (const x of [L - 8, R - 34]) { el('rect', front, { x, y: FRONT - BOARD - 26, width: 42, height: 144, rx: 12, fill: DARK }); el('rect', front, { x, y: FRONT - BOARD - 26, width: 42, height: 24, rx: 12, fill: EDGE }) }
    // the folder of the saves, in the grass
    const f = el('g', outside, { transform: `translate(${F} 914) rotate(-5) scale(${P === PHONE ? .82 : 1})` })
    el('path', f, { d: 'M-88,0V-112a13,13 0 0 1 13,-13h42a13,13 0 0 1 11,6l9,13h88a13,13 0 0 1 13,13V0Z', fill: '#E9B23A' }); el('rect', f, { x: -74, y: -101, width: 148, height: 80, rx: 7, fill: '#fff', transform: 'rotate(-2.5)' })
    el('path', f, { d: 'M-90,-72a13,13 0 0 1 13,-13H77a13,13 0 0 1 13,13V-9a13,13 0 0 1 -13,13H-77a13,13 0 0 1 -13,-13Z', fill: '#FFD25A' })
    const name = el('text', f, { y: -29, 'text-anchor': 'middle', 'font-family': '"JB Mono",monospace', 'font-weight': 600, 'font-size': 34, fill: '#7A5A14' }); name.textContent = 'saves'
    for (const [x, s] of [[F - 108, 1], [F + 96, .8], [R + 14, .9]]) el('path', outside, { d: `M${x},920q${-4 * s},${-26 * s} ${-15 * s},${-38 * s}M${x + 9 * s},920q0,${-32 * s} ${3 * s},${-50 * s}M${x + 18 * s},920q${4 * s},${-22 * s} ${15 * s},${-32 * s}`, fill: 'none', stroke: '#86C440', 'stroke-width': 9 * s, 'stroke-linecap': 'round' })
    drawPlank()
  }
  let up = 0, upSpeed = 0                                                         // the left board goes up when a script reaches out
  function drawPlank() {
    const { left: L } = P, l = L + SLANT, h = BOARD + 300 * up, a = BACK - h, b = FRONT - h
    plank.innerHTML = `<path d="M${l},${a}L${L},${b}V${FRONT}L${l},${BACK}Z" fill="${INSIDE}"/>${up > .03 ? `<path d="M${l},${a + 104}L${L},${b + 104}M${l},${a + 206}L${L},${b + 206}" stroke="#74481F" stroke-width="5"/>` : ''}<path d="M${l},${a - 6}L${L + 8},${b - 8}" stroke="${EDGE}" stroke-width="19" stroke-linecap="round"/>`
  }

  // ---------- the pinwheel, planted behind the box
  const mast = el('path', wheel, { fill: 'none', stroke: DARK, 'stroke-width': 13, 'stroke-linecap': 'round' }), sails = el('g', wheel)
  for (let i = 0; i < 4; i++) { const g = el('g', sails, { transform: `rotate(${i * 90})` }); el('path', g, { d: 'M0,0C-10,-52 14,-104 70,-108C92,-109 98,-90 84,-76C60,-52 34,-30 0,0Z', fill: i % 2 ? '#FFD25A' : '#FF6F61' }); el('path', g, { d: 'M0,0C16,-36 44,-74 84,-76C60,-52 34,-30 0,0Z', fill: i % 2 ? '#F2B93B' : '#E2574A' }) }
  el('circle', wheel, { r: 12, fill: '#17382A' }); const pin = wheel.lastChild; let turned = 0

  // ---------- the hourglass
  const BULB = 'M-41,-88H41C44,-52 34,-34 8,-7V7C34,34 44,52 41,88H-41C-44,52 -34,34 -8,7V-7C-34,-34 -44,-52 -41,-88Z', inGlass = el('g', glass), clip = 'sand' + Math.floor(random() * 1e9)
  el('path', el('clipPath', el('defs', inGlass), { id: clip }), { d: BULB }); el('path', inGlass, { d: BULB, fill: '#E3F2EC' })
  const grains = el('g', inGlass, { 'clip-path': `url(#${clip})` }), heaps = [el('path', grains, { fill: '#F2A93B' }), el('path', grains, { fill: '#F2A93B' })], stream = el('path', grains, { stroke: '#F2A93B', 'stroke-width': 6, 'stroke-linecap': 'round', 'stroke-dasharray': '16 7' })
  el('path', inGlass, { d: BULB, fill: 'none', stroke: '#B9DACE', 'stroke-width': 7, 'stroke-linejoin': 'round' }); el('path', inGlass, { d: 'M-27,-70C-28,-52 -24,-42 -15,-31M-27,72C-28,58 -25,48 -19,39', fill: 'none', stroke: '#fff', 'stroke-width': 7, 'stroke-linecap': 'round' })
  for (const s of [-1, 1]) { el('path', inGlass, { d: `M${s * 52},-84V84`, stroke: DARK, 'stroke-width': 9, 'stroke-linecap': 'round' }); el('rect', inGlass, { x: -64, y: s * 98 - 11, width: 128, height: 22, rx: 9, fill: WOOD }) }
  const time = { angle: 0, to: 0, hop: 9, left: 0, runs: false, shake: 0 }  // left: what the upper bulb still holds, 0 to 1
  function drawGlass(dt) {
    time.hop += dt; time.shake *= exp(-dt * 5); const lying = abs(((time.angle % 180) + 180) % 180 - 90) < 45, h = time.hop < .5 ? 150 * 4 * (time.hop / .5) * (1 - time.hop / .5) : 0
    set(inGlass, 'transform', `translate(${P.corner} ${(FRONT - BOARD - 10 - h - P.glass * mix(109, 64, smooth(clamp(1 - abs(((time.angle % 180) + 180) % 180 - 90) / 90, 0, 1)))).toFixed(1)}) rotate(${(time.angle + sin(at * 58) * time.shake * 9).toFixed(2)}) scale(${P.glass})`)
    const over = cos(time.angle * RAD) < 0 ? 1 : 0, full = [over ? 1 - time.left : time.left, over ? time.left : 1 - time.left]   // which bulb is above
    heaps.forEach((p, i) => {                                                     // the sand is level whatever the way the glass stands
      const c = i ? 48 : -48, f = full[i], y = mix(43, -40, f), dip = lying ? 0 : (i === over ? 13 * (time.runs ? 1 : .4) : -15) * min(1, f * 6)
      set(p, 'd', f < .015 ? '' : `M-130,${y}Q0,${y + dip * 2} 130,${y}V130H-130Z`); set(p, 'transform', `translate(0 ${c}) rotate(${(-time.angle).toFixed(2)})`)
    })
    set(stream, 'd', time.runs && time.left > .01 && !lying ? `M0,${over ? 10 : -10}V${over ? -84 : 84}` : ''); set(stream, 'stroke-dashoffset', (-at * 260).toFixed(0))
  }

  // ---------- the bucket and the spade
  const bucket = el('g', pail); el('path', bucket, { d: 'M-56,-108C-60,-160 60,-160 56,-108', fill: SAND }); el('path', bucket, { d: 'M-64,-112H64L50,-8a12,12 0 0 1 -12,10H-38a12,12 0 0 1 -12,-10Z', fill: '#FF6F61' }); el('path', bucket, { d: 'M-52,-64H52', stroke: '#FF9C8F', 'stroke-width': 13, 'stroke-linecap': 'round' }); el('rect', bucket, { x: -72, y: -122, width: 144, height: 22, rx: 11, fill: '#E2574A' }); el('path', bucket, { d: 'M-62,-104C-60,-52 60,-52 62,-104', fill: 'none', stroke: '#F3F6EF', 'stroke-width': 8, 'stroke-linecap': 'round' })
  const heap = el('path', pail, { fill: SAND }); let tipped = 0, tipSpeed = 0
  const mound = el('path', null, { d: 'M-42,14C-34,-6 -18,-20 2,-20S36,-8 44,14Z', fill: SAND }), frog = pantin(who, { sol: GROUND }), spade = el('g', frog.objet)
  el('path', spade, { d: 'M0,34V-92', stroke: WOOD, 'stroke-width': 15, 'stroke-linecap': 'round' }); el('path', spade, { d: 'M-24,38H24', stroke: '#0F5C50', 'stroke-width': 16, 'stroke-linecap': 'round' }); el('path', spade, { d: 'M-36,-96C-36,-108 36,-108 36,-96L33,-152C31,-190 -31,-190 -33,-152Z', fill: '#138A7A' }); el('path', spade, { d: 'M0,-104V-150', stroke: '#2FB59F', 'stroke-width': 9, 'stroke-linecap': 'round' })
  const planted = spade.cloneNode(true); set(planted, 'transform', 'translate(6 -262) rotate(171)'); rest.append(planted); pail.prepend(mound)   // behind her hand, and behind the bucket
  let held = true, grip = 0, dug = 0; const hold = yes => { held = yes; set(spade, 'display', yes ? 'inline' : 'none'); set(planted, 'display', yes ? 'none' : 'inline') }; hold(true)
  const load = el('path', spade, { d: 'M-40,-140C-46,-176 -22,-196 0,-196S46,-176 40,-140C24,-124 -24,-124 -40,-140Z', fill: SAND, opacity: 0 })

  // ---------- what she builds
  let blocks = [], flags = [], ruins = [], spills = [], at = 0; const holes = el('g', castle)
  const pie = (g, u, n) => {                                                       // a pie of wet sand, out of a bucket: a little narrower at the top
    const w = u / 2 - 1, t = w - 5, h = u - 2, r = 11, k = i => ((n * 37 + i * 53) % 97) / 97
    const teeth = el('path', g, { d: [-1, 0, 1].map(i => `M${i * (t - 11) - 10},${-h + 6}v-13a5,5 0 0 1 5,-5h10a5,5 0 0 1 5,5v13Z`).join(''), fill: WET, display: 'none' })
    el('path', g, { d: `M${-w},-4L${-t},${-h + r}Q${-t + 1},${-h} ${-t + r},${-h}H${t - r}Q${t - 1},${-h} ${t},${-h + r}L${w},-4Q${w},0 ${w - 5},0H${-w + 5}Q${-w},0 ${-w},-4Z`, fill: WET })
    el('path', g, { d: `M${-t + 9},${-h + 8}H${t - 9}`, stroke: LIGHT, 'stroke-width': 9, 'stroke-linecap': 'round' }); el('path', g, { d: `M${-w + 7},-4H${w - 7}`, stroke: DEEP, 'stroke-width': 5, 'stroke-linecap': 'round', opacity: .55 })
    for (let i = 0; i < 4; i++) el('circle', g, { cx: ((k(i) - .5) * w * 1.4).toFixed(1), cy: (-h * (.16 + .5 * k(i + 7))).toFixed(1), r: (2.6 + 1.8 * k(i + 3)).toFixed(1), fill: DEEP, opacity: .7 }); return teeth
  }
  /** What nobody writes in a script: teeth on what is open to the sky, and a door or a window where the sand goes around a hole. */
  function dress() {
    const lies = (c, r) => blocks.some(b => b.fly === null && b.col === c && b.row === r); holes.replaceChildren()
    for (const b of blocks) if (b.fly === null) { const bare = !lies(b.col, b.row + 1); if (bare !== b.bare) { b.bare = bare; set(b.teeth, 'display', bare ? 'inline' : 'none') } }
    for (let c = 1; c < COLUMNS - 1; c++) for (let r = 0; r < ROWS - 1; r++) if (!lies(c, r) && lies(c, r + 1) && lies(c - 1, r) && lies(c + 1, r)) {
      const u = P.unit, x = P.grid + (c + .5) * u, y = GROUND - r * u, w = u * (r ? .22 : .33), h = u * (r ? .66 : .84), f = r ? u * .16 : 0
      el('rect', holes, { x: x - u / 2 - 4, y: y - u - 4, width: u + 8, height: u + 4, fill: WET }); el('path', holes, { d: `M${x - w},${y - f}V${y - h + w}a${w},${w} 0 0 1 ${2 * w},0V${y - f}Z`, fill: '#6B4423' })
    }
  }
  const leaf = g => { el('path', g, { d: 'M0,4C-5,-50 5,-90 0,-146', fill: 'none', stroke: DARK, 'stroke-width': 10, 'stroke-linecap': 'round' }); const l = el('g', g); el('path', l, { d: 'M0,-142C22,-186 92,-184 126,-146C92,-112 24,-108 0,-142Z', fill: '#86C440' }); el('path', l, { d: 'M6,-143Q58,-150 104,-146M42,-147L58,-163M62,-148L78,-133', fill: 'none', stroke: '#5B9A28', 'stroke-width': 5, 'stroke-linecap': 'round' }); return l }
  const has = (c, r) => blocks.some(b => b.col === c && b.row === r)
  const topOf = (c, under = 99) => blocks.reduce((m, b) => b.col === c && b.row < under ? max(m, b.row + 1) : m, 0)
  /** Where a call ends: in its place when something holds it, else straight down to what is under it, or beside the box. */
  function placeOf({ x, y }) {
    if (x < 0 || x >= COLUMNS) return null; y = max(0, y)
    const held = y < ROWS && (y === 0 || has(x, y - 1) || has(x - 1, y) || has(x + 1, y)), row = held || has(x, y) ? y : topOf(x, y); return row < ROWS ? row : null
  }
  const puff = (x, y, n, wide = 60, colour = SAND) => { for (let i = 0; i < n; i++) { const a = (random() - .5) * 2, e = el('circle', air, { r: 5 + 5 * random(), fill: colour }); e.v = [x + a * wide * .6, y - 4, a * 190, -60 - 190 * random(), 0, .34 + .3 * random()] } }

  function drop(c, i, from, fast) {                                               // one call flies from the spade to its place
    const u = P.unit, row = placeOf(c), g = el('g', air), n = blocks.length + spills.length + 1
    if (c.what === 'flag') { const cloth = leaf(g); flags.push({ g, cloth, col: clamp(c.x, 0, COLUMNS - 1), row: c.x < 0 || c.x >= COLUMNS ? 0 : topOf(c.x, max(0, c.y) + .5), lost: c.x < 0 || c.x >= COLUMNS, x: c.x, fly: -i, time: fast ? .001 : .52, from, bend: 0, speed: 0, tall: false }); return }
    const teeth = pie(g, u, n); if (row === null) { const side = c.x < 0 ? -1 : 1; spills.push({ g, fly: -i, time: fast ? .001 : .7, from, to: [side < 0 ? P.left - 30 - 46 * (abs(c.x) % 3) : P.right + 34 + 24 * (c.x % 3), 908], spin: side * 300 }); return }
    const old = blocks.find(b => b.col === c.x && b.row === row); const b = { g, teeth, col: c.x, row, fly: -i, time: fast ? .001 : .5 + .03 * row, from, s: 0, v: 0, again: old, tilt: ((n * 31) % 9 - 4) * .28, spin: n % 2 ? 360 : -360, line: c.line }; if (old) old.gone = b; blocks.push(b)
  }
  const spot = b => [P.grid + (b.col + .5) * P.unit, GROUND - b.row * P.unit]
  function land(b) {                                                              // it comes down with its weight: it flattens, and what is under it feels it
    castle.append(b.g); b.v = -7.5; b.fly = null; const [x, y] = spot(b); puff(x, y, 5, P.unit); if (b.again) { b.again.g.remove(); blocks = blocks.filter(o => o !== b.again); b.again = null } dress()
    for (const o of blocks) if (o.fly === null && o !== b) { const d = b.row - o.row; if (o.col === b.col && d > 0) o.v -= 4.4 * .72 ** d; else if (abs(o.col - b.col) === 1 && !d) o.v -= 1.2 }
  }
  function drawCastle(dt) {
    const u = P.unit, columns = Array.from({ length: COLUMNS }, () => [])
    for (const b of [...blocks]) {
      if (b.fly !== null) {
        b.fly += dt; if (b.fly < 0) { set(b.g, 'opacity', 0); continue } set(b.g, 'opacity', 1); const k = min(1, b.fly / b.time), [x, y] = spot(b), high = max(62, min(b.from[1], y - u) - max(56, 150 - 15 * b.row))
        if (k >= 1) { land(b); columns[b.col][b.row] = b; continue }
        const Y = arc(b.from[1], y, high, k), z = mix(.35, 1, min(1, k * 1.7)); set(b.g, 'transform', `translate(${mix(b.from[0], x, k).toFixed(1)} ${Y.toFixed(1)}) rotate(${((1 - k) * b.spin * .5).toFixed(1)} 0 ${(-u / 2 * z).toFixed(1)}) scale(${z.toFixed(3)})`)
      } else columns[b.col][b.row] = b
    }
    const heights = columns.map(c => c.length)
    columns.forEach((c, i) => {
      let y = GROUND, last = -1; const alone = max(heights[i - 1] ?? 0, heights[i + 1] ?? 0)
      c.forEach((b, r) => {
        if (!b) return; b.v += (-420 * b.s - 15 * b.v) * dt; b.s = clamp(b.s + b.v * dt, -.34, .2); if (last !== r - 1) y = GROUND - r * u; last = r
        const free = max(0, r - alone + 1), sway = free > 2 ? (free - 2) ** 1.7 * (1.1 * sin(at * 2.3 + i) + 2.2 * wobble * sin(at * 9)) : 0
        set(b.g, 'transform', `translate(${(spot(b)[0] + sway).toFixed(1)} ${y.toFixed(1)}) rotate(${(b.tilt + sway * .12).toFixed(2)}) scale(${(1 - b.s * .55).toFixed(3)} ${(1 + b.s).toFixed(3)})`); y -= u * (1 + b.s); b.top = [spot(b)[0] + sway, y]
      })
    })
    for (const f of flags) {
      f.fly += dt; const under = columns[f.col]?.[f.row - 1], x = f.lost ? (f.x < 0 ? P.left - 70 : P.right + 40) : under?.top?.[0] ?? P.grid + (f.col + .5) * u, y = f.lost ? 912 : under?.top?.[1] ?? GROUND - f.row * u; if (f.fly < 0) { set(f.g, 'opacity', 0); continue } set(f.g, 'opacity', 1); const k = min(1, f.fly / f.time)
      if (k >= 1 && !f.tall) { f.tall = true; f.speed = 520; castle.append(f.g); puff(x, y, 4, 30); if (under) under.v -= 4 }
      f.speed += (-190 * f.bend - 5.2 * f.speed) * dt; f.bend += f.speed * dt; const wind = 4 * sin(at * 3.1) + 2 * sin(at * 7.3)
      set(f.g, 'transform', f.tall ? `translate(${x.toFixed(1)} ${(y + 6).toFixed(1)}) rotate(${(f.bend * .35 + 1.5).toFixed(2)})` : `translate(${mix(f.from[0], x, k).toFixed(1)} ${arc(f.from[1], y, min(max(140, min(f.from[1], y) - 210), y - 20), k).toFixed(1)}) rotate(${((1 - k) * -400).toFixed(1)} 0 -70)`); set(f.cloth, 'transform', `translate(0 -142) rotate(${(wind + f.bend * .5).toFixed(2)}) skewY(${(wind * .8).toFixed(2)}) translate(0 142)`)
    }
    for (const s of [...spills]) {
      if (s.fly === null) continue; s.fly += dt; if (s.fly < 0) { set(s.g, 'opacity', 0); continue } set(s.g, 'opacity', 1); const k = min(1, s.fly / s.time)
      if (k >= 1) { s.fly = null; puff(...s.to, 8, 40, WET); s.g.replaceChildren(); el('path', s.g, { d: 'M-46,4C-34,-14 -18,-34 2,-36S34,-12 48,4Z', fill: WET }); el('path', s.g, { d: 'M-16,-18Q0,-30 16,-20', fill: 'none', stroke: SAND, 'stroke-width': 8, 'stroke-linecap': 'round' }); set(s.g, 'transform', `translate(${s.to[0]} ${s.to[1]})`); outside.append(s.g); const L = spills.filter(o => o.fly === null); if (L.length > 6) { L[0].g.remove(); spills.splice(spills.indexOf(L[0]), 1) } continue }
      set(s.g, 'transform', `translate(${mix(s.from[0], s.to[0], k).toFixed(1)} ${arc(s.from[1], s.to[1], min(s.from[1], 420) - 160, k).toFixed(1)}) rotate(${(k * s.spin).toFixed(1)} 0 ${-u / 2})`)
    }
    for (const r of [...ruins]) {                                                  // the old castle goes back to sand
      r.t += dt; const k = clamp(r.t / .42, 0, 1); if (r.t < 0) continue; if (k >= 1) { r.g.remove(); ruins.splice(ruins.indexOf(r), 1); continue }
      if (r.flag) { set(r.g, 'transform', `translate(${r.x} ${mix(r.y, GROUND, k * k)}) rotate(${70 * k})`); set(r.g, 'opacity', 1 - k * k); continue }
      if (!r.said && k > .55) { r.said = 1; puff(r.x, GROUND - 6, 3, u) } set(r.g, 'transform', `translate(${r.x} ${mix(r.y, GROUND, k * k).toFixed(1)}) scale(${(1 + .35 * k).toFixed(3)} ${(1 - .94 * k * k).toFixed(3)})`)
    }
  }
  /** The height of a throw that leaves from a, comes down on b and goes up to the top, at k of its way. */
  const arc = (a, b, top, k) => { const A = a - top, B = b - top, m = Math.sqrt(A) / (Math.sqrt(A) + Math.sqrt(B)); return top + (k < m ? A * ((m - k) / m) ** 2 : B * ((k - m) / (1 - m)) ** 2) }
  function crumble() {
    for (const b of blocks) { if (b.fly !== null) { b.g.remove(); continue } const [x, y] = b.top ?? spot(b); ruins.push({ g: b.g, x, y: b.top ? y + P.unit : y, t: -.02 * b.col - .012 * (ROWS - b.row) }) }
    for (const f of flags) if (f.tall) ruins.push({ g: f.g, flag: true, x: P.grid + (f.col + .5) * P.unit, y: GROUND - f.row * P.unit, t: 0 }); else f.g.remove()
    for (const s of spills) s.g.remove(); blocks = []; flags = []; spills = []; holes.replaceChildren()
  }

  // ---------- the frog, and the script she follows
  let mood = 'idle', since = 0, wobble = 0, tilt = 20, now = null, gaze = 400, puffed = 0, next = 'build'
  const go = m => { mood = m; since = 0 }
  const stand = { x: 0, y: 0, hx: 0, hh: 236, lean: 2, cb: 0, tete: 2, px: 10, py: 0, ir: 1, ferme: 0, p1x: 60, p1y: 0, g1: 1, p2x: -48, p2y: 0, g2: 1, m1x: 118, m1y: 96, h1: .16, m2x: -56, m2y: 168, h2: -.1, sx: 1, rot: 0 }
  const blade = (far = 158) => { const [x, y] = frog.dehors(frog.mains[0]); return [x + far * sin(tilt * RAD), y - far * cos(tilt * RAD)] }
  /** The pose whose front hand is on the spade that stands in the bucket. */
  const toBucket = v => { const a = v.lean * RAD; return { ...v, m1x: P.bucket + 8 - P.frog - v.x - 270 * sin(a), m1y: GROUND - 256 - (GROUND + 85 - v.hh - 270 * cos(a)), h1: .1 } }

  function image(dt) {
    at += dt; since += dt; wobble *= exp(-dt * 1.6); const breath = sin(at * 1.5), s = now; let v = { ...stand }, rate = 11, angle = 24 + 3 * breath, loaded = 0, both = 0, stuck = 0
    const near = max(...[0, 1, 2, 3].map(c => P.grid + c * P.unit < P.frog + 480 ? topOf(c) * P.unit : 0)), back = smooth(clamp((near - 400) / 190, 0, 1)); v.x = (P === PHONE ? -60 : -88) * back   // a high tower under her nose: she steps back
    if (mood === 'idle' || mood === 'done') {
      const O = sin(at * .55), d = mood === 'done' && since < 1.5
      if (d) { const j = abs(sin(since * 7.4)); v = { ...v, y: -46 * j * (1 - since / 1.6), hh: 238, tete: -9, lean: -3, ferme: 1, m1x: 196, m1y: 44 - 26 * j, h1: .12, m2x: -150, m2y: -120 - 20 * j, h2: -.14 }; angle = 52 + 12 * sin(since * 14); rate = 18 }
      else if (mood === 'done') { v = { ...v, hh: 238 - 4 * breath, lean: -3 + breath, tete: -3 + 2 * breath, px: O > .75 ? -13 : 13, py: 6, ferme: O < -.55 ? 1 : 0, m1x: 122, m1y: 212 + 3 * breath, h1: .05, m2x: -74, m2y: 116, h2: -.38 }; angle = 177; stuck = since > 1.8 }   // she leans on the spade, and looks at her castle
      else v = { ...v, hh: 236 - 5 * breath, lean: 1 + breath, tete: 2 + 2 * breath, px: O > .6 ? -14 : 11, py: O < -.5 ? -9 : 4, m1y: 96 + 4 * breath, m2x: -74, m2y: 122, h2: -.34 }
    } else if (mood === 'build') {
      if (s.many && !s.thrown && since / s.pace > .5 && s.clock > s.lasts - .75) since = .5 * s.pace      // there is no time left for this one: it stays on the spade
      const g = s.groups[s.i], u = g ? since / s.pace : 1
      if (!g) { v = { ...v, hh: 232, tete: 0, lean: 4, px: 13, py: clamp((gaze - 420) / 24, -15, 10) } }
      else {
        const dig = u < .4 ? smooth(clamp(u / .3, 0, 1)) : 1 - smooth(clamp((u - .4) / .16, 0, 1)), lift = smooth(clamp((u - .4) / .16, 0, 1)) * (1 - smooth(clamp((u - .72) / .28, 0, 1)))
        v = { ...v, hh: 232 - 26 * dig + 6 * lift, lean: 3 + 15 * dig - 9 * lift, cb: -8 * dig, tete: 1 + 7 * dig - 9 * lift, p1x: 72, p2x: -58, m1x: mix(150, P.bucket - P.frog - 107 - v.x, dig) + 26 * lift, m1y: 78 + 26 * dig - 30 * lift, h1: .12, h2: -.17, px: 13, py: dig > .5 ? 10 : clamp((gaze - 420) / 24, -15, 10), ir: 1.04 }
        angle = mix(mix(74, 172, dig), 38, lift); rate = 26; both = 1; loaded = u > .26 && u < .53 ? 1 : 0; if (u > .24 && !s.dug) { s.dug = true; tipSpeed = 190; puff(P.bucket + 10, GROUND - 128, 3, 40) }
        if (u > .52 && !s.thrown) { s.thrown = true; g.forEach((c, i) => drop(c, i * min(.075, .3 / g.length), blade())); s.line?.(g[0].line); if (s.many) wobble = min(1.4, wobble + .3) }
        if (u >= 1) { s.i++; s.dug = s.thrown = false; since -= s.pace; if (s.quicker) s.pace *= s.quicker }
      }
      if (s.i || since > 0 || !g) { s.clock += dt; time.left = max(0, 1 - s.clock / s.lasts); time.runs = true } const last = [...blocks, ...flags].filter(b => b.fly !== null && b.fly > 0).at(-1); if (last) gaze = GROUND - (last.row + 1) * P.unit; else if (blocks.length) gaze = mix(gaze, GROUND - topOf(blocks.at(-1).col) * P.unit, 1 - exp(-dt * 5))
      if (s.end === 'stopped' ? s.clock >= s.lasts : !g && ![...blocks, ...flags, ...spills].some(b => b.fly !== null && !b.tall)) finish()
    } else if (mood === 'spent') {                                                 // the hourglass is empty: her arms fall, she catches her breath
      const b = sin(since * 5.2) * exp(-since * .28); v = { ...v, hh: 208 + 9 * b, lean: 15 - 7 * back + 3 * b, cb: -14, tete: 15 + 4 * b, m1x: 78, m1y: 190 - 9 * b, h1: .08, h2: -.12, px: 8, py: 6, ferme: since > .5 && since < 3.2 ? 1 : 0 }; angle = 174; rate = 9; both = 1; stuck = since > .45
      puffed -= dt; if (puffed < 0 && since < 5) { puffed = 1.18; const [x, y] = frog.ici(606, 150), e = el('path', air, { d: 'M-3,24a24,24 0 0 1 6,-47a31,31 0 0 1 57,-1a24,24 0 0 1 5,48Z', fill: '#D3E5DD' }); e.v = [x, y, 78, -30, 0, 1.15]; e.breath = 1 }
    } else if (mood === 'sneak') {                                                 // she leaves the spade in the bucket, looks away, and her other hand goes over the edge
      const a = smooth(clamp((since - .5) / .75, 0, 1)), x = P.folder - P.frog; v = { ...v, x: v.x * (1 - a), hh: 232 - 58 * a, lean: 2 - 23 * a, cb: 14 * a, tete: 1 + 9 * a, px: since > .95 ? -15 : 13, py: since > .95 ? 9 : -10, m1x: 40, m1y: 172, m2x: mix(-50, x + 96, a), m2y: mix(170, 356 + 12 * sin(since * 16) * a, a), h2: mix(-.1, -.06, a), p1x: 66, p2x: -84 * a - 48 * (1 - a) }; rate = 12
      if (held) { v = toBucket({ ...v, hh: 216, lean: 14, tete: 6, px: 13, py: 9 }); angle = 171; rate = 20; if (since > .27) { hold(false); tipSpeed = 150; puff(P.bucket + 6, GROUND - 126, 4, 44) } }
      if (since > 1.52) { upSpeed = 21; go('refused'); frog.P.ec = .4; s.done() }
    } else if (mood === 'take') {                                                  // back to her spade
      v = toBucket({ ...v, hh: 214, lean: 15, tete: 6, p1x: 72, p2x: -58, px: 13, py: 9 }); rate = { _: 17, x: 17 }; angle = 171
      if (since > .36) { hold(true); tilt = 171; tipSpeed = 190; puff(P.bucket + 6, GROUND - 126, 4, 44); go(next) }
    } else if (mood === 'refused') {                                               // the board comes up under her arm: she jumps, and sits down in the sand
      const k = clamp(since / .46, 0, 1); v = k < 1 ? { ...v, y: -150 * 4 * k * (1 - k), hh: mix(220, 40, k), lean: -16, tete: -14, ir: 1.24, m1x: 150, m1y: -120, m2x: -96, m2y: -170, h2: -.2, p1x: 150, p1y: 60, p2x: 90, p2y: 90, px: -12, py: -4 }
        : { ...v, x: 34, hh: 30, lean: -17 + breath, cb: -4, tete: 9 + 2 * breath, p1x: 178, p1y: 0, p2x: 150, p2y: 0, g1: 1.1, g2: 1.1, m1x: -40, m1y: 226, h1: -.18, m2x: -84, m2y: 206, h2: -.18, px: since < 2.6 ? -15 : sin(at * .6) > .3 ? -15 : 10, py: since < 2.6 ? 2 : 6, ir: since < 1.6 ? 1.2 : 1 }
      rate = k < 1 ? { _: 24, y: 60 } : { _: 16, y: 60 }; if (k >= 1 && !s.sat) { s.sat = true; frog.P.ec = .9; puff(frog.P.x + 20, GROUND, 14, 130) }
    } else if (mood === 'puzzled') {                                               // something is wrong: she looks at her spade
      const a = smooth(min(1, since * 5)) * (1 - smooth(clamp((since - 1.7) / .3, 0, 1))); v = { ...v, tete: 2 + 10 * a, lean: 2 - 3 * a, px: 14, py: mix(4, 12, a), ir: 1 + .09 * a, m1x: mix(118, 204, a), m1y: mix(96, 112, a) }; angle = mix(24, 6 + 17 * sin(since * 9), a); if (since > 2.1) go('idle')
    }
    else if (mood === 'crumble') {                                                 // she jumps, and where she lands the old castle goes back to sand
      const k = clamp((since - .1) / .26, 0, 1); v = { ...v, y: -104 * 4 * k * (1 - k), hh: k <= 0 ? 196 : 236, lean: k <= 0 ? 9 : 2, tete: k > 0 && k < 1 ? -9 : 5, p1x: 66, p1y: k > 0 && k < 1 ? 46 : 0, p2x: -52, p2y: k > 0 && k < 1 ? 30 : 0, m1x: 176, m1y: k > 0 && k < 1 ? 20 : 96, m2x: -120, m2y: k > 0 && k < 1 ? -60 : 120, h2: -.16, px: 13, py: 7 }; angle = 52; rate = { _: 30, y: 90 }
      if (k >= 1 && !s.fell) { s.fell = true; crumble(); wobble = 0; frog.P.ec = 1; puff(P.frog, GROUND, 9, 130); tipSpeed = 160 } if (since > .66) go('build')
    }
    v.x += P.frog; frog.vers(v, dt, typeof rate === 'number' ? { _: rate, x: 9 } : { x: 9, ...rate }); tilt = mix(tilt, angle, 1 - exp(-dt * (mood === 'build' ? 34 : mood === 'sneak' ? 20 : 12)))
    grip = mix(grip, both, 1 - exp(-dt * 16)); if (grip > .01) { const F = frog.P; F.m2x = mix(F.m2x, F.m1x - 34 * sin(tilt * RAD), grip); F.m2y = mix(F.m2y, F.m1y + 34 * cos(tilt * RAD), grip) }   // her other hand holds the end of the spade
    frog.pas(dt); const hand = frog.mains[0]; set(spade, 'transform', `translate(${hand[0].toFixed(1)} ${hand[1].toFixed(1)}) rotate(${tilt.toFixed(1)})`); set(load, 'opacity', loaded)
    dug = mix(dug, stuck ? 1 : 0, 1 - exp(-dt * (stuck ? 12 : 30))); const foot = blade(190); set(mound, 'transform', `translate(${foot[0].toFixed(1)} ${foot[1].toFixed(1)}) scale(${dug.toFixed(3)})`)
    // the things around
    turned += dt * (150 + 46 * sin(at * .7) + 26 * sin(at * 1.9)); const mx = P.corner + 6, my = 372; set(mast, 'd', `M${mx + 10},${BACK - 20}Q${mx + 12},${my + 160} ${mx + 2 * sin(at * .9)},${my}`); set(sails, 'transform', `translate(${mx} ${my}) rotate(${(turned % 360).toFixed(1)})`); set(pin, 'transform', `translate(${mx} ${my})`)
    tipSpeed += (-300 * tipped - 9 * tipSpeed) * dt; tipped += tipSpeed * dt; for (const g of [bucket, rest]) set(g, 'transform', `translate(${P.bucket} ${GROUND + 6}) rotate(${(tipped * .5).toFixed(2)})`)
    if (up || upSpeed || mood === 'refused') { const to = mood === 'refused' ? 1 : 0; upSpeed += (240 * (to - up) - 15 * upSpeed) * dt; up = max(0, up + upSpeed * dt); if (!to && up < .004 && abs(upSpeed) < .1) up = upSpeed = 0; drawPlank() }
    const d = time.to - time.angle; time.angle += clamp(d * 11, -900, 900) * dt; if (abs(d) < .2) time.angle = time.to
    drawCastle(dt); drawGlass(dt)
    for (const c of [...air.childNodes]) { const k = c.v; if (!k) continue; k[4] += dt; if (k[4] < 0) continue; if (!c.breath) k[3] += 900 * dt; k[0] += k[2] * dt; k[1] += k[3] * dt; const z = k[4] / k[5]; if (z > 1) { c.remove(); continue } set(c, 'transform', `translate(${k[0].toFixed(1)} ${k[1].toFixed(1)}) scale(${(c.breath ? .6 + z : 1 - z * .5).toFixed(2)})`); set(c, 'opacity', (1 - z * z).toFixed(2)) }
  }
  function finish() {
    const s = now; time.runs = false; if (s.end === 'stopped') { time.left = 0; time.shake = 1; if (s.many) { const a = frog.dehors(frog.mains[0]); puff(a[0] + 150 * sin(tilt * RAD), a[1] - 150 * cos(tilt * RAD), 9, 50) } go('spent'); puffed = .5; wobble = max(wobble, 1) } else { time.to += 90; go(s.end === 'failed' ? 'puzzled' : 'done') } s.done()
  }

  /** Plays a script: its calls, then how it ends: 'done', 'stopped' (it took too long), 'failed' or 'refused'. line(n) follows the code, done() comes with the end. */
  function play({ calls = [], end = 'done', shown = false, line, done = () => {} }) {
    const refused = end === 'refused', many = end === 'stopped' && calls.length > 40, groups = refused ? [] : throwsOf(calls, many), pace = many ? .74 : clamp(4 / (groups.length || 1), .34, .68)
    if (refused && !calm) hurry()                                                  // nothing of it was loaded: what the script before asked for stays
    now = { groups, i: 0, pace, end, many, quicker: many && .9, clock: 0, lasts: end === 'stopped' ? (many ? 4.95 : max(3, groups.length * pace + 1.2)) : 7.5, line, done }
    if (calm) { if (!refused) { for (const g of [...ruins, ...blocks, ...flags, ...spills]) g.g.remove(); blocks = []; flags = []; ruins = []; spills = []; holes.replaceChildren() } still(now); return }
    time.runs = false; if (refused) { go('sneak'); if (!held) since = .5 }
    else {
      time.to = Math.round(time.to / 180) * 180 + 180; time.hop = 0; time.left = 1
      next = blocks.length || flags.length || spills.length ? 'crumble' : 'build'; if (!held) go('take'); else { go(next); if (next === 'build') since = -.35 }
    }
    const { top, bottom } = svg.getBoundingClientRect(); if (watched && !shown && (bottom < 0 || top > innerHeight)) for (let i = 0; i < 900 && busy(); i++) image(1 / 60)   // nobody looks at the scene: straight to its end, which is said beside the code
  }
  const busy = () => mood === 'build' || mood === 'crumble' || mood === 'sneak' || mood === 'take'
  /** Another script comes before she is done with this one: the rest of its sand falls in its place at once. */
  function hurry() {
    if (!busy() || mood === 'sneak' || now.many) return; if (!now.fell && (mood === 'crumble' || mood === 'take' && next === 'crumble')) crumble()
    now.groups.slice(now.i + (now.thrown ? 1 : 0)).flat().forEach((c, i) => drop(c, i * .018, blade()))
  }
  /** The end of a script, at once and without a movement. */
  function still(s) {
    hold(s.end !== 'refused'); const n = s.many ? 8 : s.groups.length; for (const g of s.groups.slice(0, n)) for (const c of g) { drop(c, 0, [P.bucket, 600], true); drawCastle(.02) } s.i = n; s.thrown = true
    if (s.end === 'refused') { up = 1; go('refused'); s.sat = true; since = 4 } else { time.left = s.end === 'stopped' ? 0 : .55; time.angle = time.to = s.end === 'stopped' ? 180 : 90; go(s.end === 'stopped' ? 'spent' : 'done'); since = s.end === 'stopped' ? .4 : 9 }
    settle(); s.done()
  }
  const settle = () => { for (let i = 0; i < 90; i++) image(1 / 60); for (const c of [...air.childNodes]) if (c.v) c.remove() }

  const frame = wide => { const next = wide ? WIDE : PHONE, moved = next !== P || !plank; P = next; set(svg, 'viewBox', `0 -20 ${P.width} 956`); if (moved) { build(); frog.P.x = P.frog; if (calm) settle() } }
  frame(true); image(.001)
  let watched = false, seen = false, runs = false, before = 0
  const loop = t => {                                                             // a slow machine draws fewer images, and the story keeps its pace
    if (!seen) { runs = false; return } let left = min(.25, (t - before) / 1000 || .016); before = t
    for (; left > 0; left -= .034) image(min(.034, left)); requestAnimationFrame(loop)
  }
  return {
    frame, play, calm, pull: (a, f) => frog.tire(a, f), puzzled() { if (!calm && !busy() && mood !== 'refused') go('puzzled') },
    advance(s) { for (let i = 0; i < s * 60; i++) image(1 / 60) },
    start() { if (calm) return; watched = true; new IntersectionObserver(e => { seen = e.at(-1).isIntersecting; if (seen && !runs) { runs = true; requestAnimationFrame(t => { before = t; loop(t) }) } }, { rootMargin: '150px' }).observe(svg) },
  }
}

// ---------- the scripts, and the game that loads them
const API = `export interface Sand {
    fun block(x: Int, y: Int);
    fun flag(x: Int, y: Int);
}
export interface Mod { fun build(sand: Sand); }
`
const GAME = file => `include std.plugins as plugins;
import api.{Mod, Sand};
import scene.{pour, plant};

/// ${phrase('sandDoc')}
class Box : Sand {
    fun block(x: Int, y: Int) { pour(x, y); }
    fun flag(x: Int, y: Int) { plant(x, y); }
}

const file = "${file}bc";
try {
    const mod = plugins.load<Mod>(file, fuel: 10000);
    mod.build(Box());
} catch (error: Error) { print(error.code); }`
const rows = (line, xs, ys) => ys.flatMap(y => xs.map(x => ({ what: 'block', x, y, line })))
// `known` is what each script gives as it stands: shown when nobody has touched the code yet, for the compiler only comes when it is needed
export const SCRIPTS = [{
  file: 'castle.flet', name: 'sandCastle', code: `import api.{Mod, Sand};

export class Castle : Mod {
    fun build(sand: Sand) {
        const top = 4;

        for (x in 0..3) { sand.block(x, 0); }
        for (x in 4..7) { sand.block(x, 0); }
        for (x in 0..7) { sand.block(x, 1); }
        for (y in 2..top) { sand.block(0, y); }
        for (y in 2..top) { sand.block(6, y); }
        sand.flag(3, 2);
    }
}`, known: { end: 'done', calls: [...rows(7, [0, 1, 2], [0]), ...rows(8, [4, 5, 6], [0]), ...rows(9, [0, 1, 2, 3, 4, 5, 6], [1]), ...rows(10, [0], [2, 3]), ...rows(11, [6], [2, 3]), { what: 'flag', x: 3, y: 2, line: 12 }] },
}, {
  file: 'tower.flet', name: 'sandLoop', code: `import api.{Mod, Sand};

export class Tower : Mod {
    fun build(sand: Sand) {
        var y = 0;
        while (true) {
            sand.block(3, y);
            y += 1;
        }
    }
}`, known: { end: 'stopped', calls: Array.from({ length: 300 }, (_, y) => ({ what: 'block', x: 3, y, line: 7 })), line: 7 },
}, {
  file: 'curious.flet', name: 'sandCurious', code: `include std.fs as fs;
import api.{Mod, Sand};

export class Curious : Mod {
    fun build(sand: Sand) {
        sand.block(3, 0);
        print(fs.readText("saves/slot1.txt"));
    }
}`, known: { end: 'refused', wants: 'std.fs', line: 1 },
}]

const QUIET = /"""[\s\S]*?"""|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])'|\/\/.*|\/\*[\s\S]*?\*\//g      // texts and comments
const lineAt = (text, i) => text.slice(0, i).split('\n').length
const later = (ms, value) => new Promise(go => setTimeout(go, ms, value))
/** What a script asks of the machine: a game lends none of it unless it says so, and this one says nothing. */
function wants(text) {
  const bare = text.replace(QUIET, s => s.replace(/[^\n]/g, ' ')), m = /^[ \t]*(?:include|import)\s+(std\.(?:fs|env|process|system|http|permissions|plugins))\b|\bextern\b/m.exec(bare)
  return m && { wants: m[1] ?? 'extern', line: lineAt(bare, m.index) }
}
/** The game of the page: it says every call aloud. With lines, a call also says from which line of the script it comes. */
const host = (file, name, lines) => ({
  'api.flet': lines ? API.replace('}', '    fun blockAt(line: Int, x: Int, y: Int);\n    fun flagAt(line: Int, x: Int, y: Int);\n}') : API,
  'main.flet': `import api.{Sand};
import ${file.replace('.flet', '')}.{${name}};
class SandOfThePage : Sand {
    fun block(x: Int, y: Int) { print("\u0001block 0 \${x} \${y}"); }
    fun flag(x: Int, y: Int) { print("\u0001flag 0 \${x} \${y}"); }
${lines ? `    fun blockAt(line: Int, x: Int, y: Int) { print("\u0001block \${line} \${x} \${y}"); }
    fun flagAt(line: Int, x: Int, y: Int) { print("\u0001flag \${line} \${x} \${y}"); }
` : ''}}
${name}().build(SandOfThePage());
`,
})
async function compiled(files, entry, stale) {                                    // the page has one compiler: a question asked elsewhere takes its turn, then ours comes back
  for (;;) { const r = await compile(files, entry); if (!r.cancelled || stale()) return r; await later(90) }
}
/** Compiles a script with the game: its module, or what is wrong with it, or what it wants and will not get. */
export async function prepare(text, file, stale = () => false) {
  const asks = wants(text), classes = [...text.replace(QUIET, s => ' '.repeat(s.length)).matchAll(/^[ \t]*export\s+class\s+(\w+)[^{]*:[^{]*\bMod\b/gm)]
  const wrong = r => { const L = r.problems.filter(p => p.severity !== 'warning' && !(asks && p.code === 'FLET1725')); return L.find(p => p.file === file) ?? L[0] }
  if (classes.length !== 1) {                                                     // nothing to start, or too much: the words of std.plugins
    const problem = wrong(await compiled({ 'api.flet': API, [file]: text }, file, stale)), at = classes[1] ?? /\bclass\s+\w+/.exec(text)
    return { problem: problem ?? { code: 'FLET3115', line: at ? lineAt(text, at.index) : 1, message: classes.length ? `the plugin '${file}' has several classes its host could start (${classes.map(c => c[1]).join(', ')})` : `the plugin '${file}' exports no class that implements an interface its host declares` } }
  }
  const [{ 1: name, index }] = classes, tagged = text.replace(new RegExp(QUIET.source + '|(\\.\\s*)(block|flag)\\s*\\(', 'g'), (all, dot, what, i) => what ? `${dot}${what}At(${lineAt(text, i)}, ` : all)
  let r = await compiled({ ...host(file, name, true), [file]: tagged }, 'main.flet', stale)
  if (wrong(r)) r = await compiled({ ...host(file, name), [file]: text }, 'main.flet', stale)   // the reader's own text, for its own message
  const problem = wrong(r); if (problem) return { problem: problem.file === file ? problem : { ...problem, line: lineAt(text, index) } }
  return asks ? { end: 'refused', ...asks } : { module: r.module }
}
/** Runs a script for good: its calls, what it prints and how it ends. A loop that never ends is really stopped, by the machine of the page. */
export async function run(text, file, stale) {
  const made = await prepare(text, file, stale); if (!made.module) return made
  const box = document.createElement('div'), calls = [], printed = []; box.hidden = true; home().append(box)
  const said = l => { l = String(l); if (l[0] !== '\u0001') { if (printed.length < 40) printed.push(l); return } if (calls.length < 300) { const [what, line, x, y] = l.slice(1).split(' '); calls.push({ what, x: +x, y: +y, line: +line }) } }
  let x; try { x = launch(made.module, box, { limit: 250, onPrint: said }) } finally { box.remove() } x.stop?.()
  const problem = x.ok ? null : x.problems[0]; return { calls, printed, end: !problem ? 'done' : problem.code === 'FLET5001' ? 'stopped' : 'failed', problem, line: problem?.line }
}

// ---------- the section
export function sandbox() {
  const $ = i => document.getElementById(i), svg = $('sand'), sand = scene(svg), names = $('sandNames'), state = $('sandState'), code = $('sandCode'), said = $('sandSaid'), prints = $('sandPrints'), tabs = [$('sandFile'), $('sandGame')], panes = [$('sandScript'), $('sandHost')]
  let chosen = SCRIPTS[0], turn = 0, checks = 0, typing = 0, edited = false, fault = false
  if ($('sandWindow').clientWidth < 440) { chosen.code = chosen.code.replace('= 4;\n', '= 4;\n\n'); for (const c of chosen.known.calls) c.line++ }   // no room beside the number: the hint goes under it
  const types = h => h.replace(/((?:<span class="pu">\.<\/span>){2})<span class="pr">(\w+)<\/span>/g, '$1$2').replace(/<span class="(?:co|st)">[^<]*<\/span>|(<span class="kw">class<\/span> )(\w+)|(\btop <span class="op">=<\/span> <span class="nu2)(?=">\d)|\b(?:Mod|Sand|Box)\b/g, (all, before, name, number) => number ? number + ' mut' : name ? `${before}<span class="ty">${name}</span>` : all[0] === '<' ? all : `<span class="ty">${all}</span>`)
  const offer = { nom: chosen.file, fichiers: () => ({ 'api.flet': API, [chosen.file]: script.texte }) }
  const script = pane(panes[0], chosen.code, { propose: offer, change: check, apres: types }), game = pane(panes[1], GAME(chosen.file), { apres: types })
  const mark = document.createElement('div'); mark.className = 'lecture'; panes[0].querySelector('pre').parentNode.prepend(mark)
  const show = (line, bad = false) => { mark.classList.toggle('non', bad); mark.style.opacity = line ? 1 : 0; if (line) mark.style.transform = `translateY(${(line - 1) * 100}%)` }
  const say = (text, good = true, number = '') => { state.className = good ? 'ok' : 'ok non'; state.textContent = text; code.textContent = number }
  const open = i => { tabs.forEach((t, j) => { t.classList.toggle('autre', i !== j); t.setAttribute('aria-pressed', i === j); panes[j].hidden = i !== j }); suggest() }

  // ---------- what to change first, said beside the number, as at the top of the page
  const hint = document.createElement('div'); hint.className = 'tuto'; panes[0].append(hint); panes[0].querySelector('.defile').addEventListener('scroll', suggest, { passive: true })
  function suggest() {
    const at = panes[0].querySelector('.mut'), n = at?.textContent; hint.hidden = !at || panes[0].hidden; if (hint.hidden) return
    if (hint.said !== n) { const held = hint.contains(document.activeElement); hint.said = n; hint.replaceChildren(document.createElement('span')); hint.firstChild.textContent = phrase('try', { n }); for (const v of ['4', '6', '8'].filter(v => v !== n).slice(-2)) { const b = document.createElement('button'); b.type = 'button'; b.textContent = v; b.onclick = () => write(v); hint.append(b) } if (held) hint.lastChild.focus({ preventScroll: true }) }
    const a = at.getBoundingClientRect(), b = panes[0].getBoundingClientRect(), l = hint.offsetWidth; if (a.left < b.left + 24) { hint.hidden = true; return }   // the code was pushed aside: the number is out of sight
    const under = a.right - b.left + 54 + l > b.width - 8, x = under ? max(8, min(a.left - b.left - 24, b.width - l - 8)) : a.right - b.left + 54
    hint.classList.toggle('dessous', under); hint.style.left = x + 'px'; hint.style.top = a.top - b.top + (under ? a.height + 9 : a.height / 2) + 'px'; hint.style.setProperty('--fleche', a.left - b.left + a.width / 2 - x - 5 + 'px')
  }
  /** Writes another number as a hand would, then loads the script. */
  async function write(n) {
    const text = script.texte, [all, before] = /(\btop = )\d+/.exec(text), at = text.indexOf(all), put = v => { script.mets(text.slice(0, at) + before + v + text.slice(at + all.length)); suggest() }, mine = ++checks
    clearTimeout(typing); show(0); script.mets(text.slice(0, at) + before + ' ' + text.slice(at + all.length)); await later(200); if (mine !== checks) return; put(n); load()
  }

  /** Compiles what the reader writes, a little after the last key: the castle stays as it is until the script is loaded. */
  function check(text) {
    const mine = ++checks; edited = true; show(0); suggest(); clearTimeout(typing); if (!fault) say(phrase('ok'))   // what was said is about the script before this one
    typing = setTimeout(async () => {
      let r; try { r = await prepare(text, chosen.file, () => mine !== checks) } catch { if (mine === checks) say(phrase('terminalFailed'), false); return } if (mine !== checks) return
      if (r.problem) { say(tell(r.problem), false, r.problem.code); show(r.problem.line, true); if (!fault) sand.puzzled(); fault = true } else { say(phrase('ok')); fault = false }
    }, 350)
  }
  /** On a phone the code is under the scene: the scene comes back before she starts. */
  function look() {
    const { top, bottom, height } = svg.getBoundingClientRect(), away = top < -.3 * height || bottom > innerHeight + .5 * height
    if (away) svg.scrollIntoView({ block: height > innerHeight - 180 ? 'end' : 'start', behavior: sand.calm ? 'instant' : 'smooth' }); return away
  }
  /** Loads the script of the editor into the game, which goes on: compiled, run, then played by the frog. */
  async function load(first = false) {
    const mine = ++turn, stale = () => mine !== turn, text = script.texte, same = text === chosen.code ? chosen.known : null, { file } = chosen; checks++; clearTimeout(typing); let r
    const slow = setTimeout(() => { if (!stale() && !same) say(phrase('terminalLoading')) }, 400)
    try { r = first && !ready() ? same : await (same ? Promise.race([run(text, file, stale), later(600, same)]) : run(text, file, stale)) } catch { r = same }
    clearTimeout(slow); if (stale()) return; edited = false; fault = false
    if (!r) { say(phrase('terminalFailed'), false); return }
    const heard = r.printed?.join('\n') ?? ''; prints.textContent = heard; prints.hidden = !heard
    if (!r.end) { say(tell(r.problem), false, r.problem.code); show(r.problem.line, true); fault = true; sand.puzzled(); return }
    show(0); said.textContent = ''; if (!first) { say(phrase('ok')); if (look()) { await later(350); if (stale()) return } }
    sand.play({ calls: r.calls, end: r.end, shown: !first, line: n => { if (!stale() && !edited) show(n) }, done() {
      if (stale()) return; const [words, number] = r.end === 'done' ? [phrase('sandLoaded')] : r.end === 'stopped' ? [phrase('sandStopped'), 'FLET5001'] : r.end === 'refused' ? [r.wants === 'std.fs' ? phrase('sandFiles') : phrase('sandRefused', { name: r.wants }), 'FLET3112'] : [tell(r.problem), r.problem.code]
      said.textContent = words; said.className = number ? 'ok non' : 'ok'; if (edited) return
      say(words, !number, number); show(r.line, true)
    } })
  }
  const choose = s => { chosen = s; offer.nom = s.file; tabs[0].textContent = s.file; script.mets(s.code); game.mets(GAME(s.file)); open(0); show(0); say(phrase('ok')); [...names.children].forEach((b, i) => b.setAttribute('aria-selected', SCRIPTS[i] === s)) }
  for (const s of SCRIPTS) { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = phrase(s.name); b.onclick = () => { choose(s); load() }; names.append(b) }
  tabs.forEach((t, i) => t.onclick = () => open(i)); choose(chosen); $('sandLoad').onclick = () => load()
  script.zone.addEventListener('keydown', e => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); load() } })
  for (const place of [names, $('sandWindow')]) for (const e of ['pointerenter', 'focusin']) place.addEventListener(e, () => charge().catch(() => {}), { once: true })   // the compiler comes as soon as a hand comes near

  // how long the game has been running: the time since the page was opened, which no script ever puts back to zero
  const time = $('sandTime'), tick = () => { const s = Math.floor(performance.now() / 1000), m = Math.floor(s / 60), h = Math.floor(m / 60); time.textContent = phrase('sandRunning', { time: h ? `${h} h ${m % 60} min` : m ? `${m} min ${s % 60} s` : `${s} s` }); setTimeout(tick, 1000 - performance.now() % 1000) }; tick()
  const fit = () => { sand.frame(svg.getBoundingClientRect().width > 430); suggest() }; fit(); addEventListener('resize', fit); document.fonts.ready.then(suggest); sand.start()
  new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); if (!turn) load(true) } }, { threshold: .5 }).observe(svg)
  return sand
}
