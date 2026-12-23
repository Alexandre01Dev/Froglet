// Quand la page defile, l'eau et les personnages suivent avec un peu de retard : attires vers le bas quand on descend, vers le haut quand on remonte.
const { abs, max, min } = Math
export function ressort(quand) {
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return
  let y = scrollY, s = 0, v = 0, t0 = 0, marche = false
  const pas = t => {
    const dt = min(.034, max(.004, (t - t0) / 1000)), y1 = scrollY, d = max(-2400, min(2400, (y1 - y) / dt)); t0 = t; y = y1
    v += (-105 * s - 10.5 * v + d * .85) * dt; s = max(-10, min(10, s + v * dt)); quand(s, d, dt)
    if (d || abs(s) > .04 || abs(v) > .6) requestAnimationFrame(pas); else { marche = false; quand(0, 0, dt) }
  }
  addEventListener('scroll', () => { if (!marche) { marche = true; t0 = performance.now() - 16; requestAnimationFrame(pas) } }, { passive: true })
}
