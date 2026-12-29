// The libraries that bring words of their own. shell/newwords.fletx draws them and the styles choose what shows: here the programs
// take their colours, the added words are marked, the line of the chosen address lights up, and the small frogs move.
import { teinte } from './code.js'
import { pantin, el, DEBOUT } from './puppet.js'
const still = matchMedia('(prefers-reduced-motion: reduce)').matches, { floor, min } = Math

/** A frog that stands in its own little drawing: jump(a) puts it at the height a of its jump, from 0 to 1. */
function frog(place) {
  const svg = el('svg', place, { viewBox: '-62 -44 158 214' }), p = pantin(el('g', svg, { transform: 'translate(-30 8) scale(.2)' }), { sol: 800 })
  return a => { Object.assign(p.P, DEBOUT, { hh: 238, m1x: 60 + 90 * a, m1y: 178 - 150 * a, m2x: -60 - 70 * a, m2y: 160 - 120 * a, p1y: 40 * a, p2y: 40 * a, tete: 2 - 8 * a }); p.pas(1 / 60) }
}
/** The frogs go forward at each image, as the program moves them, then rest a moment on the numbers that it prints. */
function race(box) {
  const steps = +box.dataset.steps, far = Math.max(...[...box.children].map(p => +p.dataset.end))
  const all = [...box.children].map(p => { const place = p.querySelector('.sauteuse'), jump = frog(place); return { p, place, jump, end: +p.dataset.end, says: p.querySelector('b') } })
  const show = u => { const n = min(steps, floor(u)), z = n < steps ? min(1, (u - n) / .7) : 0; for (const { p, place, jump, end, says } of all) { p.style.setProperty('--at', (n + z) * end / steps / far); const a = 4 * z * (1 - z); place.style.translate = `0 ${-22 * a}px`; jump(a); says.textContent = end / steps * (z === 1 ? n + 1 : n) } }
  for (let k = 0; k < 30; k++) show(steps); let on = false, u = 0, last = 0
  const go = t => { if (!on) return; u += min(.04, (t - last) / 1000 || 0) * 1.5; last = t; if (u > steps + 3) u = 0; show(u); requestAnimationFrame(go) }
  if (!still) new IntersectionObserver(e => { const seen = e.at(-1).isIntersecting; if (seen && !on) { on = true; u = 0; last = performance.now(); requestAnimationFrame(go) } on = seen }).observe(box)
}
export function newWords(box) {
  for (const shelf of box.querySelectorAll('[data-lib]')) {
    const words = [...shelf.querySelectorAll('mark')].map(m => m.textContent)
    for (const code of shelf.querySelectorAll('pre code')) {
      const added = code.closest('.avec-mots') && words.length ? RegExp(`^(\\s*|.*await</span> )(${words.join('|')})(?= )`) : null
      code.innerHTML = teinte(code.textContent, 'froglet').split('\n').map(l => `<span class="ligne">${(added ? l.replace(added, '$1<mark>$2</mark>') : l).replace(/(import<\/span> |with )syntax\b/, (m, before) => before === 'with ' ? '<span class="kw">with syntax</span>' : `${before}<span class="kw">syntax</span>`)}\n</span>`).join('')
    }
  }
  const aim = () => { const path = box.querySelector('[name=adresse]:checked').value; for (const l of box.querySelectorAll('article[data-lib=http] .ligne')) l.toggleAttribute('data-lit', l.textContent.includes(`get "${path}"`) || l.textContent.includes(`get("${path}"`)) }
  box.querySelector('.adresses').addEventListener('change', aim); aim(); race(box.querySelector('.course'))
  new IntersectionObserver(e => box.toggleAttribute('data-seen', e.at(-1).isIntersecting)).observe(box)
}
