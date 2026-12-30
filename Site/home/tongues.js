// Languages of one's own: the dice (dice.js), mini-C and mini-Go. A tab turns the window over like a card, and the program of the new
// language is in the hands of the reader: its three files can be changed, and the page's compiler reads them again. What the program
// prints comes out of the chest.
import { phrase } from './words.js'
import { dice } from './dice.js'
import { volet } from './code.js'
import { execute, charge, dis } from './compiler.js'
const EASE = 'cubic-bezier(.2,1.2,.35,1)', FILES = ['program', 'main', 'rules']

/** One language: its window, and the button that runs its program. */
function tongue(win, button, chest) {
  const id = win.dataset.window, part = name => win.querySelector(`[data-part=${name}]`), out = part('prints'), state = win.querySelector('.etat span'), told = out.textContent.trim(), first = {}, sheets = {}; let turn = 0, timer = 0
  const untouched = () => FILES.every(name => sheets[name].texte === first[name])
  /** What the program prints. null: it is wrong, or a newer run took its place. */
  async function run() {
    const mine = ++turn, { PARTS } = await import('./kernel-parts.js'), r = await execute({ ...PARTS[id], [win.dataset.file]: sheets.program.texte, [id + '.fgram']: sheets.rules.texte, 'main.flet': sheets.main.texte }, 'main.flet').catch(() => null)
    if (mine !== turn || r?.annule) return null; if (!r || r.fautes && untouched()) return untouched() ? told : null   // a page with an older compiler keeps the recorded answer
    state.className = r.fautes ? 'ok non' : 'ok'; state.textContent = r.fautes ? dis(r.fautes[0], true) : phrase('ok'); return r.lignes?.join('\n') ?? null
  }
  const change = () => { clearTimeout(timer); timer = setTimeout(async () => { const said = await run(); if (said !== null) out.textContent = said }, 300) }
  for (const name of FILES) { first[name] = part(name).textContent.trim(); sheets[name] = volet(part(name), first[name], { change }) }
  button.addEventListener('pointerenter', () => charge().catch(() => {}), { once: true })
  button.onclick = async () => { button.disabled = true; out.textContent = '…'; const said = await run(); out.textContent = said ?? ''; if (said) await chest.donne(said.split('\n')[0]); button.disabled = false }
}

export function tongues(q) {
  const box = document.getElementById('syntaxe'), chest = dice(q), all = what => [...box.querySelectorAll(what)], tabs = all('[data-tongue]'), windows = all('[data-window]'), abouts = all('[data-about]'), still = matchMedia('(prefers-reduced-motion: reduce)'); let at = 0, turn = 0
  windows.slice(1).forEach((win, k) => tongue(win, abouts[k + 1].querySelector('button'), chest))
  async function show(k) {
    if (k === at) return; const mine = ++turn, way = k > at ? 1 : -1, old = windows[at], next = windows[k], high = old.offsetHeight; at = k
    tabs.forEach((tab, i) => tab.setAttribute('aria-pressed', i === k)); abouts.forEach((about, i) => { about.hidden = i !== k }); const only = () => windows.forEach(win => { win.hidden = win !== windows[at] })
    if (still.matches) return only(); abouts[k].animate([{ opacity: 0, translate: `${24 * way}px 0` }, { opacity: 1, translate: '0 0' }], { duration: 360, easing: EASE })
    const side = angle => `perspective(1500px) rotateY(${angle}deg) scale(.93)`
    if (!old.hidden) await old.animate([{ transform: 'perspective(1500px)' }, { transform: side(-88 * way) }], { duration: 210, easing: 'cubic-bezier(.6,0,.9,.5)' }).finished.catch(() => {})
    if (mine !== turn) return; only(); const now = next.offsetHeight
    next.parentNode.animate([{ height: high + 'px' }, { height: now + 'px' }], { duration: 420, easing: 'cubic-bezier(.22,1,.36,1)' }); next.animate([{ transform: side(88 * way) }, { transform: 'perspective(1500px)' }], { duration: 560, easing: EASE })
    for (const code of next.querySelectorAll('.volet code')) { const lines = code.textContent.split('\n').length; code.animate([{ clipPath: 'inset(0 -900px 100% 0)' }, { clipPath: 'inset(0 -900px 0 0)' }], { duration: Math.min(900, 60 * lines), delay: 180, easing: `steps(${lines})`, fill: 'backwards' }) }
  }
  tabs.forEach((tab, k) => { tab.onclick = () => show(k) })
  return chest
}
