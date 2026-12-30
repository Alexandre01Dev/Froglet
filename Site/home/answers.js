// What the program answers, played in the line of each language: rain for the weather, a jump for the distance, a tongue for the reach.
// The words that it prints stay beside. Drawn on a dark ground, 200 by 56. Lily is the frog of the whole page (puppet.js).
import { pantin, el, TETE as HEAD, MENTON as CHIN, CHARN as HINGE, LANGUE as TONGUE, DEBOUT as STANDS } from './puppet.js'
const LEAF = '#86C440', SUN = '#FFD25A', PUPIL = '#173D2B', CORAL = '#FF6F61', SKY = '#7CCDF2'
const all = (n, draw) => Array.from({ length: n }, (_, i) => draw(i)).join('')
const move = (what, values, times, length, more = '') => `<animate attributeName="${what}" values="${values}" keyTimes="${times}" dur="${length}s" repeatCount="indefinite" ${more}/>`
const turn = (type, values, times, length, more = '') => `<animateTransform attributeName="transform" type="${type}" values="${values}" keyTimes="${times}" dur="${length}s" repeatCount="indefinite" ${more}/>`
const soft = n => `calcMode="spline" keySplines="${Array(n).fill('.4 0 .3 1').join(';')}"`

const DRAWN = {
  // Rain: a cloud, and the rings on the ground.
  python: () => `${all(4, i => `<ellipse cx="${[52, 88, 126, 160][i]}" cy="51" rx="2" ry=".8" fill="none" stroke="${SKY}" stroke-width="1.3">${move('rx', '1;11', '0;1', 1.6, `begin="${-i * .4}s"`)}${move('ry', '.4;2.6', '0;1', 1.6, `begin="${-i * .4}s"`)}${move('opacity', '.9;0', '0;1', 1.6, `begin="${-i * .4}s"`)}</ellipse>`)}
    ${all(14, i => `<path d="M${50 + i * 8.6} 20l-1.600 6" stroke="${SKY}" stroke-width="2" stroke-linecap="round">${turn('translate', '0 0;-7 26', '0;1', .74, `begin="-${((i * .37) % .74).toFixed(2)}s"`)}</path>`)}
    <g transform="translate(0 8)"><g>${turn('translate', '-3 0;3 0;-3 0', '0;.5;1', 7, soft(2))}<path d="M52 18a8 8 0 0 1 1-16h112a8 8 0 0 1 0 16z" fill="#AFC6D6"/><circle cx="84" cy="7" r="11" fill="#DCE9F2"/><circle cx="106" cy="3" r="14" fill="#DCE9F2"/><circle cx="131" cy="7" r="11" fill="#DCE9F2"/><path d="M58 16a6 6 0 0 1 0-11h98a6 6 0 0 1 0 11z" fill="#DCE9F2"/></g></g>`,
  // Lily's tongue, along a ruler of three centimetres, and the fly at the end of it.
  java: () => `<rect x="86" y="47" width="102" height="8" rx="2" fill="#E9C48A"/>${all(16, i => `<path d="M${91 + i * 6.2} 47v${i % 5 ? 2.6 : 5}" stroke="#8A5A22" stroke-width="1.2"/>`)}
    <g transform="translate(-14 -17) scale(.176)"><path d="M${HINGE}L520 150 400 262z" fill="#B8443B" opacity="0">${move('opacity', '0;0;1;1;0;0', '0;.44;.46;.6;.62;1', 2.8)}</path><path d="M440 208H441" stroke="${TONGUE}" stroke-width="34" stroke-linecap="round" fill="none" opacity="0">${move('d', 'M440 208H441;M440 208H441;M440 208Q760 236 1096 212;M440 208H441;M440 208H441', '0;.46;.52;.6;1', 2.8)}${move('opacity', '0;0;1;1;0;0', '0;.45;.46;.6;.61;1', 2.8)}</path>
      <g>${turn('rotate', `0 ${HINGE};0 ${HINGE};20 ${HINGE};20 ${HINGE};0 ${HINGE};0 ${HINGE}`, '0;.44;.48;.58;.64;1', 2.8)}<path d="${CHIN}" fill="${LEAF}"/></g><path d="${HEAD}" fill="${LEAF}"/><circle cx="258" cy="142" r="62" fill="${SUN}"/><g>${turn('translate', '274 128;272 146;274 130;276 150;276 150;274 143', '0;.16;.32;.44;.6;1', 2.8)}<rect x="-27" y="-27" width="54" height="54" rx="8" fill="${PUPIL}"/><circle cx="13" cy="-13" r="8.500" fill="#fff"/></g></g>
    <g>${turn('translate', '182 14;172 9;184 18;179 20;64 20;64 20', '0;.16;.32;.52;.6;1', 2.8)}${move('opacity', '0;1;1;0;0', '0;.06;.59;.6;1', 2.8)}<ellipse cx="-3" cy="-4" rx="4" ry="2.4" fill="#fff" opacity=".8" transform="rotate(-24)"/><ellipse cx="4" cy="-4" rx="4" ry="2.4" fill="#fff" opacity=".8" transform="rotate(24)"/><ellipse rx="4.400" ry="3.4" fill="#C9C9D0"/></g>`,
  // Twenty grams: a strawberry on the kitchen scale.
  c: () => `<path d="M66 34h76l10 20H56z" fill="#3E6FA8"/><rect x="60" y="29" width="88" height="6" rx="3" fill="#7FB2EA"/><circle cx="104" cy="45" r="8.8" fill="#fff"/>${all(5, i => `<path d="M104 38v2.4" stroke="#8FA3B8" stroke-width="1.3" transform="rotate(${-80 + i * 40} 104 45)"/>`)}
    <path d="M104 45V38.500" stroke="${CORAL}" stroke-width="2" stroke-linecap="round">${turn('rotate', '-80 104 45;-80 104 45;70 104 45;18 104 45;52 104 45;40 104 45;40 104 45;-80 104 45', '0;.18;.27;.36;.45;.54;.92;1', 3.4)}</path>
    <g>${turn('translate', '104 -26;104 29;104 25;104 29;104 29;104 -26', '0;.18;.24;.3;.92;1', 3.4)}<path d="M0 0C-11-5-15-14-13-20-8-24 8-24 13-20 15-14 11-5 0 0z" fill="#F2564B"/><path d="M-13-20q5 4 6-1 3 6 7 0 4 6 7 0 1 5 6 1-3-6-9-5l1-4h-9l1 4q-7-1-10 5z" fill="${LEAF}"/><path d="M-6-14v2M0-12v2M6-14v2M-3-7v2M3-7v2" stroke="${SUN}" stroke-width="1.6" stroke-linecap="round"/></g>
    <g opacity="0">${move('opacity', '0;0;1;1;0', '0;.5;.56;.92;1', 3.4)}<rect x="158" y="19" width="40" height="19" rx="9.500" fill="${SUN}"/><text x="178" y="33" text-anchor="middle" font-family="Nunito,sans-serif" font-style="normal" font-weight="900" font-size="13" fill="#10271F">20 g</text></g>`,
  // A game: seven flies left, and the sight that looks for them.
  csharp: () => { const at = i => [34 + i * 22, [18, 38, 14, 34, 20, 40, 24][i]]; return `${all(7, i => `<g transform="translate(${at(i)})"><g><animateMotion path="M0 0q6-7 9 0t-9 5-7-4 7-1z" dur="${(1.7 + i * .17).toFixed(2)}s" begin="-${(i * .4).toFixed(1)}s" repeatCount="indefinite"/><g fill="#fff" opacity=".85">${turn('scale', '1 1;1 .3;1 1', '0;.5;1', .16)}<ellipse cx="-3.400" cy="-3.600" rx="3.800" ry="2.200" transform="rotate(-28)"/><ellipse cx="3.400" cy="-3.600" rx="3.800" ry="2.200" transform="rotate(28)"/></g><ellipse rx="3.800" ry="3" fill="#C58BD0"/></g></g>`)}
    <g fill="none" stroke="${SUN}" stroke-width="2" stroke-linecap="round">${turn('translate', [1, 1, 4, 4, 2, 2, 6, 6, 1].map(i => at(i).join(' ')).join(';'), '0;.17;.25;.42;.5;.67;.75;.92;1', 6, soft(8))}<circle r="10.500"/><path d="M0-14v5M0 14v-5M-14 0h5M14 0h-5"/></g>` },
  // Do, ré, mi: three notes, one after the other.
  typescript: () => `${all(3, i => `<path d="M34 ${22 + i * 13}H182" stroke="#4A4A50" stroke-width="1.600"/>`)}${all(3, i => { const x = 62 + i * 46, y = 48 - i * 11, c = [SKY, SUN, CORAL][i], a = .06 + i * .22; return `<g transform="translate(${x} ${y})"><g>${turn('translate', '0 0;0 0;0 -7;0 0;0 0', `0;${a};${(a + .07).toFixed(2)};${(a + .16).toFixed(2)};1`, 2.4, soft(4))}<path d="M6.500-1V-24" stroke="${c}" stroke-width="2.600" stroke-linecap="round"/><path d="M6.500-24q8 3 6 11" fill="none" stroke="${c}" stroke-width="2.600" stroke-linecap="round"/><ellipse rx="7.500" ry="5.600" fill="${c}" transform="rotate(-18)"/></g><circle r="8" fill="none" stroke="${c}" stroke-width="1.600" opacity="0">${move('r', '8;8;19;19', `0;${a};${(a + .2).toFixed(2)};1`, 2.4)}${move('opacity', '0;0;.8;0;0', `0;${a};${(a + .02).toFixed(2)};${(a + .2).toFixed(2)};1`, 2.4)}</circle></g>` })}`,
}

