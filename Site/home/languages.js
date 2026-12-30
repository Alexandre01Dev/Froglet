// The other languages, both ways: a file of theirs, a library of theirs, and the Froglet program they meet. Every step is on the screen, in
// the order one does it: the command, the import, the run. Their file is in a light card, Froglet in the dark window, and a cord goes from the jack of the language to one, then to the other.
import { volet as pane, teinte as ink, ech as safe } from './code.js'
import { phrase } from './words.js'
import { patch } from './patch.js'
import { LANGUAGES, FLET } from './interop.js'
import { charm, wink } from './charms.js'
const $ = id => document.getElementById(id), still = matchMedia('(prefers-reduced-motion: reduce)').matches, OURS = '#86C440'
/** The colour one knows each language by, a little softer: the card and the cords take it. */
export const TONES = { java: '#E8762D', rust: '#B9552F', python: '#3B7DB3', csharp: '#9A54A0', c: '#6F84A6', cpp: '#1E66A8', go: '#14A9CF', swift: '#F0623F', zig: '#F2A32B', nim: '#EACB2C', javascript: '#F2D73A', typescript: '#3178C6', kotlin: '#7F52FF', php: '#7B80BC', ruby: '#CC413A', lua: '#40429A', dart: '#12A59B' }
const light = c => { const [r, g, b] = [1, 3, 5].map(i => { const v = parseInt(c.slice(i, i + 2), 16) / 255; return v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4 }); return .2126 * r + .7152 * g + .0722 * b }

