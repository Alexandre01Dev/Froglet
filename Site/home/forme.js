// N'importe quelle forme peut rouler : on garde son enveloppe, les cotes sur lesquels elle tient, et la hauteur a franchir pour passer au suivant.
const { PI, sin: S, cos: C, max, min, abs, atan2, hypot, acos } = Math, DP = 2 * PI, CARRE = 1 - C(PI / 4)
export function geometrie(points) {
  let pts = points.filter(p => isFinite(p[0]) && isFinite(p[1])); if (pts.length < 3) return null
  const env = P => { const Q = [...P].sort((a, b) => a[0] - b[0] || a[1] - b[1]), cr = (o, a, b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]), moitie = L => { const r = []; for (const p of L) { while (r.length > 1 && cr(r[r.length - 2], r[r.length - 1], p) <= 1e-7) r.pop(); r.push(p) } return r.slice(0, -1) }; return [...moitie(Q), ...moitie(Q.reverse())] }
  let E = env(pts); if (E.length < 3) return null
  let A = 0, X = 0, Y = 0; E.forEach((a, i) => { const b = E[(i + 1) % E.length], k = a[0] * b[1] - b[0] * a[1]; A += k; X += (a[0] + b[0]) * k; Y += (a[1] + b[1]) * k }); if (abs(A) < 1e-6) return null; X /= 3 * A; Y /= 3 * A   // elle roule autour de son centre
  if (hypot(X, Y) < 1e-6) X = Y = 0; pts = pts.map(p => [p[0] - X, p[1] - Y]); E = E.map(p => [p[0] - X, p[1] - Y])
  const som = E.map(p => [hypot(p[0], p[1]), atan2(p[1], p[0])]), R = max(...som.map(s => s[0])), moy = som.reduce((a, s) => a + s[0], 0) / som.length, haut = th => { let m = -Infinity; for (const [r, f] of som) m = max(m, r * S(f + th)); return m }
  const poses = []; E.forEach((a, i) => { const b = E[(i + 1) % E.length], dx = b[0] - a[0], dy = b[1] - a[1], l2 = dx * dx + dy * dy, t = -(a[0] * dx + a[1] * dy) / l2; if (t <= 1e-6 || t >= 1 - 1e-6) return; let nx = dy, ny = -dx; if (nx * a[0] + ny * a[1] < 0) { nx = -nx; ny = -ny } poses.push((((PI / 2 - atan2(ny, nx)) % DP) + DP) % DP) }); poses.sort((a, b) => a - b); if (!poses.length) return null
  const crans = poses.map((a, i) => { const b = i + 1 < poses.length ? poses[i + 1] : poses[0] + DP; let top = a, m = -Infinity; const N = 48; for (let k = 0; k <= N; k++) { const t = a + (b - a) * k / N, h = haut(t); if (h > m) { m = h; top = t } } for (let p = (b - a) / N, k = 0; k < 24; k++, p /= 2) for (const t of [top - p, top + p]) if (t > a && t < b && haut(t) > m) { m = haut(t); top = t } return { a, b, top, d: min(1.75, max(0, (m - haut(a)) / (R * CARRE))) } })
  const D = max(...crans.map(c => c.d)), n = D < 1e-7 ? 9999 : min(9999, PI / acos(max(-1, 1 - CARRE * D)))
  return { pts, som, R, moy, haut, D, n, cotes: E.length, crans,
    cran(th) { const t = ((th % DP) + DP) % DP, tour = th - t, i = t < crans[0].a ? -1 : crans.findLastIndex(c => c.a <= t + 1e-9), c = i < 0 ? crans[crans.length - 1] : crans[i], k = tour - (i < 0 ? DP : 0); return { a: c.a + k, b: c.b + k, top: c.top + k, d: c.d } },
    pose(th) { const c = this.cran(th); return th < c.top ? c.a : c.b },
    avance(th, dth) { let x = 0; const k = max(1, Math.ceil(abs(dth) / .05)), q = dth / k; for (let j = 0; j < k; j++) { let m = -Infinity, s; for (const p of som) { const v = p[0] * S(p[1] + th + q / 2); if (v > m) { m = v; s = p } } x -= s[0] * (C(s[1] + th + q) - C(s[1] + th)); th += q } return [x, th] } }
}
export const polygone = (n, R = 270) => { const N = min(n, 200); return Array.from({ length: N }, (_, i) => { const b = PI / 2 + PI / N + i * DP / N; return [R * C(b), R * S(b)] }) }
