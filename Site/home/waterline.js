// La ligne d'eau de l'accueil : un seul trait, celui du L du logo. Il ondule, et il reagit a ce qui tombe dedans.
const NS = 'http://www.w3.org/2000/svg', { sin, cos, max, min, abs, round, random: alea, exp } = Math
const el = (n, p, a = {}) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p?.append(e); return e }
const f1 = v => v.toFixed(1), calme = matchMedia('(prefers-reduced-motion: reduce)').matches, EAU = '#138A7A'
export function ligneDeau(hero, ou, { papier = '#F5FAFE' } = {}) {
  const fond = hero.querySelector('#eau'), devant = hero.querySelector('#devant'), papierSous = document.createElement('div'), HAUT = 130; devant.after(papierSous); papierSous.style.cssText = `position:absolute;z-index:3;right:0;pointer-events:none;background:${papier}`; const nappe = papierSous.cloneNode(); hero.prepend(nappe); nappe.style.zIndex = 0; nappe.style.left = 0; let W, N, h, v, traits = [], caches = [], gouttes = [], t = 0
  function peins() {
    const r = hero.getBoundingClientRect(), { ligne: L, falaise } = ou(), y = L - 60, e = r.width > 900 ? 7 : 5; W = r.width; traits = []
    for (const s of [fond, devant]) { s.setAttribute('viewBox', `0 0 ${W} ${HAUT}`); s.style.top = y + 'px'; s.style.height = HAUT + 'px'; s.replaceChildren() }
    // L'onde est une bande a part, haute de 130 px. Le papier dessous ne bouge pas : on ne le repeint jamais.
    papierSous.style.top = y + 99 + 'px'; papierSous.style.left = falaise + 'px'; papierSous.style.height = nappe.style.height = max(0, r.height - y - 99) + 'px'; nappe.style.top = papierSous.style.top
    devant.style.clipPath = `inset(-900px 0 -900px ${falaise}px)`; N = round(W / 11) + 2; h = new Float32Array(N); v = new Float32Array(N)
    caches = [fond, devant].map(s => el('path', s, { fill: papier })); for (const s of [fond, devant]) traits.push(el('path', s, { fill: 'none', stroke: EAU, 'stroke-width': e, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' })); dessine()
  }
  const niveau = x => { const i = x / W * (N - 1), a = max(0, min(N - 2, i | 0)); return h[a] + (h[a + 1] - h[a]) * (i - a) + 2.6 * sin(x / 88 + t * .9) + 1.6 * sin(x / 37 - t * 1.25) }
  function dessine() {
    let d = ''; let a, b; for (let i = 0; i < N; i++) { const x = i / (N - 1) * W, y = 60 + niveau(x); d += i ? `Q${f1(a)},${f1(b)} ${f1((a + x) / 2)},${f1((b + y) / 2)}` : `M${f1(x)},${f1(y)}`; a = x; b = y } d += `L${f1(a)},${f1(b)}`
    for (const p of traits) p.setAttribute('d', d); for (const c of caches) c.setAttribute('d', d + `L${W},100L0,100Z`)
  }
  function pas(dt) {
    t += dt; for (let k = 0; k < 2; k++) { const q = dt / 2; for (let i = 0; i < N; i++) v[i] += (-26 * h[i] + 473 * ((h[i - 1] ?? h[i]) + (h[i + 1] ?? h[i]) - 2 * h[i]) - 1.5 * v[i]) * q; for (let i = 0; i < N; i++) h[i] = max(-30, min(30, h[i] + v[i] * q)) }
    for (const g of [...gouttes]) { g.t += dt; g.vy += (g.b ? -40 : 1500) * dt; g.x += g.vx * dt; g.y += g.vy * dt; if (g.b ? g.y < 66 : g.vy > 0 && g.y > 60 + niveau(g.x) || g.t > 3) { if (!g.b) tape(g.x, .05 * g.r, true); g.e.remove(); gouttes.splice(gouttes.indexOf(g), 1); continue } g.e.setAttribute('cx', f1(g.x)); g.e.setAttribute('cy', f1(g.y)) }
    dessine()
  }
  let vif = 0   // jusqu'a quand elle va a 60 images par seconde ; 30 suffisent a l'onde seule
  function tape(x, f, muet) { if (!N) return; vif = performance.now() + 2500; const c = x / W * (N - 1); for (let i = max(0, round(c - 6)); i <= min(N - 1, round(c + 6)); i++) v[i] += f * 340 * exp(-((i - c) ** 2) / 7); if (!muet) for (let i = 0; i < 15 * f; i++) { const a = (alea() - .5) * 1.5, s = 260 + 420 * alea() * f, r = 2.5 + 4.5 * alea(); gouttes.push({ e: el('circle', devant, { r: f1(r), fill: EAU }), x: x + (alea() - .5) * 50, y: 56, vx: sin(a) * s * .7, vy: -cos(a) * s, r, t: 0 }) } }
  const bulles = (x, n = 6) => { for (let i = 0; i < n; i++) { const r = 3 + 4 * alea(); gouttes.push({ e: el('circle', devant, { r: f1(r), fill: 'none', stroke: EAU, 'stroke-width': 2 }), x: x + (alea() - .5) * 46, y: 110 + 60 * alea(), vx: (alea() - .5) * 12, vy: -30 - 40 * alea(), r, b: 1, t: 0 }) } }
  let avant = 0, vu = false, tourne = false
  const boucle = q => { if (!vu) { tourne = false; return } requestAnimationFrame(boucle); if (q - avant < 30 && q > vif && !gouttes.length) return; pas(min(.034, (q - avant) / 1000 || .016)); avant = q }
  peins()
  if (!calme) { new IntersectionObserver(e => { vu = e[e.length - 1].isIntersecting; if (vu && !tourne) { tourne = true; requestAnimationFrame(q => { avant = q; boucle(q) }) } }, { rootMargin: '60px' }).observe(fond); let px = 0; hero.addEventListener('pointermove', e => { const r = hero.getBoundingClientRect(), y = e.clientY - r.top - ou().ligne; if (abs(y) < 30) tape(e.clientX - r.left, min(.2, abs(e.clientX - px) * .012), true); px = e.clientX }) }
  const tire = d => { if (abs(d) > 1) vif = performance.now() + 1200; if (N) for (let i = 0; i < N; i++) v[i] = max(-130, min(130, v[i] + max(-40, min(40, d)) * .17 * (.55 + .45 * sin(i * .21 + t * .6)))) }
  /** The edge of the window moves, and the water in front of what fell goes with it. */
  const bord = x => { papierSous.style.left = x + 'px'; devant.style.clipPath = `inset(-900px 0 -900px ${x}px)` }
  return { peins, bord, tape, bulles, tire, simule(s) { for (let i = 0; i < s * 60; i++) pas(1 / 60) } }
}
