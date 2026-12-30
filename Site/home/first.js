// The first program of a reader who is new to programming (shell/first.fletx): a path of five steps. The program of each step can be
// changed, by hand or with the button that does it, and the frog of the page answers: what it prints, or what is wrong and on which line.
import { volet } from './code.js'
import { execute, dis } from './compiler.js'
import { FROGLET } from './words.js'
import { flow } from './flow.js'

/** What frog says of a program, and whether it is content. The step with a test runs the command line itself, for its real answer. */
async function answer(program, tests) {
  if (tests) { const { frog } = await import(FROGLET + 'frog-cli.js'), said = await frog(['test', 'main.flet'], { files: { '/first/main.flet': program }, cwd: '/first' }); return { text: said.out.trim(), good: said.code === 0 } }
  const seen = await execute({ 'main.flet': program }, 'main.flet'); if (seen.annule) return null
  return seen.fautes ? { text: dis(seen.fautes[0]), good: false } : { text: seen.lignes.join('\n'), good: true }
}

export function first(box) {
  const leaves = [...box.querySelectorAll('[data-step]')], lessons = [...box.querySelectorAll('[data-lesson]')]
  const show = at => { box.style.setProperty('--at', at); leaves.forEach((leaf, k) => { leaf.setAttribute('aria-pressed', k === at); leaf.toggleAttribute('data-done', k < at) }); flow(lessons.find(lesson => !lesson.hidden), lessons[at], () => lessons.forEach((lesson, k) => { lesson.hidden = k !== at })) }
  leaves.forEach((leaf, at) => { leaf.onclick = () => show(at) })
  lessons.forEach((lesson, at) => {
    const place = lesson.querySelector('.volet'), start = place.textContent.trim(), prints = lesson.querySelector('[data-prints]'), told = prints.textContent, change = lesson.querySelector('[data-change]'), words = [change.textContent, change.dataset.back], other = start.replace(lesson.dataset.old, () => lesson.dataset.new); let turn = 0, timer = 0
    const say = ({ text, good }) => { prints.textContent = text; prints.parentNode.classList.toggle('refuse', !good) }
    const changed = program => {
      const mine = ++turn; change.textContent = words[+(program !== start)]; clearTimeout(timer); if (program === start) return say({ text: told, good: true })
      timer = setTimeout(async () => { const said = await answer(program, lesson.dataset.lesson === 'test').catch(() => null); if (said && mine === turn) say(said) }, 300)
    }
    const sheet = volet(place, start, { change: changed }); change.onclick = () => { const program = sheet.texte === start ? other : start; sheet.mets(program); changed(program) }
    const next = lesson.querySelector('[data-next]'); if (next) next.onclick = () => { show(at + 1); leaves[at + 1].focus({ preventScroll: true }) }
  })
}
