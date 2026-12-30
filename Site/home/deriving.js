// "derive" in Code that writes code: the reader takes a word away, and its marks, its lines and its answers go with it. The page holds
// the program with every word; tools/written.mjs runs each combination that the reader can make, and checks that the page shows the same.
export const WORDS = ['Json', 'Validate', 'FieldNames']
const OWN = { Json: ['std.json', '@JsonName', 'encodePlayer'], Validate: ['@NotEmpty', '@Range', 'validatePlayer'], FieldNames: ['fieldNamesPlayer'] }

/** The word that a line of the program belongs to, if there is one. */
export const owner = line => WORDS.find(word => OWN[word].some(part => line.includes(part)))
/** The program with these words only. */
export const keep = (program, words) => program.split('\n').filter(line => !owner(line) || words.includes(owner(line))).map(line => line.startsWith('derive ') ? `derive ${words.join(', ')}` : line).join('\n')

export function deriving(piece, ink) {
  const code = piece.querySelector('.ribbit code'), program = code.textContent, its = [...piece.querySelectorAll('.leur .feuille')], answers = piece.querySelector('samp'), said = answers.textContent.split('\n')
  const prints = program.split('\n').filter(line => line.startsWith('print')).map(owner), chips = [...piece.querySelectorAll('[data-word]')], nothing = piece.querySelector('.rien')
  code.innerHTML = program.split('\n').map(line => `<span class="ligne"${owner(line) ? ` data-own="${owner(line)}"` : line.startsWith('derive ') ? ' data-derive' : ''}>${ink(line, 'froglet').replace(/@\w+/g, '<mark class="pair">$&</mark>') || ' '}\n</span>`).join('')
  const line = code.querySelector('[data-derive]'), show = () => {
    const words = chips.filter(chip => chip.getAttribute('aria-pressed') === 'true').map(chip => chip.dataset.word)
    for (const one of code.querySelectorAll('[data-own]')) one.toggleAttribute('data-off', !words.includes(one.dataset.own)); line.toggleAttribute('data-off', !words.length)
    if (words.length) line.innerHTML = `<mark class="pair"><span class="kw">derive</span> ${words.join(', ')}</mark>\n`
    its.forEach((one, at) => { one.toggleAttribute('data-off', !words.includes(WORDS[at])) }); nothing.hidden = words.length > 0
    answers.textContent = said.filter((_, at) => words.includes(prints[at])).join('\n') || ' '
  }
  for (const chip of chips) chip.onclick = () => { chip.setAttribute('aria-pressed', chip.getAttribute('aria-pressed') !== 'true'); show() }
  piece.querySelector('.mots-derive').hidden = false; show()
}

/** The generator that counts: one field more, and what it writes says one more. */
export function counting(piece, ink) {
  const code = [...piece.querySelectorAll('.ribbit code')].at(-1), its = piece.querySelector('.leur code'), answer = piece.querySelector('samp'), more = piece.querySelector('[data-more]')
  const first = [code.textContent, its.textContent, answer.textContent], other = JSON.parse(more.dataset.more), fill = ([program, lines, prints]) => { code.innerHTML = ink(program, 'froglet').split('\n').map(line => line.includes('level') ? line.replace(/^(\s*)(.*)$/, '$1<mark class="pair tout-frais">$2</mark>') : line).join('\n').replace(/<span class="kw">derive<\/span> \w+|derive FieldCount/, '<mark class="pair"><span class="kw">derive</span> FieldCount</mark>'); its.innerHTML = ink(lines, 'froglet').replace(/>(\d+)</, '><mark class="pair tout-frais">$1</mark><'); answer.textContent = prints }
  let added = false; more.onclick = () => { added = !added; more.setAttribute('aria-pressed', added); fill(added ? other : first) }; more.hidden = false; fill(first)
}
