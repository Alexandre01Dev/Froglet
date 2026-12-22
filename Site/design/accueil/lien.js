// Le trait du L : il part d'un mot d'un code, fait sa boucle, et arrive en fleche sur un mot de l'autre.
const NS = 'http://www.w3.org/2000/svg'
export function mot(code, texte, rang = 0) {                                     // le rectangle d'un mot dans un code
  const w = document.createTreeWalker(code, 4), T = []; let n, s = ''; while ((n = w.nextNode())) { T.push([s.length, n]); s += n.data } let i = -1; for (let k = 0; k <= rang; k++) { i = s.indexOf(texte, i + 1); if (i < 0) return null }
  const ou = p => { const [d, m] = [...T].reverse().find(([d]) => d <= p); return [m, p - d] }, r = document.createRange(), [a, ai] = ou(i), [b, bi] = ou(i + texte.length - 1); r.setStart(a, ai); r.setEnd(b, bi + 1); return r.getBoundingClientRect()
}
export function lien(boite) {
  const svg = document.createElementNS(NS, 'svg'), t = document.createElementNS(NS, 'path'), f = document.createElementNS(NS, 'path'); svg.classList.add('fil-l'); svg.setAttribute('aria-hidden', 'true'); t.setAttribute('class', 'trait'); f.setAttribute('class', 'fleche'); svg.append(t, f); boite.append(svg)
  return {
    trace(a, b, anime = true) {
      const r = boite.getBoundingClientRect(); svg.setAttribute('viewBox', `0 0 ${r.width} ${r.height}`); if (!a || !b) { svg.style.opacity = 0; return } svg.style.opacity = 1; const X = v => v - r.left, Y = v => v - r.top; let d, x, y, ang
      const [ga, dr] = [...boite.children].filter(e => e !== svg).map(e => e.getBoundingClientRect())
      if (dr.left > ga.right + 40) { const x1 = X(ga.right) + 3, y1 = Y(a.top + a.height / 2); x = X(dr.left) - 7; y = Y(b.top + b.height / 2); const L = x - x1, h = y1 + 46; d = `M${x1},${y1}C${x1 + L * .30},${y1 - 6} ${x1 + L * .62},${y1 + 4} ${x1 + L * .66},${h}C${x1 + L * .69},${h + 34} ${x1 + L * .26},${h + 36} ${x1 + L * .28},${h}C${x1 + L * .30},${h - 32} ${x - L * .30},${y + 6} ${x},${y}`; ang = -.16 }
      else { const x1 = X(ga.left) + 74, y1 = Y(ga.bottom) + 4; x = X(dr.left) + 64; y = Y(dr.top) - 8; const H = y - y1, g = x1 + 92; d = `M${x1},${y1}C${x1 + 4},${y1 + H * .5} ${g},${y1 + H * .1} ${g},${y1 + H * .45}C${g},${y1 + H * .9} ${g - 52},${y1 + H * .72} ${g - 40},${y1 + H * .42}C${g - 26},${y1 + H * .2} ${x - 8},${y - H * .5} ${x},${y}`; ang = Math.PI / 2 }
      t.setAttribute('d', d); t.setAttribute('pathLength', 1); const c = Math.cos, s = Math.sin; f.setAttribute('d', `M${x + 15 * c(ang + 2.55)},${y + 15 * s(ang + 2.55)}L${x},${y}L${x + 17 * c(ang - 2.45)},${y + 17 * s(ang - 2.45)}`); if (anime) { svg.classList.remove('va'); void svg.getBoundingClientRect(); svg.classList.add('va') }
    },
  }
}
