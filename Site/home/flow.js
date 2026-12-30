// What a tab changes does not jump: the frame goes from the height it had to its new one, what is in it comes up a little, and the
// code runs down line after line, like water. Nothing moves for whoever asks for less motion.
const EASE = 'cubic-bezier(.22,1,.36,1)', still = matchMedia('(prefers-reduced-motion: reduce)')

/** From one panel to the next: `change` hides the old one and shows the new one. */
export function flow(old, next, change) {
  const high = old?.offsetHeight ?? 0; change(); if (still.matches || old === next || !next.offsetHeight) return
  const now = next.offsetHeight; if (high && high !== now) next.animate([{ height: high + 'px', overflow: 'clip' }, { height: now + 'px', overflow: 'clip' }], { duration: 460, easing: EASE })
  ;[...next.children].forEach((part, i) => part.animate([{ opacity: 0, translate: '0 10px' }, { opacity: 1, translate: '0 0' }], { duration: 420, delay: i * 45, easing: EASE, fill: 'backwards' }))
  pour(next)
}

/** The code of a panel comes from its first line to its last. */
export function pour(panel) {
  if (still.matches) return
  for (const code of panel.querySelectorAll('.extrait code, .volet pre')) code.animate([{ clipPath: 'inset(-6px -900px 100% -60px)' }, { clipPath: 'inset(-6px -900px -6px -60px)' }], { duration: Math.min(700, 260 + 26 * code.textContent.split('\n').length), delay: 110, easing: 'cubic-bezier(.4,0,.2,1)', fill: 'backwards' })
}
