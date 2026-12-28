// Le repos de l'accueil. Apres 30 s sans un geste dans la page, les scenes s'arretent ou elles en sont : une page laissee ouverte
// ne coute plus rien. Le premier geste les relance ; chacune borne deja son pas de temps, donc rien ne saute.
// A importer en premier : toutes les boucles de la page passent par requestAnimationFrame.
const REPOS = 30000, vraie = window.requestAnimationFrame.bind(window), annule = window.cancelAnimationFrame.bind(window)
let geste = performance.now(), dort = false, numero = 0; const attend = new Map()
const eveille = () => { geste = performance.now(); if (!dort) return; dort = false; delete document.documentElement.dataset.repos; const l = [...attend.values()]; attend.clear(); for (const f of l) vraie(f) }
window.requestAnimationFrame = f => {
  if (!dort && performance.now() - geste > REPOS && !new URLSearchParams(location.search).has('film')) { dort = true; document.documentElement.dataset.repos = '' }
  if (!dort) return vraie(f); attend.set(--numero, f); return numero   // (un numero negatif : il attend le reveil)
}
window.cancelAnimationFrame = n => n < 0 ? attend.delete(n) : annule(n)
for (const g of ['pointermove', 'pointerdown', 'wheel', 'touchstart', 'keydown', 'scroll', 'focus']) addEventListener(g, eveille, { passive: true, capture: true })
document.addEventListener('visibilitychange', () => { if (!document.hidden) eveille() })
