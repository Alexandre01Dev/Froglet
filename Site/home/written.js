// Code that writes code: shell/written.fletx draws every idea, and a click chooses which one shows. The lines that frog writes come
// one after the other, as they would be written.
import { teinte as ink } from './code.js'
import { mark } from './mark.js'
import { flow } from './flow.js'
import { deriving, counting } from './deriving.js'

export function written(box) {
  const tabs = [...box.querySelectorAll('[data-idea]')], pieces = [...box.querySelectorAll('[data-piece]')], still = matchMedia('(prefers-reduced-motion: reduce)')
  for (const pre of box.querySelectorAll('pre[data-ink=froglet]')) pre.firstChild.innerHTML = ink(pre.textContent, 'froglet')
  for (const piece of pieces) for (const code of piece.querySelectorAll('.jumeaux .ribbit code')) piece.dataset.mark && mark(code, piece.dataset.mark, 'pair')
  const own = id => pieces.find(piece => piece.dataset.piece === id); deriving(own('derive'), ink); counting(own('count'), ink)
  const write = piece => { if (still.matches) return; let before = 0; for (const code of piece.querySelectorAll('.leur code')) { const lines = Math.max(3, code.textContent.split('\n').length); code.animate([{ clipPath: 'inset(0 -40px 100% -40px)' }, { clipPath: 'inset(0 -40px 0 -40px)' }], { duration: 90 * lines, delay: 200 + before, easing: `steps(${lines})`, fill: 'backwards' }); before += 90 * lines } }
  tabs.forEach((tab, k) => { tab.onclick = () => { tabs.forEach((one, i) => one.setAttribute('aria-pressed', i === k)); flow(pieces.find(p => !p.hidden), pieces[k], () => pieces.forEach((piece, i) => { piece.hidden = i !== k })) } })
  const near = new IntersectionObserver(seen => { if (seen.at(-1).isIntersecting) { near.disconnect(); write(pieces.find(p => !p.hidden)) } }, { threshold: .3 }); near.observe(box)
}