/** The program, with a note above each line that brings something in: what it is, and where it comes from. */
const noted = (text, note) => text.split('\n').flatMap((line, i) => { const n = note(line, i); return n ? [line.match(/^\s*/)[0] + n, line] : [line] }).join('\n')
const whatComesIn = (L, e) => line => line.startsWith('using interop.') ? '// ' + phrase(line.includes('.c;') && L.key !== 'c' ? 'noteThroughC' : 'noteUses', { name: L.name })
  : /^import \w+\.\{/.test(line) ? '// ' + phrase(e.make ? 'noteMade' : 'noteFile') : /^import \w+ "/.test(line) ? '// ' + phrase(e.add ? 'noteLibrary' : 'noteSystem') : ''
const whereOurs = e => e.importLine ?? e.code.split('\n').findIndex(l => l.includes('tongue::'))
const commands = list => list.filter(Boolean).map(c => `<i>$ ${safe(c)}</i>`).join('\n')
const fill = (box, html) => { box.hidden = !html; box.innerHTML = html }
const lit = (html, word) => { const f = `<span class="fn">${word}</span>`; return html.includes(f) ? html.replace(f, `<span class="fn relie">${word}</span>`) : html.replace(word + '(', `<span class="relie">${word}</span>(`) }
const green = html => html.replace(/<span class="co">(?=(?:\/\/|#|--) )/g, '<span class="co note">')

export function languages(query) {
  const names = $('langages'), card = $('carte'), frame = $('fenetre'); let at = Math.max(0, +query.get('langage') || 0), way = query.get('sens') === 'out' ? 'out' : 'in', wrong = false
  const measure = now => cords.measure(card, frame, $('etranger').querySelector('.relie'), $('importe').querySelector('.relie'), now)
  const mark = () => [...names.children].forEach((b, i) => { b.setAttribute('aria-selected', i === at); b.tabIndex = i === at ? 0 : -1 })
  /** The new colour comes in by the cord and brings the new file with it: the card is redrawn, and uncovered from the end of the cord. */
  function flood(redraw) {
    if (still || !card.checkVisibility?.()) return redraw(); for (const o of card.parentNode.querySelectorAll('.before')) o.remove()
    const old = card.cloneNode(true), h = card.offsetHeight, x = `${card.offsetWidth > 440 ? 62 : 22}%`; old.classList.add('before'); old.classList.remove('arrived'); old.setAttribute('aria-hidden', 'true'); for (const e of [old, ...old.querySelectorAll('[id]')]) e.removeAttribute('id'); card.after(old); old.style.left = card.offsetLeft + 'px'; old.style.top = card.offsetTop + 'px'; redraw(); measure()
    const to = card.offsetHeight, how = { duration: 520, easing: 'cubic-bezier(.35,.05,.25,1)' }; old.style.width = card.offsetWidth + 'px'; old.animate([{ height: h + 'px' }, { height: to + 'px' }], { ...how, fill: 'forwards' }); card.animate([{ clipPath: `circle(0px at ${x} 0px)` }, { clipPath: `circle(${Math.ceil(Math.hypot(card.offsetWidth * .8, to)) + 20}px at ${x} 0px)` }], how).onfinish = () => old.remove(); setTimeout(() => old.remove(), 900)
  }
  /** The small thing of the language stands on the window: the old one ducks behind it, the new one comes up with the colour, on the side where no cord hangs. */
  let seen = false; const stage = $('fenetres'), asleep = () => { for (const s of stage.querySelectorAll('.charm svg')) seen ? s.unpauseAnimations() : s.pauseAnimations() }
  function perch(wait = 130) {
    const key = LANGUAGES[at].key, w = card.offsetWidth, jack = names.children[at].getBoundingClientRect(), right = w <= 440 || jack.x + jack.width / 2 - card.getBoundingClientRect().x < w * .62
    for (const o of stage.querySelectorAll('.charm:not(.gone)')) { o.classList.add('gone'); if (still) o.remove(); else { o.firstChild.animate([{ translate: '0 0' }, { translate: '0 112%' }], { duration: 190, easing: 'cubic-bezier(.5,0,.9,.5)', fill: 'forwards' }); setTimeout(() => o.remove(), 200) } }
    const box = document.createElement('div'); box.className = 'charm drawn' + (right ? ' right' : ''); box.style.setProperty('--tone', TONES[key]); box.innerHTML = `${charm(key, still)}<code>${safe(wink(key))}</code>`; stage.prepend(box); place(box); if (still) return
    const s = box.firstChild; s.pauseAnimations(); s.animate([{ translate: '0 112%', easing: 'cubic-bezier(.2,.7,.3,1)' }, { translate: '0 -9%', offset: .6, easing: 'ease-in-out' }, { translate: '0 2%', offset: .82 }, { translate: '0 0' }], { duration: 480, delay: wait, fill: 'backwards' }); setTimeout(asleep, wait + 290)
    box.onclick = () => { box.classList.add('told'); setTimeout(() => box.classList.remove('told'), 2600); s.animate([{ translate: '0 0', scale: '1' }, { translate: '0 0', scale: '1.08 .86', offset: .2 }, { translate: '0 -24%', scale: '.95 1.07', offset: .5 }, { translate: '0 0', scale: '1.06 .92', offset: .8 }, { translate: '0 0', scale: '1' }], { duration: 520, easing: 'ease-in-out' }) }
  }
  const place = b => { b.style.left = card.offsetLeft + (b.classList.contains('right') ? card.offsetWidth - b.offsetWidth - 14 : 14) + 'px'; b.style.top = card.offsetTop + 'px'; b.classList.toggle('mute', way === 'out' && innerWidth > 900 && b.classList.contains('right') && innerWidth - card.getBoundingClientRect().right < 130) }
  new IntersectionObserver(e => { seen = e.at(-1).isIntersecting; asleep() }).observe(stage)
  const again = (e, c) => { e.classList.remove(c); void e.offsetWidth; e.classList.add(c) }, lightUp = () => again(way === 'in' ? frame : card, 'arrived')

  function theirs() {                                                             // the light card: their file, or their program
    const L = LANGUAGES[at], e = L[way], comesIn = way === 'in', tone = TONES[L.key]
    for (const e of [card, $('fils-langues')]) e.style.setProperty('--tone', tone); card.style.setProperty('--on', light(tone) > .3 ? '#10271F' : '#fff')
    $('nomEtranger').textContent = e.file; $('noteEtranger').textContent = e.soon ? phrase('soon') : comesIn ? phrase(e.header ? 'withHeader' : 'theirFile', { name: e.header }) : ''
    fill($('avant'), !comesIn && e.link ? `<b>${safe(e.link.file)}</b> ${safe(e.link.line)}` : '')
    pane($('etranger'), comesIn ? e.code : noted(e.code, (l, i) => i === whereOurs(e) ? `${e.note} ${phrase('noteOurs', { name: L.name })}` : ''), { langue: L.ink, apres: h => green(lit(h, e.word)) })
    fill($('apres'), comesIn ? commands([e.make]) : commands(e.run) + '\n' + safe(e.prints))
  }
  function froglet() {                                                            // the dark window: the program that imports it, or the file made into a library
    const L = LANGUAGES[at], e = L[way], comesIn = way === 'in', isWrong = comesIn && wrong, main = comesIn ? noted(e.main, whatComesIn(L, e)) : FLET, text = isWrong ? main.replace(`${e.word}(${e.number})`, `${e.word}("${e.number}")`) : main
    $('nomPropre').textContent = comesIn ? 'main.flet' : 'tongue.flet'; fill($('ajoute'), comesIn ? commands([e.add]) : '')
    pane($('importe'), text, { langue: 'froglet', apres: h => comesIn ? green(isWrong ? h.replace(`<span class="st">"${e.number}"</span>`, `<span class="st fautif">"${e.number}"</span>`) : h).replace(`{</span>${e.word}<`, `{</span><span class="relie">${e.word}</span><`) : lit(h, 'reach') })
    fill($('fiche'), comesIn && !e.soon ? `<b>${ink(e.signature, 'froglet')}</b><span>${safe(e.doc)}</span>` : '')
    const fault = () => phrase('line', { line: text.split('\n').findIndex(l => l.includes(`"${e.number}"`)) + 1, message: "Argument for parameter 'body' expects 'Float', but received 'String'." })
    $('sortie').innerHTML = e.soon ? `<span class="attente">${safe(phrase('soonIn'))}</span>` : comesIn ? commands([e.run]) + '\n' + safe(isWrong ? fault() : e.prints) : commands([e.build]); $('sortie').classList.toggle('rouge', isWrong)
    $('trompe').hidden = !comesIn || !!e.soon; $('trompe').textContent = phrase(wrong ? 'putBack' : 'wrong')
  }
  const colours = () => { const t = TONES[LANGUAGES[at].key]; return [t, way === 'out' ? OURS : t] }     // what comes out of Froglet is green
  function pick(i) {                                                              // the plug goes into its jack, then the signal goes through the cords
    at = i; wrong = false; mark()
    cords.go(i, ...colours(), () => { flood(theirs); perch(); if (way === 'out') froglet(); measure() }, () => { if (way === 'in') froglet(); measure(); lightUp() })
  }
  /** The windows change places: one always reads from the left to the right, from what is brought to what brings it in. */
  function swap(was) {
    const id = ++swaps, how = { duration: 640, easing: 'cubic-bezier(.55,0,.2,1)' }, t = performance.now(); cords.unplug()
    for (const [e, i] of [[card, 0], [stage.querySelector('.before'), 0], [frame, 1]]) e?.animate([{ translate: `${was[i][0] - e.offsetLeft}px ${was[i][1] - e.offsetTop}px`, scale: 1 }, { scale: i ? .96 : 1.02, offset: .5 }, { translate: '0 0', scale: 1 }], how)
    const follow = () => { if (id !== swaps) return; measure(); if (performance.now() - t < 660) requestAnimationFrame(follow); else { cords.plugIn(); setTimeout(() => id === swaps && cords.go(at, ...colours(), () => {}, lightUp), 320) } }; follow()
  }
  let swaps = 0
  function turn(w, first) {
    const other = !first && w !== way, was = [card, frame].map(e => [e.offsetLeft, e.offsetTop]); way = w; wrong = false; names.dataset.way = stage.dataset.way = w; for (const b of document.querySelectorAll('[data-sens]')) b.setAttribute('aria-pressed', b.dataset.sens === w); [...names.children].forEach((b, i) => { b.hidden = !LANGUAGES[i][w] })
    if (!LANGUAGES[at]?.[w]) at = LANGUAGES.findIndex(L => L[w]); mark(); cords.reverse(w === 'out'); if (first) theirs(); else flood(theirs); perch(other ? 620 : 130); froglet(); if (first) cords.dye(...colours()); measure(first); if (other && !still) swap(was)
  }

  LANGUAGES.forEach((L, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.innerHTML = `<span>${safe(L.name)}${L.in?.soon ? `<small>${safe(phrase('soon'))}</small>` : ''}</span><i></i>`; b.style.setProperty('--tone', TONES[L.key]); b.onclick = () => pick(i); names.append(b) })
  const cords = patch($('fils-langues'), names, pick)
  names.onkeydown = e => { const d = { ArrowRight: 1, ArrowLeft: -1 }[e.key]; if (!d) return; e.preventDefault(); const V = [...names.children].filter(b => !b.hidden), b = V[(V.indexOf(names.children[at]) + d + V.length) % V.length]; b.focus(); b.click() }
  for (const b of document.querySelectorAll('[data-sens]')) b.onclick = () => turn(b.dataset.sens)
  $('trompe').onclick = () => { wrong = !wrong; froglet(); measure() }
  turn(way, true); addEventListener('resize', () => { measure(true); for (const b of stage.querySelectorAll('.charm')) place(b) }); document.fonts.ready.then(() => measure(true)); new ResizeObserver(() => measure()).observe(names)
  new IntersectionObserver((e, o) => { if (e[0].isIntersecting) { o.disconnect(); setTimeout(() => cords.go(at, ...colours(), () => {}, lightUp), 300) } }, { threshold: .5 }).observe(card)
  return { tire: cords.tire, pick, turn }
}