/** Three metres, and Lily who jumps them. */
function leap(svg) {
  svg.innerHTML = `<path d="M14 53H192" stroke="#4A4A50" stroke-width="2.4" stroke-linecap="round"/>${all(4, i => `<path d="M${36 + i * 44} 53v-5" stroke="#8B8B93" stroke-width="2.4" stroke-linecap="round"/>`)}<path d="M36 44Q102-22 168 44" fill="none" stroke="#E0895F" stroke-width="2" stroke-dasharray="1 7" stroke-linecap="round" opacity=".7"/><g class="fanion"><path d="M186 53V27l-13 5 13 5" fill="${CORAL}" stroke="${CORAL}" stroke-width="2" stroke-linejoin="round"/></g>`
  const lily = pantin(el('g', svg, { transform: 'translate(0 -4.800) scale(.072)' }), { sol: 800, deuxYeux: false }), at = x => x / .072, flag = svg.querySelector('.fanion')
  const CROUCH = { ...STANDS, hh: 132, lean: 16, tete: 8, p1x: 74, p2x: -70, m1x: -30, m1y: 190, m2x: -130, m2y: 130, h1: .1, h2: -.1 }, LEAP = { ...STANDS, hh: 210, lean: 46, tete: -26, p1x: -150, p1y: 30, p2x: -210, p2y: 70, g1: .4, g2: .4, m1x: 230, m1y: 0, h1: -.1, m2x: 190, m2y: 60, h2: .1 }
  return (u, dt) => { const z = Math.min(1, Math.max(0, (u - .9) / .72)), flies = z > 0 && z < 1; lily.vers(flies ? LEAP : u < .9 || u < 2 ? CROUCH : STANDS, dt, 18); lily.P.x = at(30 + 132 * z); lily.P.y = -at(26 * 4 * z * (1 - z)); lily.pas(dt); flag.style.translate = `0 ${z === 1 && u < 1.95 ? -5 * Math.sin((u - 1.62) / .33 * Math.PI) : 0}px` }
}

/** The drawing of a language's answer, in its line: play(true) starts it again, play(false) holds it. */
export function answer(place, id, still) {
  const svg = el('svg', place, { viewBox: '0 0 200 56' })
  if (id !== 'rust') { svg.innerHTML = DRAWN[id]?.() ?? ''; svg.pauseAnimations(); svg.setCurrentTime(still ? { java: 1.48, c: 2.4 }[id] ?? 1.3 : 0); return { play: (on, again) => { if (still) return; if (again) svg.setCurrentTime(0); on ? svg.unpauseAnimations() : svg.pauseAnimations() } } }
  const show = leap(svg); let u = still ? 1.26 : 0, last = 0, runs = false, on = false; for (let i = 0; i < 40; i++) show(u, 1 / 60)
  const go = now => { if (!on) { runs = false; return } const dt = Math.min(.034, (now - last) / 1000 || .016); last = now; u = (u + dt) % 3; show(u, dt); requestAnimationFrame(go) }
  return { play(playing, again) { if (still) return; if (again) u = 0; on = playing; if (on && !runs) { runs = true; requestAnimationFrame(now => { last = now; go(now) }) } } }
}
