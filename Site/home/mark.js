// Marks words in a program that is already coloured. The mark is one piece around all of its words: with one piece for each colour, a
// screen that is zoomed in shows a line at every join.
export function mark(code, words, kind, after = 0) {
  const from = words ? code.textContent.indexOf(words, after) : -1; if (from < 0) return
  const to = from + words.length, range = document.createRange(), walk = document.createTreeWalker(code, NodeFilter.SHOW_TEXT); let i = 0, began = false
  for (let n = walk.nextNode(); n; n = walk.nextNode()) { const end = i + n.data.length; if (!began && from < end) { range.setStart(n, from - i); began = true } if (to <= end) { range.setEnd(n, to - i); break } i = end }
  const piece = document.createElement('mark'); piece.className = kind + ' debut fin'; piece.append(range.extractContents()); range.insertNode(piece)
}
