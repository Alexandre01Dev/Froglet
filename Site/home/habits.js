// Les vieux reflexes : on ecrit comme avant, frog met ses mots a la place. seuls : les langages a montrer, tous sinon.
import { phrase } from './words.js'
import { REFLEXES } from './reflexes.js'
import { filet } from './net.js'
import { ech, teinte, volet } from './code.js'
import { repare } from './compiler.js'
import { icons } from './icons.js'
const $ = i => document.getElementById(i)
export function habits(seuls) {
  const VIEUX = REFLEXES.filter(v => !seuls || seuls.includes(v.nom))
  const lr = $('origines'), chasseur = filet($('filet')); chasseur.fige(.9); chasseur.demarre(); let or = 0, ronde = 0
  const vr = volet($('reflexe'), VIEUX[0].avant, { langue: 'vieux', change: () => { ronde++; chasseur.vide(); auRepos() } })
  const etatReflexe = (t, bien) => { $('corrigeEtat').className = bien ? 'ok' : 'ok non'; $('corrigeEtat').textContent = t }
  const auRepos = () => { $('corrige').textContent = 'frog check'; $('corrige').disabled = false; etatReflexe(phrase('habit', { name: VIEUX[or].nom }), false) }
  function origine(i) { or = i; ronde++; chasseur.vide(); vr.mets(VIEUX[i].avant); [...lr.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)); auRepos() }
  VIEUX.forEach((v, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.textContent = v.nom; b.onclick = () => origine(i); lr.append(b) }); icons([...lr.children]); origine(0)
  $('corrige').onclick = async () => {
    const moi = ++ronde, avant = vr.texte, v = VIEUX[or]; if (avant === v.apres || $('corrige').textContent === phrase('again')) { origine(or); return } $('corrige').disabled = true
    let apres, mots, reste = []; if (avant === v.avant) { apres = v.apres; mots = v.mots } else { const r = await repare(avant).catch(() => null); if (!r || r.annule || moi !== ronde) { $('corrige').disabled = false; return } apres = r.texte; reste = r.restent; const vus = new Set(); mots = []; for (const f of r.faits) { const a = f.avant.trim().split(/(\s+|[()\[\]{},;])/), b = f.apres, m = a.find(x => x.trim() && !b.includes(x.trim())); if (m && !vus.has(m)) { vus.add(m); mots.push([f.ligne, m.trim().slice(0, 18)]) } } }
    const A = avant.split('\n'), B = apres.split('\n'), code = $('reflexe').querySelector('code'), H = parseFloat(getComputedStyle(code).lineHeight) || 23; const peins = faites => { code.innerHTML = A.map((l, i) => l === (B[i] ?? l) ? teinte(l, 'froglet') : faites.has(i) ? `<span class="neuve">${teinte(B[i], 'froglet')}</span>` : `<span class="vieille">${ech(l)}</span>`).join('\n') }
    const faites = new Set(); peins(faites); etatReflexe(phrase('reads'), false); const r = code.getBoundingClientRect(), base = new Map(); for (const [l, m] of mots) base.set(l, (base.get(l) || 0) + 1)
    const col = (l, m) => { const i = A[l - 1].indexOf(m.replace(/ … /g, ' ').split(' ')[0]); return r.left + Math.max(0, i) * 8.1 + 20 }
    await chasseur.chasse(mots.slice(0, 7).map(([l, m]) => ({ mot: m, x: Math.min(col(l, m), r.left + 420), y: r.top + (l - .5) * H, la: () => { const k = base.get(l) - 1; base.set(l, k); if (!k) { faites.add(l - 1); if (moi === ronde) peins(faites) } } }))); if (moi !== ronde) return
    vr.mets(apres); $('corrige').disabled = false; $('corrige').textContent = phrase('again'); const n = A.filter((l, i) => l !== B[i]).length; reste.length ? etatReflexe((n ? phrase('repaired', { count: n }) + '. ' : '') + phrase('line', { line: reste[0].line, message: reste[0].message }), false) : etatReflexe(n ? phrase('isFroglet', { count: n }) : phrase('nothing'), true)
  }
  return chasseur
}
