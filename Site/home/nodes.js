// Un petit programme vu en noeuds, comme dans Tadpole : les valeurs a gauche, ce qui les affiche a droite, un fil entre les
// deux. On y change un cas d'enum, un nombre, un texte ou un oui-non ; le code suit. Rien que des programmes simples :
// des enums, des valeurs, des print. Pour les autres, lis() rend null.
import { menu } from './menu.js'
const NOM = '[A-Za-z_]\\w*'
/** Les morceaux d'une valeur, avec leur place dans le texte : { sorte, texte, debut, fin }, et pour un cas d'enum, type et valeurs. */
function valeur(t, debut, enums) {
  const bout = (m, sorte) => ({ sorte, texte: m, debut, fin: debut + m.length }), reste = t.slice(debut)
  let m = reste.match(/^-?\d+(\.\d+)?(?=\s*[,);]|\s*$)/); if (m) return bout(m[0], 'nombre')
  m = reste.match(/^"[^"\\$]*"/); if (m) return bout(m[0], 'texte')
  m = reste.match(/^(true|false)\b/); if (m) return bout(m[0], 'ouinon')
  m = reste.match(new RegExp(`^(${NOM})\\.(${NOM})(\\([^()]*\\))?`)); if (!m || !enums.get(m[1])?.some(c => c.nom === m[2])) return null
  const v = { ...bout(m[0], 'cas'), type: m[1], cas: m[2], dedans: [] }; if (!m[3]) return v
  let i = debut + m[1].length + m[2].length + 2; for (const p of m[3].slice(1, -1).split(',')) { const k = p.length - p.trimStart().length, x = valeur(t, i + k, enums); if (!x) return null; v.dedans.push(x); i += p.length + 1 } return v
}
export function lis(texte) {
  const enums = new Map(), noeuds = [], net = texte.replace(/\/\/[^\n]*/g, c => ' '.repeat(c.length)); let i = 0, m
  const pas = r => { r.lastIndex = i; m = r.exec(net); if (m) i = r.lastIndex; return m }
  while (i < net.length) {
    if (pas(/[\s;]+/y)) continue
    if (pas(/enum\s+(\w+)\s*\{([^{}]*)\}/y)) { enums.set(m[1], m[2].split(/[,;\n](?![^(]*\))/).map(c => c.trim()).filter(Boolean).map(c => ({ nom: c.match(/^\w+/)[0], types: (c.match(/\(([^)]*)\)/)?.[1] ?? '').split(',').map(x => x.trim()).filter(Boolean) }))); continue }
    if (pas(new RegExp(`(?:const|var|${NOM}\\??)\\s+(${NOM})\\s*=\\s*`, 'y'))) { const nom = m[1], v = valeur(net, i, enums); if (!v) return null; noeuds.push({ genre: 'valeur', nom, v }); i = v.fin; continue }
    if (pas(/print\(([^()\n]*)\)/y)) { const L = m[1].split(',').map(x => x.trim()); if (!L.every(x => noeuds.some(n => n.nom === x) || /^("[^"$]*"|-?\d+(\.\d+)?)$/.test(x))) return null; noeuds.push({ genre: 'print', args: L }); continue }
    return null
  }
  return noeuds.some(n => n.genre === 'valeur') ? { enums, noeuds } : null
}
const defaut = t => /^(Int|Float|U?Int\d+|Float\d+)$/.test(t) ? (/Float/.test(t) ? '1.0' : '1') : t === 'Bool' ? 'true' : t === 'String' ? '"…"' : null
/** Dessine le programme dans boite. ecrit(texte) recoit le nouveau code ; survole(cas) dit le cas que l'on regarde dans la liste. */
export function dessine(boite, texte, { ecrit, survole = () => {}, dit = {} }) {
  const p = lis(texte); boite.replaceChildren(); if (!p) { const q = document.createElement('p'); q.textContent = dit.noNodes ?? ''; boite.append(q); return false }
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); svg.setAttribute('aria-hidden', 'true'); const gauche = document.createElement('div'), droite = document.createElement('div'); boite.append(svg, gauche, droite)
  const change = (a, z, t) => ecrit(texte.slice(0, a) + t + texte.slice(z)), prises = new Map(), fils = []
  const reglage = (v, dans) => {
    if (v.sorte === 'cas') {
      const b = document.createElement('button'); b.type = 'button'; b.className = 'choice'; b.textContent = v.cas; b.setAttribute('aria-label', `${v.type}: ${v.cas}`); dans.append(b); const cas = p.enums.get(v.type)
      b.onclick = () => menu(b.getBoundingClientRect(), cas.map(c => c.nom), v.cas, { titre: v.type, survole, choisir: nom => { const T = cas.find(c => c.nom === nom).types, garde = T.map((t, i) => v.dedans[i] && defaut(t) !== null && { nombre: /\d|Int|Float/, texte: /String/, ouinon: /Bool/ }[v.dedans[i].sorte]?.test(t) ? v.dedans[i].texte : defaut(t)); if (garde.includes(null)) return; change(v.debut, v.fin, `${v.type}.${nom}${T.length ? `(${garde.join(', ')})` : ''}`) } })
      for (const d of v.dedans) reglage(d, dans)
    } else if (v.sorte === 'ouinon') { const b = document.createElement('button'); b.type = 'button'; b.className = 'choice'; b.textContent = v.texte; b.onclick = () => change(v.debut, v.fin, v.texte === 'true' ? 'false' : 'true'); dans.append(b) }
    else { const c = document.createElement('input'), t = v.sorte === 'texte'; c.type = t ? 'text' : 'number'; if (/\./.test(v.texte)) c.step = 'any'; c.value = t ? v.texte.slice(1, -1) : v.texte; c.setAttribute('aria-label', v.sorte === 'texte' ? 'String' : 'Number'); c.onchange = () => { const x = t ? '"' + c.value.replace(/["\\$]/g, '') + '"' : c.value === '' ? v.texte : /\./.test(v.texte) && !/\./.test(c.value) ? c.value + '.0' : c.value; change(v.debut, v.fin, x) }; dans.append(c) }
  }
  for (const n of p.noeuds) {
    const e = document.createElement('div'), b = document.createElement('b'), corps = document.createElement('div'); e.className = 'node ' + (n.genre === 'print' ? 'node-print' : 'node-value'); b.textContent = n.genre === 'print' ? 'print' : n.nom; e.append(b, corps)
    if (n.genre === 'valeur') { reglage(n.v, corps); const s = document.createElement('i'); s.className = 'pin out'; e.append(s); prises.set(n.nom, s); gauche.append(e) }
    else { n.args.forEach(a => { const l = document.createElement('span'); l.textContent = a; corps.append(l); if (prises.has(a)) { const q = document.createElement('i'); q.className = 'pin in'; l.prepend(q); fils.push([prises.get(a), q]) } }); droite.append(e) }
  }
  const trace = () => { const R = boite.getBoundingClientRect(), milieu = x => { const r = x.getBoundingClientRect(); return [r.left - R.left + r.width / 2 + boite.scrollLeft, r.top - R.top + r.height / 2] }; svg.replaceChildren(...fils.map(([a, z]) => { const [x, y] = milieu(a), [u, w] = milieu(z), d = Math.max(18, Math.abs(u - x) / 2), f = document.createElementNS('http://www.w3.org/2000/svg', 'path'); f.setAttribute('d', `M${x},${y}C${x + d},${y} ${u - d},${w} ${u},${w}`); return f })) }
  trace(); new ResizeObserver(trace).observe(boite); return true
}
