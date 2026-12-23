// L'etang de l'accueil : un ciel, des collines qui defilent, des roseaux, et une eau qui reagit a ce qui tombe dedans.
const NS = 'http://www.w3.org/2000/svg', { sin, cos, PI, max, min, abs, round, random: alea, exp } = Math
const el = (n, p, a = {}) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p?.append(e); return e }
const f1 = v => v.toFixed(1), calme = matchMedia('(prefers-reduced-motion: reduce)').matches
// une lame de roseau : deux courbes qui se rejoignent en pointe
const lame = (x, y, dx, h, w, c = .35) => { const X = x + dx, Y = y - h, mx = x + dx * c, my = y - h * .62; return `M${f1(x - w / 2)},${y}Q${f1(mx - w / 2)},${f1(my)} ${f1(X)},${f1(Y)}Q${f1(mx + w / 2)},${f1(my + w)} ${f1(x + w / 2)},${y}Z` }
export function etang(hero, ligneDeau) {
  const ciel = hero.querySelector('#ciel'), fond = hero.querySelector('#eau'), devant = hero.querySelector('#devant'), P = 1600
  let W, H, L, N, h, v, falaise, collines = [], flotteurs = [], gouttes = [], corps = [], t = 0
  const colline = (k, x) => k ? 34 * sin(2 * PI * x / P + 2.2) + 20 * sin(4 * PI * x / P + .4) + 8 * sin(6 * PI * x / P + 1.7) : 46 * sin(2 * PI * x / P + .5) + 24 * sin(4 * PI * x / P + 2.6) + 9 * sin(8 * PI * x / P)
  function peins() {
    const r = hero.getBoundingClientRect(); W = r.width; H = r.height; ({ ligne: L, falaise } = ligneDeau()); const large = W > 900
    // ---------- le ciel
    ciel.setAttribute('viewBox', `0 0 ${W} ${L + 90}`); ciel.style.height = L + 90 + 'px'; ciel.replaceChildren(); collines = []
    const rs = large ? 78 : 44; el('circle', ciel, { cx: large ? W * .83 : W - 62, cy: large ? L - 440 : L - (W < 500 ? 268 : 372), r: rs, fill: '#FFD25A' })
    const vent = el('g', ciel, { fill: 'none', stroke: '#fff', 'stroke-width': large ? 11 : 7, 'stroke-linecap': 'round', class: 'vent', transform: large ? `translate(${W * .83 - 400} ${L - 520})` : `translate(${W - 235} ${L - (W < 500 ? 312 : 410)}) scale(.5)` })
    el('path', vent, { pathLength: 1, d: 'M0,170C120,176 230,170 300,132C352,104 344,52 305,54C262,57 262,122 330,140C420,163 500,150 570,112C616,87 606,44 572,48C536,52 540,102 598,110C640,115 690,108 730,96' }); el('path', vent, { pathLength: 1, d: 'M120,226C220,236 330,226 420,204' })
    for (const [k, y0, c, arbre] of [[0, L - (large ? 262 : W < 500 ? 172 : 232), '#BCE4D3', '#A6D8C2'], [1, L - (large ? 176 : W < 500 ? 104 : 150), '#97D2B5', '#80C3A2']]) {
      const g = el('g', ciel); let d = `M0,${L + 90}`; for (let x = 0; x <= W + P + 20; x += 20) d += `L${x},${f1(y0 - colline(k, x))}`; let a = ''
      for (let i = 0; i < (W + P) / 61; i++) { const x = (i * 61 + (i % 26 * 37) % 43), j = i % 26; if ((j * 7 + k * 3) % 5 > 2) continue; const w = 9 + (j * 5) % 8, ht = 22 + (j * 13) % 34, y = y0 - colline(k, x) + 6; a += `M${f1(x - w / 2)},${f1(y)}v${-ht}a${w / 2},${w / 2} 0 0 1 ${w},0v${ht}Z` }
      el('path', g, { d: a, fill: arbre }); el('path', g, { d: d + `L${W + P + 20},${L + 90}Z`, fill: c }); collines.push([g, k ? .05 : .022])
    }
    // ---------- l'eau
    const y = L - 60; for (const s of [fond, devant]) { s.setAttribute('viewBox', `0 0 ${W} ${H - y}`); s.style.top = y + 'px'; s.style.height = H - y + 'px'; s.replaceChildren() }
    devant.style.clipPath = `inset(-400px 0 0 ${falaise}px)`; N = round(W / 11) + 2; h = new Float32Array(N); v = new Float32Array(N); flotteurs = []; corps = []
    const roseaux = (x0, n, sens) => { const g = el('g', fond); for (let i = 0; i < n; i++) { const x = x0 + sens * (i * 13 + (i * 29) % 11), ht = (large ? 120 : 78) + (i * 47) % (large ? 120 : 60), tige = i % 3 === 0, b = el('g', g, { class: 'roseau', style: `transform-origin:${x}px 90px;animation-delay:${-i * .7}s` }); if (tige) { el('path', b, { d: `M${x},90Q${x + sens * 4},${90 - ht * .6} ${x + sens * 9},${90 - ht}`, fill: 'none', stroke: '#1E5138', 'stroke-width': 4, 'stroke-linecap': 'round' }); el('path', b, { d: `M${x + sens * 9},${96 - ht}l${sens * 3},${-34}`, stroke: '#8C4A3A', 'stroke-width': 11, 'stroke-linecap': 'round' }) } else el('path', b, { d: lame(x, 90, sens * (18 + (i * 31) % 46), ht, 11), fill: ['#2F7A52', '#1E5138', '#4E9A5B'][i % 3] }) } }
    if (large) roseaux(-6, 12, 1); roseaux(W + 4, large ? 11 : 6, -1)
    const nenuphar = (g, x, r, fleur) => { const p = el('g', g); el('path', p, { d: `M0,0L${r * .52},${-r * .17}A${r},${r * .22} 0 1 0 ${r * .78},${r * .13}Z`, fill: '#86C440' }); el('path', p, { d: `M${-r * .8},${r * .1}A${r},${r * .22} 0 0 0 ${r * .74},${r * .15}`, fill: 'none', stroke: '#6FAE33', 'stroke-width': 3, 'stroke-linecap': 'round' }); if (fleur) for (const [a, c] of [[-62, '#FF9C8F'], [62, '#FF9C8F'], [-32, '#FF6F61'], [32, '#FF6F61'], [0, '#FFB3A8']]) el('path', p, { d: 'M0,0C-9,-9 -8,-24 0,-32C8,-24 9,-9 0,0Z', fill: c, transform: `translate(${-r * .2} ${-r * .08}) rotate(${a})` }); flotteurs.push([p, x]) }
    for (const s of [fond, devant]) {
      const g = el('g', s); if (s === fond) { if (large) nenuphar(g, falaise * .02 + 74, 44, true); nenuphar(g, W - (large ? 70 : 26), large ? 50 : 26, !large) }
      corps.push([el('path', s, { fill: '#8FDCCB' }), -3, 1], [el('path', s, { fill: '#138A7A', opacity: s === fond ? 1 : .8 }), 0, 1], [el('path', s, { fill: '#0F7669' }), 58, .5])
    }
    dessine()
  }
  const niveau = x => { const i = x / W * (N - 1), a = max(0, min(N - 2, i | 0)); return h[a] + (h[a + 1] - h[a]) * (i - a) + 2.4 * sin(x / 92 + t * .9) + 1.5 * sin(x / 37 - t * 1.25) }
  function dessine() {
    const pts = []; for (let i = 0; i < N; i++) { const x = i / (N - 1) * W; pts.push([x, niveau(x)]) }
    for (const [p, y, k] of corps) { let d = `M0,${H}L0,${f1(60 + y + pts[0][1] * k)}`; for (let i = 1; i < N; i++) { const [a, b] = pts[i - 1], [c, e] = pts[i]; d += `Q${f1(a)},${f1(60 + y + b * k)} ${f1((a + c) / 2)},${f1(60 + y + (b + e) / 2 * k)}` } p.setAttribute('d', d + `L${W},${f1(60 + y + pts[N - 1][1] * k)}L${W},${H}Z`) }
    for (const [p, x] of flotteurs) p.setAttribute('transform', `translate(${x} ${f1(60 + niveau(x))}) rotate(${f1((niveau(x + 26) - niveau(x - 26)) * 1.1)})`)
  }
  function pas(dt) {
    t += dt; const n = 2; for (let k = 0; k < n; k++) { const q = dt / n; for (let i = 0; i < N; i++) v[i] += (-26 * h[i] + 5200 * ((h[i - 1] ?? h[i]) + (h[i + 1] ?? h[i]) - 2 * h[i]) / 11 - 1.5 * v[i]) * q; for (let i = 0; i < N; i++) h[i] = max(-30, min(30, h[i] + v[i] * q)) }
    for (const g of [...gouttes]) { g.t += dt; g.vy += (g.b ? -40 : 1500) * dt; g.x += g.vx * dt; g.y += g.vy * dt; const fin = g.b ? g.y < 62 : g.vy > 0 && g.y > 60 + niveau(g.x); if (fin || g.t > 3) { if (!g.b) tape(g.x, .06 * g.r, true); g.e.remove(); gouttes.splice(gouttes.indexOf(g), 1); continue } g.e.setAttribute('cx', f1(g.x)); g.e.setAttribute('cy', f1(g.y)) }
    dessine()
  }
  function tape(x, f, muet) { if (!N) return; const c = x / W * (N - 1); for (let i = max(0, round(c - 6)); i <= min(N - 1, round(c + 6)); i++) v[i] += f * 340 * exp(-((i - c) ** 2) / 7); if (!muet) for (let i = 0; i < 16 * f; i++) { const a = (alea() - .5) * 1.5, s = 260 + 420 * alea() * f, r = 2.5 + 5 * alea(); gouttes.push({ e: el('circle', devant, { r: f1(r), fill: i % 3 ? '#8FDCCB' : '#138A7A' }), x: x + (alea() - .5) * 50, y: 56, vx: sin(a) * s * .7, vy: -cos(a) * s, r, t: 0 }) } }
  const bulles = (x, n = 7) => { for (let i = 0; i < n; i++) { const r = 2 + 4 * alea(); gouttes.push({ e: el('circle', devant, { r: f1(r), fill: '#8FDCCB', opacity: .8 }), x: x + (alea() - .5) * 46, y: 120 + 70 * alea(), vx: (alea() - .5) * 12, vy: -30 - 40 * alea(), r, b: 1, t: -alea() * .5 }) } }
  let avant = 0, vu = false, tourne = false
  const boucle = q => { if (!vu) { tourne = false; return } pas(min(.034, (q - avant) / 1000 || .016)); avant = q; requestAnimationFrame(boucle) }
  peins()
  if (!calme) { new IntersectionObserver(e => { vu = e[e.length - 1].isIntersecting; if (vu && !tourne) { tourne = true; requestAnimationFrame(q => { avant = q; boucle(q) }) } }).observe(hero); let px = 0; hero.addEventListener('pointermove', e => { const r = hero.getBoundingClientRect(), y = e.clientY - r.top - L; if (abs(y) < 34) tape(e.clientX - r.left, min(.2, abs(e.clientX - px) * .012), true); px = e.clientX }) }
  return { peins, tape, bulles, simule(s) { for (let i = 0; i < s * 60; i++) pas(1 / 60) }, camera(c) { for (const [g, k] of collines) g.setAttribute('transform', `translate(${f1(-((c * k) % P + P) % P)} 0)`) } }
}
