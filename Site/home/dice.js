// Votre propre syntaxe : une phrase par face du de. Le compilateur de la page lit la grammaire, le fichier et le programme pour de vrai.
import { phrase, langue } from './words.js'
import { DE } from './dice-languages.js'
import { coffre } from './chest.js'
import { volet } from './code.js'
import { execute, charge, dis } from './compiler.js'
const $ = i => document.getElementById(i)
export function dice(q) {
  const LD = DE[q.get('langue') || langue] || DE.en, PROG_DE = LD['main.flet'].trim(), avecDe = (t, n) => t.replace(/(const dice = )\d+/, '$1' + n)
  let faceDe = 6, essaiDe = 0
  const motsCles = () => { const m = new Set(); for (const [, l] of (vm?.texte ?? LD['prizes.fgram']).matchAll(/keywords((?:\s+"[^"]*")+)/g)) for (const [, w] of l.matchAll(/"([^"]*)"/g)) for (const x of w.split(/\s+/)) m.add(x); return m }
  let vm = null; const teinteRegles = h => { const m = motsCles(); return h.replace(/[\p{L}\p{M}’']+/gu, (w, i, s) => s[i - 1] !== '<' && s[i - 1] !== '/' && !/<[^>]*$/.test(s.slice(0, i)) && m.has(w) ? `<span class="kw">${w}</span>` : w) }
  const etatDe = f => { $('regleEtat').className = f ? 'ok non' : 'ok'; $('regleEtat').textContent = f || phrase('ok') }
  const fichiersDe = () => ({ 'project.pad': LD['project.pad'], 'prizes.fgram': vm.texte, 'chest.prizes': vg.texte, 'main.flet': vd.texte })
  async function ouvreCoffre() { const moi = ++essaiDe, r = await execute(fichiersDe(), 'main.flet').catch(() => null); if (!r || r.annule || moi !== essaiDe) return null; etatDe(r.fautes ? dis(r.fautes[0], true) : null); return r.lignes?.join('\n') ?? null }
  const change = () => { clearTimeout(change.t); change.t = setTimeout(async () => { const s = await ouvreCoffre(); if (s !== null) $('tirage').textContent = s }, 260) }
  const vg = volet($('regles'), LD['chest.prizes'].trim(), { langue: 'regles', change, apres: teinteRegles })
  vm = volet($('gram'), LD['prizes.fgram'].trim(), { change: () => { vg.mets(vg.texte); change() } }); vg.mets(vg.texte)
  const vd = volet($('progDe'), PROG_DE, { change, apres: h => h.replace(/(dice <span class="op">=<\/span> )<span class="nu2">(\d+)/, '$1<span class="nu2 mut">$2') })
  const simple = n => { for (const l of LD['chest.prizes'].trim().split('\n')) { const m = l.match(/(\d+)/); if (m && +m[1] === n) return l.slice(m.index + m[1].length).trim().replace(/^on gagne /, '') } return LD['chest.prizes'].trim().split('\n').pop().replace(/^sinon /, '') }
  const caisse = coffre($('coffre'), { quand: async (quoi, face) => {
    if (quoi !== 'face') return; faceDe = face; vd.mets(avecDe(vd.texte, face)); let s = await Promise.race([ouvreCoffre(), new Promise(r => setTimeout(r, 6000, null))]); if (s === null && vg.texte === LD['chest.prizes'].trim()) s = simple(face)
    $('tirage').textContent = s ?? ''; caisse.ouvre(s || 'mouche').then(() => { $('lancer').disabled = false })
  } }); caisse.fige(.9); caisse.demarre()
  $('lancer').addEventListener('pointerenter', () => charge().catch(() => {}), { once: true })
  $('lancer').onclick = () => { if (caisse.lance(1 + Math.floor(Math.random() * 6))) { $('lancer').disabled = true; $('tirage').textContent = '…' } }
  return caisse
}
