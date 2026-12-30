// An AI that writes Froglet, gets it wrong, reads what frog says and puts it right. The robot plays the AI; its two programs are in the
// page (data-wrong, data-right). frog is the real one, in the terminal of the page: what it says is what it says of these programs.
import { phrase, FROGLET } from './words.js'
import { robot } from './robot.js'
import { terminal } from './terminal.js'
const $ = i => document.getElementById(i), wait = t => new Promise(go => setTimeout(go, t))
export function learning() {
  const frog = () => import(FROGLET + 'frog-cli.js'), machine = robot($('robot')); machine.fige(.9); machine.demarre()
  const { wrong, right } = $('apprend').dataset, steps = [...document.querySelectorAll('[data-asks]')], still = matchMedia('(prefers-reduced-motion: reduce)').matches; let turn = 0
  const screen = terminal($('terminal'), { module: frog, fichiers: { 'main.flet': wrong }, humeur: mood => machine.est(mood),
    fini(command, ok) { const now = steps.find(b => b.classList.contains('court')); now?.classList.remove('court'); now?.classList.add(ok ? 'fait' : 'rate') } })
  async function play(b, asked) {
    const k = steps.indexOf(b); for (const one of steps) one.setAttribute('aria-pressed', one === b); b.classList.remove('fait', 'rate'); b.classList.add('court'); machine.dit(b.querySelector('b').textContent)
    screen.pose('main.flet', k < 2 ? wrong : right)
    if (k === 2) { const old = wrong.split('\n'); for (const line of right.split('\n')) if (!old.includes(line)) screen.ecris('+ ' + line.trim(), 't-plus'); machine.est('tape'); await wait(still ? 0 : 700) }
    await screen.tape(b.dataset.asks, asked); b.classList.remove('court')
  }
  /** The four steps, one after the other, until the reader takes over. */
  async function all() { const mine = ++turn; for (const b of steps) b.classList.remove('fait', 'rate', 'court'); for (const b of steps) { await play(b, false); if (mine !== turn) return; await wait(still ? 0 : 1500); if (mine !== turn) return } }
  for (const b of steps) b.onclick = () => { turn++; play(b, true) }; $('rejoue').onclick = all; screen.propose('frog check main.flet')
  if (!navigator.connection?.saveData) { const near = new IntersectionObserver(seen => { if (!seen.at(-1).isIntersecting) return; near.disconnect(); if (!turn) all() }, { threshold: .7 }); near.observe($('terminal')) }
  return machine
}
