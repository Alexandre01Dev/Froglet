// Les livres qui demandent le vrai frog : des fichiers, des arguments, des essais, un effet graphique. Il tourne dans la page.
import { FROGLET } from './mots.js?v=59'
import { bassin } from './bassin.js?v=59'
let M = null, encours = false, apres = null, eau = null
const charge = async () => { const m = await import(FROGLET + 'frog-cli.js'); await m.charge(); return M = m }
export const range = () => { eau?.stop(); eau = null; apres = null }
/** Lance la commande du livre sur ce texte ; si l'on tape vite, seul le dernier texte compte. `encore` dit si le livre est toujours ouvert. */
export async function joueFrog(l, texte, o) {
  if (encours) { apres = [l, texte, o]; return } encours = true
  try {
    const m = M ?? await charge(), cwd = '/' + l.nom, r = await m.frog(l.frog, { cwd, files: Object.fromEntries(Object.entries({ ...l.fichiers, [l.fichier || 'main.flet']: texte }).map(([n, t]) => [cwd + '/' + n, t])) })
    if (o.encore() && !apres) { const net = r.out.replace(new RegExp(cwd + '/', 'g'), '').trimEnd(); if (l.dessin && r.code === 0) { o.page.hidden = false; eau ??= bassin(o.page); eau?.mets(r.out); o.ecris('', false) } else o.ecris((l.dessin ? '' : `$ frog ${l.frog.join(' ')}\n`) + net, /^error /m.test(net)) }
  } catch (x) { if (!M && o.encore()) o.ecris(l.sortie, false); else if (o.encore()) console.warn(x) }
  encours = false; if (apres) { const a = apres; apres = null; joueFrog(...a) }
}
