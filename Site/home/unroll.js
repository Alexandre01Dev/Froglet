// The part of the page that a button unrolls. shell/unroll.fletx draws it closed, with its top in view. Here the button opens it and brings
// it under the reader's eyes, or rolls it up again. The small drawings behind the button come up when it is on the screen.
import { charm } from './charms.js'
const still = matchMedia('(prefers-reduced-motion: reduce)').matches, HOW = { duration: 900, easing: 'cubic-bezier(.45,.05,.15,1)' }

/** box: the .deroule. open: unrolled from the start, for an address that asks for what is inside. */
export function unroll(box, open) {
  const roll = box.querySelector('.rouleau'), button = box.querySelector('.voile button'), eyes = [...box.querySelectorAll('[data-tongue]')]; let moving = null
  for (const e of eyes) e.innerHTML = charm(e.dataset.tongue, still)
  const turn = on => { box.toggleAttribute('data-closed', !on); roll.inert = !on; button.setAttribute('aria-expanded', on) }
  function go(on) {
    const from = roll.offsetHeight; moving?.cancel(); turn(on); const to = roll.offsetHeight, calm = still ? 'instant' : 'smooth'
    if (!still) { roll.classList.add('bouge'); moving = roll.animate([{ height: from + 'px' }, { height: to + 'px' }], HOW); const end = () => roll.classList.remove('bouge'); moving.onfinish = end }
    if (on) { box.scrollIntoView({ behavior: calm, block: 'start' }); roll.querySelector('button')?.focus({ preventScroll: true }) } else scrollBy({ behavior: calm, top: box.getBoundingClientRect().top - (innerHeight - to) / 2 })   // where it will be once closed, not where it still is
  }
  button.onclick = () => go(box.hasAttribute('data-closed'))
  if (open) turn(true)
  new IntersectionObserver(e => { const seen = e.at(-1).isIntersecting; box.toggleAttribute('data-seen', seen); for (const s of box.querySelectorAll('[data-tongue] svg')) seen ? s.unpauseAnimations() : s.pauseAnimations() }, { threshold: .6 }).observe(button)
}
