// One file, and what is made of it: a program, a page, a C library, a Python package. The page is the real one, compiled and run here.
import { phrase } from './words.js'
import { SORTIES } from './outputs.js'
import { magie } from './magic.js'
import { lien, mot } from './stroke.js'
import { volet } from './code.js'
import { compile, lance_ as launch } from './compiler.js'
const $ = i => document.getElementById(i)
export function targets() {
  const uses = SORTIES.usages, names = $('cibles'), frog = magie($('magie')), cord = lien($('fenetres2')); frog.fige(.9); frog.demarre(); let at = 0, running = null
  volet($('roueFlet'), SORTIES.wheel, { apres: h => h.replace('<span class="fn">turn</span>', '<span class="fn relie">turn</span>') })
  const join = moving => cord.trace(mot($('roueFlet').querySelector('code'), 'turn('), mot($('usage').querySelector('code'), uses[at].mot), moving)
  function show(i, moving = true) {
    at = i; const u = uses[i]; $('nomUsage').textContent = u.fichier; volet($('usage'), u.code, { langue: u.langue, apres: h => h.replace(new RegExp(`(<span class="fn">)(${u.mot})(</span>)`), '<span class="fn relie">$2$3') })
    $('faire').textContent = u.sortie; [...names.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); if (moving) frog.sors(u.cle); join(moving); page(u)
  }
  async function page(u) {
    const box = $('pageSortie'); running?.stop?.(); running = null; box.hidden = u.cle !== 'page'; if (box.hidden) return; box.innerHTML = '<button type="button">Rolled 0.00 m</button>'
    try { let r; do { r = await compile({ 'main.fletx': u.code, 'wheel.flet': SORTIES.wheel }, 'main.fletx'); if (r.cancelled) await new Promise(q => setTimeout(q, 90)) } while (r.cancelled && !box.hidden); if (!r.ok || box.hidden) return; box.replaceChildren(); running = launch(r.module, box) } catch { /* the button stays as it is */ }
  }
  uses.forEach((u, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = phrase(u.nom); b.onclick = () => show(i); names.append(b) }); show(0, false)
  addEventListener('resize', () => join(false)); document.fonts.ready.then(() => join(false))
  new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); show(at) } }, { threshold: .5 }).observe($('fenetres2'))
  return frog
}
