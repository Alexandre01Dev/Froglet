// Le vrai compilateur Froglet, ecrit en Froglet : il se charge seulement quand on touche au code, et tourne dans la page.
import { phrase, maison, FROGLET } from './mots.js?v=59'
let M = null, pret = null
export const charge = () => pret ??= import(FROGLET + 'froglet-page.js').then(async m => { await m.charge(); return M = m }).catch(e => { pret = null; throw e })
export const la = () => !!M
export const compile = async (files, entry) => (await charge()).compile(files, { entry })
export const lance_ = (module, element, o) => M.run(module, element, o)
/** Compile puis lance un programme sans ecran : rend ce qu'il imprime, ou ses problemes. */
export async function execute(files, entry) {
  const r = await compile(files, entry); if (r.cancelled) return { annule: true }; const fautes = r.problems.filter(p => p.severity !== 'warning'); if (!r.ok) return { fautes }
  const boite = document.createElement('div'), lignes = []; boite.hidden = true; maison().append(boite); const x = M.run(r.module, boite, { onPrint: l => { if (lignes.length < 200) lignes.push(String(l)) } })
  await new Promise(q => setTimeout(q, 0)); x.stop?.(); boite.remove(); return x.ok ? { lignes } : { fautes: x.problems }
}
export const dis = (p, avecFichier) => phrase(avecFichier ? 'fileLine' : 'line', p)
/** Repare un programme comme le fait `frog check` : on compile, on prend les lignes que le compilateur est sur de savoir ecrire, et on recommence. */
export async function repare(texte, tours = 14) {
  const faits = []; let restent = []
  for (let k = 0; k < tours; k++) {
    const r = await compile({ 'main.flet': texte }, 'main.flet'); if (r.cancelled) return { annule: true }
    const L = texte.split('\n'), vues = new Set(), sures = r.problems.filter(p => p.certain && typeof p.write === 'string' && !vues.has(p.line) && vues.add(p.line) && L[p.line - 1] !== undefined); restent = r.problems.filter(p => p.severity !== 'warning' && !p.certain)
    let change = false; for (const p of sures) { const avant = L[p.line - 1], marge = avant.match(/^\s*/)[0], apres = marge + p.write.trim(); if (apres === avant) continue; L[p.line - 1] = apres; faits.push({ ligne: p.line, avant, apres, code: p.code }); change = true }
    texte = L.join('\n'); if (!change) return { texte, faits, restent, ok: r.ok }
  }
  return { texte, faits, restent }
}
