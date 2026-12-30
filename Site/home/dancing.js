// Tadpole : la grenouille danse le programme, en code ou en noeuds. Le texte est dans la section #tadpole.
import { phrase } from './words.js'
import { tadpole, ENUMS } from './tadpole.js'
import { danse } from './dance.js'
import { volet } from './code.js'
import { menu } from './menu.js'
import { execute, dis } from './compiler.js'
const $ = i => document.getElementById(i)
export function dancing() {
  const SCENE = `export enum Music { Disco, Slow }
  export enum Move { Jump, Spin, Split, Wave, Moonwalk, Robot }
  export enum Drink { HotChocolate, Tea, Lemonade }
  export fun dance(move: Move) { print("dance \${move}"); }
  export fun drink(what: Drink) { print("drink \${what}"); }
  `
  const pd = $('piste'), largeurPiste = () => Math.round(pd.clientWidth / Math.min(.31, pd.clientHeight / 900 || .31))
  const piste = danse(pd, { largeur: largeurPiste() }); piste.fige(.9); piste.demarre()
  const lecture = document.createElement('div'); lecture.className = 'lecture'
  const td = tadpole($('toile'), { change: t => { dd?.mets(t); td.libre(false); etatDanse(null); bouton() }, musique: n => piste.musique(n), joue: (f, a) => f ? piste.fait(f, a) : piste.stop(), ligne: n => { lecture.style.opacity = n ? 1 : 0; if (n) lecture.style.transform = `translateY(${(n - 1) * 100}%)` } })
  const etatDanse = f => { $('danseEtat').className = f ? 'ok non' : 'ok'; $('danseEtat').textContent = f || phrase('ok') }
  // le bouton qui ecrit une fonction : un noeud neuf en nait
  const NOM = 'encore', monNoeud = $('monNoeud'), bouton = () => { const la = td.a(NOM); monNoeud.textContent = monNoeud.dataset[la ? 'retire' : 'cree'] }
  monNoeud.onclick = () => { libre++; clearTimeout(libreDanse.t); td.mien(NOM, [{ f: 'dance', a: 'Jump' }, { f: 'dance', a: 'Moonwalk' }]) }
  let libre = 0
  async function libreDanse(t) {                                                  // un programme que les noeuds de cette page ne savent pas dessiner : on l'execute pour de vrai
    const moi = ++libre; td.arrete(); const r = await execute({ 'main.flet': t, 'stage.flet': SCENE }, 'main.flet'); if (r.annule || moi !== libre) return
    if (r.fautes) { etatDanse(dis(r.fautes[0])); return } etatDanse(null); const mus = t.match(/show\([^)]*Music\.(\w+)/); piste.musique(mus ? mus[1] : 'Disco')
    for (const l of r.lignes.slice(0, 60)) { const m = l.match(/^(dance|drink) (?:\w+\.)?(\w+)$/); if (moi !== libre) return; if (m) await piste.fait(m[1], m[2]) }
  }
  const dd = volet($('danse'), td.code(), { propose: { nom: 'main.flet', fichiers: () => ({ 'main.flet': dd.texte }) }, change: t => { clearTimeout(libreDanse.t); libre++; const x = td.recoit(t); td.libre(!!x); if (!x) { etatDanse(null); bouton(); return } if (x.faute) { etatDanse(phrase('line', { line: x.faute[0], message: x.faute[1] })); return } libreDanse.t = setTimeout(() => libreDanse(t), 350) }, apres: h => h.replace(/(<span class="ty">(?:Music|Move|Drink)<\/span><span class="pu">\.<\/span>)<span class="pr">(\w+)<\/span>/g, '$1<span class="pr choisir">$2</span>') })
  $('danse').querySelector('pre').parentNode.prepend(lecture)
  dd.zone.addEventListener('click', () => {                                       // un clic sur une valeur d'enum ouvre la liste
    const v = dd.zone.value, i = dd.zone.selectionStart; if (i !== dd.zone.selectionEnd) return; const re = /\b(Music|Move|Drink)\.(\w+)/g; let m; while ((m = re.exec(v)) && !(i >= m.index && i <= m.index + m[0].length)); if (!m || v.slice(0, m.index).split('\n').pop().startsWith('import')) return
    const code = $('danse').querySelector('code'), w = document.createTreeWalker(code, 4), deb = m.index + m[1].length + 1; let n, k = 0; while ((n = w.nextNode()) && k + n.data.length <= deb) k += n.data.length; if (!n) return; const r = document.createRange(); r.selectNodeContents(n)
    menu(r.getBoundingClientRect(), ENUMS[m[1]], m[2], { titre: m[1], choisir: o => { const z = dd.zone; z.value = v.slice(0, deb) + o + v.slice(deb + m[2].length); z.selectionStart = z.selectionEnd = deb + o.length; z.dispatchEvent(new Event('input')) }, survole: m[1] === 'Music' ? null : o => { td.arrete(); piste.fait(m[1] === 'Move' ? 'dance' : 'drink', o) } })
  })
  $('lance').onclick = () => { libre++; $('toile').classList.contains('libre') ? libreDanse(dd.zone.value) : td.lance() }
  addEventListener('resize', () => { piste.cadre(largeurPiste()); td.range() }); td.range()
  return piste
}
