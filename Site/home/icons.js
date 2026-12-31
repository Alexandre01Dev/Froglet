// The small drawing of a language, still, in front of its name: the ones of charms.js, at the size of a letter.
import { charm, CHARMS } from './charms.js'
import { TONES } from './languages.js'

// The frame of each still drawing, in its box of 100 by 84: all that it draws, its strokes too, and nothing around. Measured on the pixels:
// a drawing that changes in charms.js has its frame measured again, or an edge is cut.
const BOXES = { java: '13 6 74 79', rust: '3 28 94 58', python: '13 22 84 63', csharp: '11 11 78 74', c: '1 35 97 50', cpp: '9 11 92 74', go: '0 39 100 45', swift: '19 4 62 81', zig: '12 5 76 79', nim: '4 18 96 67', javascript: '15 6 70 79', typescript: '12 4 76 83', kotlin: '1 7 98 78', php: '10 22 83 63', ruby: '-5 13 110 72', lua: '11 -8 86 91', dart: '4 1 98 81' }
const KEYS = { 'c++': 'cpp', 'c#': 'csharp', js: 'javascript' }
/** The drawing of a language, by its key or its name; nothing for a language that has none. */
export function icon(name) {
  const key = KEYS[name.trim().toLowerCase()] ?? name.trim().toLowerCase(); if (!CHARMS[key]) return null
  const it = document.createElement('i'); it.className = 'petit drawn'; it.setAttribute('aria-hidden', 'true'); it.style.setProperty('--tone', TONES[key]); it.innerHTML = charm(key, true).replace('0 0 100 84', BOXES[key]); return it
}
/** Puts them in front of each of these names. */
export function icons(places, name = place => place.textContent) { for (const place of places) { const it = icon(name(place)); if (it) { place.classList.add('avec-petit'); place.prepend(it) } } }
