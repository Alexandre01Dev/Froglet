// Une petite liste de choix, pour les enums : sous un noeud ou sous un mot du code. Fleches, Entree, Echap, ou un clic ailleurs.
import { maison } from './mots.js?v=59'
let ouvert = null
export const fermeMenu = () => { ouvert?.(); ouvert = null }
export function menu(rect, options, actuel, { choisir, survole, titre = '' }) {
  fermeMenu(); const m = document.createElement('div'); m.className = 'menu'; m.setAttribute('role', 'listbox'); m.setAttribute('aria-label', titre); const avant = document.activeElement
  for (const o of options) { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'option'); b.setAttribute('aria-selected', o === actuel); b.textContent = o; b.onclick = () => { fermeMenu(); choisir(o) }; if (survole) b.onpointerenter = e => { if (e.pointerType === 'mouse') { clearTimeout(m.t); m.t = setTimeout(() => survole(o), 140) } }; m.append(b) }
  maison().append(m); const l = m.offsetWidth, h = m.offsetHeight, x = Math.max(8, Math.min(rect.left, innerWidth - l - 8)), sous = rect.bottom + 6 + h < innerHeight; m.style.left = x + scrollX + 'px'; m.style.top = (sous ? rect.bottom + 6 : rect.top - h - 6) + scrollY + 'px'
  const dehors = e => { if (!m.contains(e.target)) fermeMenu() }, touche = e => { const B = [...m.children], i = B.indexOf(document.activeElement); if (e.key === 'Escape') { e.preventDefault(); fermeMenu(); avant?.focus?.() } else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); B[(i + (e.key === 'ArrowDown' ? 1 : B.length - 1)) % B.length].focus() } }
  setTimeout(() => addEventListener('pointerdown', dehors, true)); addEventListener('keydown', touche, true); (m.querySelector('[aria-selected=true]') || m.firstChild).focus({ preventScroll: true })
  ouvert = () => { clearTimeout(m.t); m.remove(); removeEventListener('pointerdown', dehors, true); removeEventListener('keydown', touche, true) }
}
