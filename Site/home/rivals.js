// Froglet beside Rust: shell/rivals.fletx draws the three measures, one over the other. Here a tab shows another one: its bars start
// from where the bars before it were, and its numbers count from the ones before. Until the reader chooses, the tabs follow each other.
const EASE = 'cubic-bezier(.22,1,.36,1)', STAY = 6500

/** The number that a text holds, where it stands in it, and how it is written. */
const read = text => { const m = text.match(/\d+(?:[.,]\d+)?/); return { value: +m[0].replace(',', '.'), digits: (m[0].split(/[.,]/)[1] ?? '').length, comma: m[0].includes(','), put: number => text.replace(m[0], () => number) } }
const written = (v, { digits, comma }) => { const t = v.toFixed(digits); return comma ? t.replace('.', ',') : t }

export function rivals(box) {
  const tabs = [...box.querySelectorAll('[data-measure]')], panels = [...box.querySelectorAll('[data-rival]')], still = matchMedia('(prefers-reduced-motion: reduce)'); let at = 0, turn = 0, chosen = false, seen = false, timer = 0
  const parts = panels.map(p => ({ big: p.querySelector('h2 b'), words: [...p.querySelectorAll('.dit p,th,.barres small,.fois small')], bars: [...p.querySelectorAll('.barres i')], times: [...p.querySelectorAll('.fois b')] }))
  const texts = parts.map(p => [p.big, ...p.times].map(e => read(e.textContent)))

  /** Counts from the numbers of another measure to those of this one. */
  function count(k, from, length) {
    const mine = ++turn, places = [parts[k].big, ...parts[k].times], began = performance.now()
    const step = now => { const x = Math.min(1, (now - began) / length), y = 1 - (1 - x) ** 4; places.forEach((e, i) => { const it = texts[k][i]; e.textContent = it.put(written(from[i] + (it.value - from[i]) * y, it)) }); if (x < 1 && mine === turn) requestAnimationFrame(step); else if (mine !== turn) places.forEach((e, i) => { const it = texts[k][i]; e.textContent = it.put(written(it.value, it)) }) }
    requestAnimationFrame(step)
  }
  function show(k, first = false) {
    const old = parts[at], widths = old.bars.map(b => b.getBoundingClientRect().width), before = first ? texts[k].map(() => 1) : texts[at].map(t => t.value); at = k
    tabs.forEach((b, i) => { b.setAttribute('aria-pressed', i === k); b.toggleAttribute('data-next', !chosen && seen && i === k && !still.matches) }); panels.forEach((p, i) => p.toggleAttribute('data-vu', i === k)); if (still.matches) return
    const now = parts[k], hue = e => getComputedStyle(e)
    // The number and the bars take the colour of the measure while they change.
    if (!first && old !== now) { now.big.animate([{ color: hue(old.big).color }, { color: hue(now.big).color }], { duration: 750, easing: 'ease-in-out' }); now.bars.forEach((b, i) => b.animate([{ backgroundColor: hue(old.bars[i]).backgroundColor }, { backgroundColor: hue(b).backgroundColor }], { duration: 750, easing: 'ease-in-out' })) }
    // The first time, the two bars of a row leave together and go at the same pace: the short one is there first.
    now.bars.forEach((b, i) => { const width = b.getBoundingClientRect().width, full = Math.max(...now.bars.map(x => x.getBoundingClientRect().width)); if (first) b.animate([{ width: 0 }, { width: width + 'px' }], { duration: 1500 * width / full, easing: 'linear' }); else b.animate([{ width: widths[i] + 'px' }, { width: width + 'px' }], { duration: 750, easing: EASE }) })
    if (!first) now.words.forEach((e, i) => e.animate([{ opacity: 0, translate: '0 8px' }, { opacity: 1, translate: '0 0' }], { duration: 380, delay: Math.min(i * 18, 260), easing: EASE, fill: 'backwards' }))
    count(k, before, first ? 1500 : 750)
  }
  const later = () => { clearTimeout(timer); if (!chosen && seen && !still.matches) timer = setTimeout(() => { if (box.matches(':hover,:focus-within')) return later(); show((at + 1) % tabs.length); later() }, STAY) }
  tabs.forEach((b, k) => { b.onclick = () => { chosen = true; clearTimeout(timer); if (k !== at) show(k); else b.removeAttribute('data-next') } })
  let began = false; new IntersectionObserver(e => { seen = e.at(-1).isIntersecting; if (seen && !began) { began = true; show(0, true) } later() }, { threshold: .45 }).observe(box)
}
