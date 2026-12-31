// The editor of the page, opened on a program: the same one for the wheel and for the comparison box. A site can be built without it
// (tools/build.mjs --desk): hasRibbit says so, and the page then leads elsewhere.
import { langue, FROGLET, RIBBIT } from './words.js'
const built = document.querySelector('script[data-froglet]')
export const hasRibbit = !built || Boolean(built.dataset.ribbit), hasCompiler = !built || Boolean(built.dataset.froglet)
const editor = () => import(RIBBIT + 'ribbit-ide.js')
/** The real frog, for the terminal of the editor. */
export const frogOf = () => import(FROGLET + 'frog-cli.js')
/** Loads the editor before it is asked for. */
export const warmRibbit = () => { if (hasRibbit) editor().then(m => m.precharge?.()).catch(() => {}) }
// What the program draws is seen whole, and a shape without a colour has the one of the wheel, as on the page.
const ahead = "document.head.append(Object.assign(document.createElement('style'), { textContent: ':root{fill:#138A7A}svg{display:block;max-height:100vh;margin:auto}' }))"
/** Opens it on these files, out of an element of the page. closed(files) is told what they have become. */
export async function openRibbit(files, active, project, from, closed = () => {}) {
  const [m, { maker }] = await Promise.all([editor(), import(RIBBIT + 'maker.js')])
  m.ouvre({ files, actif: active, projet: project, depuis: from, ...maker({ froglet: FROGLET, locale: langue, ahead }), frog: frogOf, onFerme: closed })
}
