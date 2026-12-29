// The languages plugged into the same program. shell/plugs.fletx draws the sockets, the cords and the lines: here a click only moves
// data-on, and the styles do the rest. A drawing is awake while its language is plugged in and the section is on the screen.
import { charm } from './charms.js'
const still = matchMedia('(prefers-reduced-motion: reduce)').matches

export function plugs(box) {
  const sockets = [...box.querySelectorAll('.prise')], number = box.querySelector('.combien b'); let seen = false
  const isOn = e => e.hasAttribute('data-on')
  const breathe = s => { const d = s.querySelector('svg'); seen && isOn(s) ? d.unpauseAnimations() : d.pauseAnimations() }
  for (const s of sockets) {
    s.querySelector('.dessin').innerHTML = charm(s.dataset.plug, still)
    s.onclick = () => {
      const on = !isOn(s); for (const e of box.querySelectorAll(`[data-plug="${s.dataset.plug}"]`)) e.toggleAttribute('data-on', on)
      s.setAttribute('aria-checked', on); const n = sockets.filter(isOn).length; number.textContent = n; box.toggleAttribute('data-all', n === sockets.length); breathe(s)
      if (on && !still) s.querySelector('svg').animate([{ scale: '1' }, { scale: '1.08 .86', offset: .25 }, { scale: '.95 1.09', offset: .55 }, { scale: '1' }], { duration: 420, easing: 'ease-in-out' })
    }
  }
  new IntersectionObserver(e => { seen = e.at(-1).isIntersecting; box.toggleAttribute('data-seen', seen); sockets.forEach(breathe) }).observe(box)
}
