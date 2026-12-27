// Une petite liste de choix, pour les enums : sous un noeud ou sous un mot du code. Fleches, Entree, Echap, ou un clic ailleurs.
import { maison } from './words.js'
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

/** Le menu d'un fil qu'on lache dans le vide : les noeuds possibles, ranges par fonction, et un champ pour chercher. `groupes` : [{ nom, broche, valeurs }]. */
export function palette(rect, groupes, { choisir, survole, ferme, titre, cherche }) {
  fermeMenu(); const m = document.createElement('div'); m.className = 'menu palette'; m.setAttribute('role', 'dialog'); m.setAttribute('aria-label', titre); const avant = document.activeElement
  const champ = document.createElement('input'); champ.type = 'text'; champ.placeholder = cherche; champ.setAttribute('aria-label', cherche); champ.spellcheck = false; champ.autocomplete = 'off'; m.append(champ); const tous = []
  for (const g of groupes) {
    const f = document.createElement('div'), h = document.createElement('b'), L = document.createElement('div'); f.setAttribute('role', 'group'); f.setAttribute('aria-label', g.nom); h.textContent = g.nom; h.className = 'pal-' + g.nom; L.className = 'pal-choix'; f.append(h, L); m.append(f)
    for (const v of g.valeurs) { const b = document.createElement('button'); b.type = 'button'; b.textContent = v; b.onclick = () => { fini = true; fermeMenu(); choisir(g.nom, v) }; b.onpointerenter = e => { if (e.pointerType === 'mouse') { vise(b); clearTimeout(m.t); m.t = setTimeout(() => survole?.(g.nom, v), 140) } }; b.dataset.mots = (g.nom + ' ' + g.broche + ' ' + v).toLowerCase(); L.append(b); tous.push(b) }
  }
  let fini = false, choix = null; const vus = () => tous.filter(b => !b.hidden), vise = b => { choix?.classList.remove('la'); choix = b; b?.classList.add('la') }
  champ.oninput = () => { const q = champ.value.trim().toLowerCase(); for (const b of tous) b.hidden = !!q && !b.dataset.mots.includes(q); for (const f of m.querySelectorAll('[role=group]')) f.hidden = ![...f.querySelectorAll('button')].some(b => !b.hidden); vise(q ? vus().find(b => b.textContent.toLowerCase().startsWith(q)) || vus()[0] : null) }
  maison().append(m); const l = m.offsetWidth, h = m.offsetHeight, x = Math.max(8, Math.min(rect.left, innerWidth - l - 8)), sous = rect.bottom + 8 + h < innerHeight || rect.top < h + 16; m.style.left = x + scrollX + 'px'; m.style.top = (sous ? rect.bottom + 8 : rect.top - h - 8) + scrollY + 'px'
  const dehors = e => { if (!m.contains(e.target)) fermeMenu() }
  const touche = e => {
    if (e.key === 'Escape') { e.preventDefault(); fermeMenu(); avant?.focus?.({ preventScroll: true }) } else if (e.key === 'Enter' && document.activeElement === champ) { e.preventDefault(); (choix || vus()[0])?.click() }
    else if (/^Arrow(Up|Down|Left|Right)$/.test(e.key) && !(document.activeElement === champ && /Left|Right/.test(e.key))) { e.preventDefault(); const V = vus(), i = V.indexOf(choix), d = /Down|Right/.test(e.key) ? 1 : -1, b = V[(i < 0 ? (d > 0 ? 0 : V.length - 1) : i + d + V.length) % V.length]; vise(b); if (b) survole?.(b.closest('[role=group]').getAttribute('aria-label'), b.textContent) }
  }
  setTimeout(() => addEventListener('pointerdown', dehors, true)); addEventListener('keydown', touche, true); if (matchMedia('(pointer:fine)').matches) champ.focus({ preventScroll: true })
  ouvert = () => { clearTimeout(m.t); m.remove(); removeEventListener('pointerdown', dehors, true); removeEventListener('keydown', touche, true); ferme?.(fini) }
}
