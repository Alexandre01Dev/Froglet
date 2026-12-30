// The small drawing of a language, still, in front of its name: the ones of charms.js, at the size of a letter.
import { charm, CHARMS } from './charms.js'
import { TONES } from './languages.js'

// Where each drawing stands in its box of 100 by 84: a small one fills its own.
const BOXES = { java: '14 9 69 75', rust: '8 26 80 56', python: '14 23 78 62', csharp: '12 14 76 70', c: '2 36 94 48', cpp: '10 12 88 64', go: '1 40 97 48', swift: '18 3 64 82', zig: '13 6 74 82', nim: '12 20 87 57', javascript: '13 6 74 78', typescript: '13 7 74 79', kotlin: '14 8 72 76', php: '16 23 75 61', ruby: '-4 14 108 69', lua: '12 -13 89 94', dart: '6 2 93 77' }
const KEYS = { 'c++': 'cpp', 'c#': 'csharp', js: 'javascript' }
/** The drawing of a language, by its key or its name; nothing for a language that has none. */
export function icon(name) {
  const key = KEYS[name.trim().toLowerCase()] ?? name.trim().toLowerCase(); if (!CHARMS[key]) return null
  const it = document.createElement('i'); it.className = 'petit drawn'; it.setAttribute('aria-hidden', 'true'); it.style.setProperty('--tone', TONES[key]); it.innerHTML = charm(key, true).replace('0 0 100 84', BOXES[key]); return it
}
/** Puts them in front of each of these names. */
export function icons(places, name = place => place.textContent) { for (const place of places) { const it = icon(name(place)); if (it) { place.classList.add('avec-petit'); place.prepend(it) } } }
