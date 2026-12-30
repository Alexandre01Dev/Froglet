// What Froglet keeps from each language: shell/compare.fletx draws every language, and a click only chooses which one shows. The code
// takes its colours here, and the words that answer each other are marked in both programs.
import { teinte as ink } from './code.js'
import { mark } from './mark.js'
import { first } from './first.js'
import { flow } from './flow.js'
import { icons } from './icons.js'
const INKS = { javascript: 'js', typescript: 'js', csharp: 'cs' }, all = (box, what) => [...box.querySelectorAll(what)]

export function compare(box) {
  for (const pre of all(box, 'pre[data-ink]')) { const code = pre.firstChild; code.innerHTML = ink(code.textContent, INKS[pre.dataset.ink] ?? pre.dataset.ink); for (const words of pre.dataset.marks.split('\n')) mark(code, words, 'pair') }
  for (const code of all(box, '.aussi code')) code.innerHTML = ink(code.textContent, 'froglet')
  icons([...all(box, '[data-from]'), ...all(box, '.leur .nom')])
  const tabs = all(box, '[data-from]'); for (const tab of tabs) tab.onclick = () => { const kept = all(box, '[data-venu]'), next = kept.find(one => one.dataset.venu === tab.dataset.from); for (const one of tabs) one.setAttribute('aria-pressed', one === tab); flow(kept.find(one => !one.hidden), next, () => { for (const one of kept) one.hidden = one !== next }) }
  first(box.querySelector('#debut'))
}
