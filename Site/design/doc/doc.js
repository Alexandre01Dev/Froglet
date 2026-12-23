import { ech, volet } from '../accueil/code.js?v=46'
import { danse, NOMS } from '../accueil/danse.js?v=46'
import { menu } from '../accueil/menu.js?v=46'
import { STADES } from '../accueil/etapes.js?v=46'
import { charge, compile, lance_, execute } from '../accueil/vrai.js?v=46'
import { eleve } from './eleve.js?v=46'
const $ = i => document.getElementById(i), calme = matchMedia('(prefers-reduced-motion: reduce)').matches
// ---------- le parcours : on grandit d'une partie a l'autre
const PARTIES = [
  ['Premiers mots', ['Bonjour', 'Un jeu de devinettes', 'Les valeurs', 'Les fonctions', 'Choisir et répéter']], ['La forme des données', ['Des fiches', 'Des blocs de mémoire', 'Les classes', 'Une valeur parmi plusieurs cas', 'Quand il n’y a rien']], ['Plusieurs choses à la fois', ['Listes et dictionnaires', 'De petites fonctions', 'Parcourir']], ['Partager et changer', ['Partagé ou copié', 'Modifier sur place', 'Copier, protéger']],
  ['Quand ça tourne mal', ['Les erreurs', 'Les tests']], ['De plus gros programmes', ['Modules et projets', 'Des types à remplir', 'frog et frogpkg']], ['En même temps', ['Attendre sans bloquer', 'Travailler en parallèle']], ['Hors de la mare', ['Le web', 'Appeler du C', 'Ce qu’un programme a le droit de faire', 'Le projet final']],
]
{ const r = $('parcours'); r.innerHTML = '<h3>Du têtard à la grenouille</h3>'; let n = 0; PARTIES.forEach(([nom, L], i) => {
  const d = document.createElement('div'), b = document.createElement('button'), ol = document.createElement('ol'); d.className = 'partie' + (i < 1 ? ' faite' : i === 1 ? ' la' : ''); b.type = 'button'; b.textContent = nom; b.setAttribute('aria-expanded', i === 1); ol.hidden = i !== 1
  for (const c of L) { n++; const li = document.createElement('li'); li.innerHTML = `<a href="#"${n === 9 ? ' aria-current="page"' : n < 9 ? ' class="vu"' : ''}>${ech(c)}</a>`; ol.append(li) } b.onclick = () => { ol.hidden = !ol.hidden; b.setAttribute('aria-expanded', !ol.hidden) }; d.append(b, ol); r.append(d)
  if (i === 1) { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('class', 'age'); s.setAttribute('viewBox', '-110 40 230 150'); s.setAttribute('aria-hidden', 'true'); d.prepend(s); const f = STADES[1](s); s.firstElementChild?.tagName === 'path' && s.firstElementChild.setAttribute('opacity', 0); let t = 1; f(t); if (!calme) { const b2 = () => { t += .016; f(t); s.firstElementChild.setAttribute('opacity', 0); requestAnimationFrame(b2) }; requestAnimationFrame(b2) } }
}) }
// ---------- un exemple : on le change, il se recompile, il se relance
const plage = (code, debut, long) => { const w = document.createTreeWalker(code, 4); let n, k = 0, r = document.createRange(), a = false; while ((n = w.nextNode())) { const f = k + n.data.length; if (!a && debut < f + (debut === f ? 0 : 0) && debut >= k) { r.setStart(n, debut - k); a = true } if (a && debut + long <= f) { r.setEnd(n, debut + long - k); return r } k = f } return null }
function exemple(id, { code, sortie = '', noeuds, apres, garde = true }) {
  const c = $(id).querySelector('.cadre'); c.classList.add('ribbit'); c.innerHTML = `<div class="onglets"><span class="puce">main.flet</span>${noeuds ? '<span class="deux-vues" role="group" aria-label="Voir en"><button type="button" aria-pressed="true">Code</button><button type="button" aria-pressed="false">Nœuds</button></span>' : ''}<span class="outils-ex"><button type="button" class="repare" hidden>Réparer</button><button type="button" class="remets" hidden>Remettre</button><button type="button" class="ribbit-ex">Ouvrir dans Ribbit</button></span></div><div class="volet" data-langue="froglet" data-modifiable></div>${noeuds ? '<div class="vue-noeuds" hidden></div>' : ''}<p class="avis" hidden></p><pre class="sortie" aria-live="polite"></pre>`
  const q = s => c.querySelector(s), boite = document.createElement('div'); boite.className = 'atelier'; document.body.append(boite); let tour = 0, court = null, lignes = [], pb = null
  const v = volet(q('.volet'), code, { change: t => { q('.remets').hidden = t === code; efface(); clearTimeout(v?.m); v.m = setTimeout(() => joue(t), 180) } }), efface = () => { for (const e of c.querySelectorAll('.souligne')) e.remove() }
  function montre(L) { efface(); pb = L[0]; q('.avis').hidden = !L.length; q('.repare').hidden = !pb || typeof pb.write !== 'string'; if (!pb) return; q('.avis').innerHTML = `<b>Ligne ${pb.line}</b> ${ech(pb.message)}`; const T = v.texte.split('\n'), cadre = q('.volet .defile > div'), R = cadre.getBoundingClientRect(); for (const p of L.slice(0, 4)) { const deb = T.slice(0, p.line - 1).reduce((a, l) => a + l.length + 1, 0) + p.column - 1, reste = T[p.line - 1].length - p.column + 1, r = plage(q('.volet code'), deb, Math.max(1, Math.min(p.length || 1, reste))); if (!r) continue; for (const k of r.getClientRects()) { const e = document.createElement('i'); e.className = 'souligne'; e.style.cssText = `left:${k.left - R.left}px;top:${k.bottom - R.top - 3}px;width:${Math.max(8, k.width)}px`; cadre.append(e) } } }
  async function joue(t = v.texte) {
    const moi = ++tour; court?.stop?.(); let r; try { r = await compile({ 'main.flet': t }, 'main.flet') } catch { return } if (r.cancelled) { if (moi === tour) setTimeout(() => moi === tour && joue(t), 80 + Math.random() * 120); return } if (moi !== tour) return
    const fautes = r.problems.filter(p => p.severity !== 'warning'); montre(fautes); q('.sortie').hidden = !r.ok; if (!r.ok) { apres?.(null, t, fautes); return } lignes = []; q('.sortie').textContent = ''; const x = court = lance_(r.module, boite, { onPrint: l => { if (moi !== tour || lignes.length > 80) return; lignes.push(l); q('.sortie').textContent = lignes.join('\n') }, onProblem: p => moi === tour && montre([p]) }); if (!x.ok) montre(x.problems); await new Promise(z => setTimeout(z, 30)); if (moi === tour) apres?.(lignes, t, [])
  }
  q('.sortie').textContent = sortie; q('.sortie').hidden = !sortie; q('.remets').onclick = () => { v.mets(code); q('.remets').hidden = true; joue(code) }
  q('.repare').onclick = () => { const L = v.texte.split('\n'), m = L[pb.line - 1].match(/^\s*/)[0]; L[pb.line - 1] = /\n/.test(pb.write) ? pb.write : m + pb.write.trim(); v.mets(L.join('\n')); q('.remets').hidden = false; joue() }
  q('.ribbit-ex').onclick = async () => { const m = await import('../ribbit/ribbit-ide.js'); m.ouvre({ files: { 'main.flet': v.texte }, actif: 'main.flet', depuis: c, compile, onFerme(f) { if (f['main.flet'] !== undefined && f['main.flet'] !== v.texte) { v.mets(f['main.flet']); q('.remets').hidden = false; joue() } } }) }
  c.addEventListener('pointerenter', () => charge().catch(() => {}), { once: true })
  if (noeuds) { const [bc, bn] = c.querySelectorAll('.deux-vues button'), vue = n => { bc.setAttribute('aria-pressed', !n); bn.setAttribute('aria-pressed', n); q('.volet').hidden = n; q('.vue-noeuds').hidden = !n; if (n) noeuds(q('.vue-noeuds'), v.texte, t => { v.mets(t); q('.remets').hidden = t === code; noeuds(q('.vue-noeuds'), t, () => {}); vue(true); joue(t) }) }; bc.onclick = () => vue(false); bn.onclick = () => vue(true) }
  const ex = { v, joue, montre }; if (!garde) new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); joue() } }, { rootMargin: '200px' }).observe(c); return ex
}
// ---------- 1. la danse : le pas imprime est danse
const p = $('piste'), larg = () => Math.round(p.clientWidth / (p.clientHeight / 900)), piste = danse(p, { largeur: larg() }); piste.fige(.9); piste.demarre(); addEventListener('resize', () => piste.cadre(larg())); let pas = 0
const danseAvec = async L => { const moi = ++pas; piste.stop(); for (const l of (L || []).slice(0, 30)) { if (moi !== pas) return; if (NOMS.includes(l.trim())) await piste.fait('dance', l.trim()) } }
function deuxNoeuds(z, t, ecrit) {                                              // les noeuds de ce petit programme : la valeur choisie, puis print
  const cas = (t.match(/enum Move \{([^}]*)\}/)?.[1] || '').split(/[,;\n]/).map(s => s.trim().replace(/\(.*/, '')).filter(Boolean), m = t.match(/const next = Move\.(\w+)/); if (!cas.length || !m) { z.innerHTML = '<p style="color:#9D9DA3;margin:0">Revenez au programme de départ pour le voir en nœuds.</p>'; return }
  z.innerHTML = `<svg aria-hidden="true"><path/></svg><div class="noeud n-entree"><b>next</b><label><button type="button" class="choix" style="width:100%;text-align:left">${m[1]}</button></label><i class="broche-s"></i></div><div class="noeud n-pas"><i class="broche-e"></i><b>print</b><label style="font-weight:700">next</label></div>`; const lab = z.querySelector('.n-pas label'); lab.innerHTML = 'next'
  const trace = () => { const R = z.getBoundingClientRect(), a = z.querySelector('.broche-s').getBoundingClientRect(), b = z.querySelector('.broche-e').getBoundingClientRect(), x = a.left - R.left + 8, y = a.top - R.top + 8, u = b.left - R.left + 8, w = b.top - R.top + 8; z.querySelector('path').setAttribute('d', `M${x},${y}C${x + 24},${y} ${u - 24},${w} ${u},${w}`) }; requestAnimationFrame(trace)
  const b = z.querySelector('.choix'); b.onclick = () => menu(b.getBoundingClientRect(), cas, m[1], { titre: 'Move', choisir: o => ecrit(t.replace(/(const next = Move\.)\w+/, '$1' + o)), survole: o => { pas++; piste.stop(); if (NOMS.includes(o)) piste.fait('dance', o) } })
}
exemple('ex-danse', { code: `enum Move { Jump, Spin, Split, Wave, Moonwalk, Robot }

const next = Move.Spin;
print(next);`, sortie: 'Spin', noeuds: deuxNoeuds, apres: danseAvec })
// ---------- 2. un cas qui porte une valeur
exemple('ex-pluie', { code: `enum Weather { Sun, Rain(Int), Storm }

const today = Weather.Rain(12);
print(today);
print(today == Weather.Rain(12), today == Weather.Sun);`, sortie: 'Rain(12)\ntrue false' })
// ---------- 3. un match incomplet, expres
exemple('ex-oubli', { garde: false, code: `enum Weather { Sun, Rain(Int), Storm }

fun plan(weather: Weather): String {
    return match (weather) {
        .Sun => "a nap on a lily pad",
        .Rain(mm) => "\${mm} mm, a good bath",
    };
}

print(plan(Weather.Rain(12)));` })
// ---------- 4. l'exercice
const e = eleve($('eleve')), dit = (t, bien) => { $('verdictEx').textContent = t; $('verdictEx').classList.toggle('bien', !!bien) }; let gagne = false
exemple('ex-vous', { code: `enum Weather { Sun, Rain(Int), Storm }

fun plan(weather: Weather): String {
    return match (weather) {
        .Sun => "a nap on a lily pad",
        .Rain(mm) => "\${mm} mm, a good bath",
        .Storm => "under a leaf",
    };
}

print(plan(Weather.Rain(12)));`, sortie: '12 mm, a good bath', async apres(L, t, fautes) {
  const liste = /enum Weather \{[^}]*\bSnow\b/.test(t); if (!L) { gagne = false; e.est('pense'); dit(liste ? 'La liste a son nouveau cas. Il reste sa ligne dans le match.' : 'Regardez la ligne soulignée.'); return } if (!liste) { gagne = false; e.est('attend'); dit('Commencez par la liste : ajoutez Snow après Storm.'); return }
  const r = await execute({ 'main.flet': t + '\nprint(plan(Weather.Snow));' }, 'main.flet').catch(() => null); if (!r || r.annule) return; const s = r.lignes?.at(-1); if (s === 'stay in bed') { if (!gagne) { gagne = true; e.est('juste') } dit('C’est ça ! Moss peut se rendormir.', true) } else { gagne = false; e.est('faux'); dit(s ? `Presque : pour Snow, le programme répond « ${s} ».` : 'Presque : Snow n’a pas encore de réponse.') }
} })
// ---------- ou l'on en est dans la page
const L = [...document.querySelectorAll('.ici a')], H = L.map(a => $(a.hash.slice(1))), suit = () => { let k = 0; H.forEach((h, i) => { if (h.getBoundingClientRect().top < 160) k = i }); L.forEach((a, i) => a.classList.toggle('lue', i === k)) }; addEventListener('scroll', suit, { passive: true }); suit()
