// Les scenes qui jouent ce qu'un exemple de la documentation affiche (<Dance>, shell/site.fletx).
import { danse, NOMS } from './dance.js'
/** Une grenouille qui danse les pas imprimes : joue(['Spin', 'Wave']). */
export function dance(place) {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); place.append(svg); const large = () => Math.round(900 * Math.max(.6, svg.clientWidth / (svg.clientHeight || 1)))
  const d = danse(svg, { largeur: large() }); d.fige(.9); d.demarre(); new ResizeObserver(() => d.cadre(large())).observe(svg); let tour = 0
  return async lignes => { const moi = ++tour; d.stop(); for (const l of lignes.slice(0, 30)) { if (moi !== tour) return; if (NOMS.includes(l.trim())) await d.fait('dance', l.trim()) } }
}
