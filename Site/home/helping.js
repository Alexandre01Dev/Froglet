// Helping Froglet: the reader writes a word of another language, and the page's own compiler says whether frog knows it. The sentences
// are in the page, as attributes of the answer.
import { volet } from './code.js'
import { repare, charge } from './compiler.js'
import { lily } from './lily.js'
import { icons } from './icons.js'

export function helping() {
  const box = document.getElementById('contribuer'), said = box.querySelector('[data-said]'), text = said.querySelector('p'), link = said.querySelector('a'), words = [...box.querySelectorAll('[data-line]')], place = box.querySelector('.volet'), start = place.textContent.trim(); let turn = 0, timer = 0
  const say = (kind, code = '') => { text.textContent = said.dataset[kind]; if (code) { const it = document.createElement('code'); it.textContent = code; text.append(' ', it) } said.classList.toggle('sait', kind !== 'misses'); link.hidden = kind !== 'misses' }
  const chosen = program => { for (const word of words) word.setAttribute('aria-pressed', word.dataset.line === program) }
  const ask = program => {
    const mine = ++turn; chosen(program); clearTimeout(timer); if (program === start) return say('misses')
    timer = setTimeout(async () => { const r = await repare(program).catch(() => null); if (!r || r.annule || mine !== turn) return; r.ok ? r.faits.length ? say('knows', r.texte.trim()) : say('fine') : say('misses') }, 200)
  }
  icons(words, word => word.dataset.de)
  lily(box.querySelector('.lily-elle'), box)
  const sheet = volet(place, start, { change: t => ask(t.trim()) }); chosen(start)
  for (const word of words) { word.onclick = () => { sheet.mets(word.dataset.line); ask(word.dataset.line) }; word.addEventListener('pointerenter', () => charge().catch(() => {}), { once: true }) }
}
