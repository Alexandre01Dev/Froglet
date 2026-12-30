// La bibliotheque : on prend un livre sur l'etagere, son exemple tourne pour de vrai dans la page.
import { phrase, maison } from './words.js'
import { rayon } from './library.js'
import { LIVRES } from './outputs.js'
import { joueFrog, range } from './frog-books.js'
import { volet } from './code.js'
import { compile, lance_, dis, la } from './compiler.js'
const $ = i => document.getElementById(i)
export function shelf() {
  const et = $('rayon'), COUL = ['#138A7A', '#86C440', '#FFD25A', '#FF6F61', '#1E5138', '#8FDCCB', '#E9C48F', '#C9E3A8']
  LIVRES.forEach((l, i) => { const b = document.createElement('button'), c = COUL[(i * 5 + (i >> 3) * 3) % 8]; b.type = 'button'; b.className = 'livre'; b.style.cssText = `--c:${c};--h:${76 + (i * 37) % 24}%;color:${['#138A7A', '#FF6F61', '#1E5138'].includes(c) ? '#fff' : '#15261D'}`; b.innerHTML = `<span>${l.nom}</span>`; b.setAttribute('aria-pressed', 'false'); b.onclick = () => prends(l); et.append(b); l.b = b })
  const biblio = rayon(et), page = $('pageLivre'); biblio.demarre(); let ouvertL = null, lectureL = 0, court = null
  async function joueLivre(l, texte) {                                            // le vrai compilateur, puis le programme, ligne par ligne
    const moi = ++lectureL, f = l.fichier || 'main.flet'; court?.stop?.(); court = null; if (l.frog) { joueFrog(l, texte, { page, encore: () => ouvertL === l, ecris(t, rouge) { $('resultat').textContent = t; $('resultat').hidden = t === ''; $('resultat').classList.toggle('rouge', rouge) } }); return } let r; try { r = await compile({ [f]: texte }, f) } catch { if (moi === lectureL && texte === l.code) $('resultat').textContent = l.sortie; return }
    if (r.cancelled) { if (moi === lectureL) setTimeout(() => moi === lectureL && joueLivre(l, texte), 90); return } if (moi !== lectureL) return
    const faute = r.problems.find(p => p.severity !== 'warning'); $('resultat').classList.toggle('rouge', !r.ok); page.replaceChildren(); page.hidden = !(r.ok && r.module.screen); $('resultat').hidden = !page.hidden; if (!r.ok) { $('resultat').textContent = dis(faute); return }
    const S = []; $('resultat').textContent = ''; const dehors = page.hidden ? atelier2 : page; dehors.replaceChildren(); court = lance_(r.module, dehors, { onPrint: t => { if (moi !== lectureL || S.length > 60) return; S.push(t); $('resultat').textContent = S.join('\n') }, onProblem: p => { if (moi === lectureL) { $('resultat').hidden = false; $('resultat').textContent = [...S, dis(p)].join('\n'); $('resultat').classList.add('rouge') } } })
  }
  const atelier2 = document.createElement('div'); atelier2.className = 'atelier'; maison().append(atelier2)
  const vl = volet($('exemple'), '', { propose: { nom: 'main.flet', fichiers: () => ({ [ouvertL?.fichier || 'main.flet']: vl.texte }), get fichier() { return ouvertL?.fichier } }, change: t => { clearTimeout(joueLivre.t); joueLivre.t = setTimeout(() => ouvertL && joueLivre(ouvertL, t), 220) } })
  function prends(l, direct) {
    ouvertL = l; for (const x of LIVRES) { x.b.classList.toggle('sorti', x === l); x.b.setAttribute('aria-pressed', x === l) } biblio.va(l.b.offsetLeft + l.b.offsetWidth / 2, direct); $('nomLivre').textContent = l.nom; $('dit').textContent = phrase(l.dit); vl.mets(l.code); range(); page.replaceChildren(); $('resultat').classList.remove('rouge'); $('resultat').hidden = false; page.hidden = true
    if (direct) $('resultat').textContent = l.sortie; else { $('resultat').textContent = la() && !l.frog ? '' : l.sortie; $('resultat').hidden = !!l.dessin; joueLivre(l, l.code) }
  }
  prends(LIVRES[0], true); addEventListener('resize', () => biblio.cadre()); document.fonts.ready.then(() => { biblio.cadre(); biblio.va(ouvertL.b.offsetLeft + ouvertL.b.offsetWidth / 2, true) })
  return biblio
}
