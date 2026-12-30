// Lily leans in from the edge of the page and waves: the frog of the wheel, with the same head. A line leaves her, makes a loop and
// writes her name (the drawing is in the page, the movement in home/style.css). Her eye follows the pointer.
import { pantin, met, borne } from './puppet.js'

export function lily(svg, around) {
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches, frog = pantin(svg, { sol: 800, deuxYeux: false }); svg.setAttribute('viewBox', '0 70 640 480')
  let t = 0, last = 0, seen = false, runs = false, look = [15, -2], hello = 0
  const pose = () => { const wave = Math.sin(t * 9) * Math.max(0, Math.sin(t * .9)); return { x: -112, hx: 0, hh: 236, lean: 37 + 1.3 * Math.sin(t * 1.5) - 30 * (1 - hello), tete: -15 + 2 * Math.sin(t * 1.5), m1x: 262 + 26 * wave, m1y: 34 - 22 * wave, h1: -.2, m2x: -60, m2y: 120, px: look[0], py: look[1] } }
  const image = dt => { t += dt; hello = Math.min(1, hello + dt * 1.6); frog.vers(pose(), dt, 9); frog.pas(dt) }
  hello = 1; for (let i = 0; i < 90; i++) image(1 / 60); if (still) return
  const turn = now => { if (!seen) { runs = false; return } image(Math.min(.034, (now - last) / 1000 || .016)); last = now; requestAnimationFrame(turn) }
  around.addEventListener('pointermove', e => { const at = svg.getBoundingClientRect(), x = e.clientX - at.left - at.width * .5, y = e.clientY - at.top - at.height * .3, far = Math.hypot(x, y) || 1; look = [borne(x / far, -1, 1) * 20, borne(y / far, -1, 1) * 17] })
  new IntersectionObserver(e => { seen = e.at(-1).isIntersecting; if (seen) around.dataset.vu = ''; if (seen && !runs) { runs = true; requestAnimationFrame(now => { last = now; turn(now) }) } }, { threshold: .4 }).observe(svg)
}
