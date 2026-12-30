// Le repos de l'accueil. Apres 30 s sans un geste dans la page, les scenes s'arretent ou elles en sont : une page laissee ouverte
// ne coute plus rien. Le premier geste les relance ; chacune borne deja son pas de temps, donc rien ne saute.
// Et le rythme : un ecran a 120 images par seconde ferait dessiner deux fois plus pour rien. Les scenes vont a 60 au plus, toutes
// ensemble, dans la meme image ; le defilement, lui, garde le rythme de l'ecran.
// A importer en premier : toutes les boucles de la page passent par requestAnimationFrame.
const REPOS = 30000, PAS = 11, vraie = window.requestAnimationFrame.bind(window)
let geste = performance.now(), dort = false, numero = 0, demande = false, derniere = 0, attend = new Map()
const pousse = () => { if (!demande && !dort && attend.size) { demande = true; vraie(image) } }
function image(t) {
  demande = false; if (dort) return; if (t - derniere < PAS) return pousse()
  derniere = t; const l = attend; attend = new Map(); for (const [n, f] of l) if (!parties.delete(n)) try { f(t) } catch (e) { reportError(e) } parties.clear(); pousse()
}
const parties = new Set(), eveille = () => { geste = performance.now(); if (!dort) return; dort = false; delete document.documentElement.dataset.repos; pousse() }
window.requestAnimationFrame = f => {
  if (!dort && performance.now() - geste > REPOS && !new URLSearchParams(location.search).has('film')) { dort = true; document.documentElement.dataset.repos = '' }
  attend.set(++numero, f); pousse(); return numero
}
window.cancelAnimationFrame = n => { if (!attend.delete(n)) parties.add(n) }
for (const g of ['pointermove', 'pointerdown', 'wheel', 'touchstart', 'keydown', 'scroll', 'focus']) addEventListener(g, eveille, { passive: true, capture: true })
document.addEventListener('visibilitychange', () => { if (!document.hidden) eveille() })
