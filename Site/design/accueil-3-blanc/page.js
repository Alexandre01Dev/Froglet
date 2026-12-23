import { scene } from './marche.js?v=14'
import { tadpole } from './tadpole.js?v=14'
import { ressort } from './ressort.js?v=14'
import { ligneDeau } from './ligne.js?v=14'
const $ = i => document.getElementById(i)
const ech = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;')
// ---------- coloration : les mots de chaque langage, les couleurs du theme Etang de Ribbit
const L = {
  froglet: ['state derived effect fun var const return for in if else while match import export include class struct record enum throw try catch finally ref null true false is as await async move let', 'Int Float String Bool List Map Set Node Error Vec2 Point Path Any'],
  rust: ['pub fn let mut for in struct use impl return if else match self as', 'Vec String HashMap usize i64 str Count Result Self'],
  python: ['def return import from for in if else try except raise class as with None True False', 'str int float list dict'],
  c: ['return struct typedef const if else for while', 'Vec2 double int void char float'],
  java: ['public static class record return new if throw for final private', 'List Point Path Predicate String double int'],
  cs: ['public static record class return new var', 'List Count int string'],
  loot: ['drop at level chance', ''], fgram: ['language tokens rules lower forms start skip keywords token as export fun return each sep', 'Table Drop ID NUMBER PERCENT EOF Int Bool module'],
}
const ens = {}; for (const k in L) ens[k] = L[k].map(s => new Set(s.split(' ')))
function teinte(txt, l) {
  const [kw, ty] = ens[l], com = l === 'python' ? '#.*' : l === 'loot' ? '\\u0000' : '\\/\\*[\\s\\S]*?\\*\\/|\\/\\/.*'
  const re = new RegExp(`(${com})|("""[\\s\\S]*?"""|"(?:\\\\.|[^"\\\\\\n])*"|'(?:\\\\.|[^'\\\\\\n])')|(<\\/?[a-z][\\w-]*|\\/>)|(\\b\\d+(?:\\.\\d+)?\\b%?)|([A-Za-z_@]\\w*)|([{}()\\[\\];,.:])|([^\\sA-Za-z_\\d"'])`, 'g')
  const b = (c, s) => `<span class="${c}">${ech(s)}</span>`
  return txt.replace(/[\s\S]+/, t => {
    let o = '', i = 0, m
    while ((m = re.exec(t))) {
      o += ech(t.slice(i, m.index)); i = re.lastIndex; const s = m[0]
      if (m[1]) o += b('co', s)
      else if (m[2]) o += l === 'froglet' && /\$\{/.test(s) ? s.split(/(\$\{[^}]*\})/).map(p => p.startsWith('${') ? b('op', '${') + teinte(p.slice(2, -1), l) + b('op', '}') : p ? b('st', p) : '').join('') : l === 'fgram' && s.startsWith('"""') ? b('st', s) : b('st', s)
      else if (m[3]) o += l === 'froglet' ? b('tg', s) : s.length > 1 && s[0] === '<' ? b('op', '<') + teinte(s.slice(1), l) : b('op', s)
      else if (m[4]) o += b('nu2', s)
      else if (m[5]) o += kw.has(s) ? b('kw', s) : ty.has(s) ? b('ty', s) : t[i] === '(' ? b('fn', s) : t[i] === '=' && t[i + 1] !== '=' && /<[a-z][^>]*$/.test(t.slice(0, m.index)) ? b('at', s) : t[m.index - 1] === '.' ? b('pr', s) : ech(s)
      else o += b(m[6] ? 'pu' : 'op', s)
    }
    return o + ech(t.slice(i))
  })
}
// ---------- un volet de Ribbit : numeros, couleurs, et le texte qu'on modifie
function volet(el, texte, { langue = el.dataset.langue, change, apres = h => h } = {}) {
  el.innerHTML = '<div class="num" aria-hidden="true"></div><div class="defile"><div style="position:relative;width:max-content;min-width:100%"><pre><code></code></pre></div></div>'
  const code = el.querySelector('code'), num = el.querySelector('.num'), pre = code.parentNode.parentNode; let zone
  const peins = t => { code.innerHTML = apres(teinte(t, langue)) + (t.endsWith('\n') ? ' ' : ''); num.textContent = t.split('\n').map((_, i) => i + 1).join('\n') }
  if (el.hasAttribute('data-modifiable')) {
    zone = document.createElement('textarea'); zone.spellcheck = false; zone.autocapitalize = 'off'; zone.setAttribute('aria-label', 'Code modifiable'); pre.append(zone)
    zone.oninput = () => { peins(zone.value); change?.(zone.value) }
    zone.onkeydown = e => {                                                    // haut et bas changent le nombre sous le curseur
      if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return
      const v = zone.value, p = zone.selectionStart, a = v.slice(0, p).match(/\d*$/)[0].length, z = v.slice(p).match(/^\d*/)[0].length; if (!a && !z) return
      e.preventDefault(); const n = Math.max(0, +v.slice(p - a, p + z) + (e.key === 'ArrowUp' ? 1 : -1)); zone.value = v.slice(0, p - a) + n + v.slice(p + z); zone.selectionStart = zone.selectionEnd = p - a + String(n).length; zone.oninput()
    }
  }
  const mets = t => { if (zone) zone.value = t; peins(t) }; mets(texte)
  return { mets, zone, get texte() { return zone ? zone.value : code.textContent } }
}
// ---------- la roue
const ECRAN = `include std.dom;
import roue.{corners}

state sides = 4;

export fun App(): Node {
    return <svg viewBox="-60 -60 120 120">
        <polygon points={corners(sides)}/>
    </svg>;
}`
const ROUE = `import std.math.{PI, cos, sin}

/// Les coins d'une roue à n côtés.
export fun corners(n: Int): String {
    var points = "";
    for (i in 0..n) {
        const a = 2.0 * PI * Float(i) / Float(n);
        points += "\${50.0 * cos(a)},\${50.0 * sin(a)} ";
    }
    return points;
}`
const q = new URLSearchParams(location.search), etroit = matchMedia('(max-width:900px)').matches
const tete = $('tete'), falaise = document.querySelector('.falaise')
const mesures = () => { const f = falaise.getBoundingClientRect(), h = $('hero').getBoundingClientRect(), t = tete.getBoundingClientRect(); return { f, h, t, ligne: h.top - t.top + h.height * .56 } }
const cadre = () => {                                                          // la grenouille garde sa taille, et il lui reste de l'eau a droite
  const { f, h, t, ligne } = mesures(), libre = document.documentElement.clientWidth - f.right, s = Math.max(.1, Math.min(.2, (libre - 8) / 560)), l = Math.round(f.width / s)
  for (const i of ['route', 'decor']) $(i).setAttribute('viewBox', `0 0 ${l} 800`); 
  $('route').style.clipPath = `polygon(-3000px -4000px,6000px -4000px,6000px 6000px,${f.width}px 6000px,${f.width}px ${(800 * s + 1.5).toFixed(1)}px,-3000px ${(800 * s + 1.5).toFixed(1)}px)`   // ce qui tombe passe derriere l'editeur
  return { largeur: l, x: Math.round(l * .64), eau: Math.round((ligne - (h.top - t.top)) / s), vide: Math.round(libre / s), s }
}
let c0 = cadre()
const mare = ligneDeau(tete, () => { const { f, t, ligne } = mesures(); return { ligne, falaise: f.right - t.left } })
const quand = (nom, x, force) => { const px = mesures().f.left - tete.getBoundingClientRect().left + x * c0.s; if (nom === 'image') return; else if (nom === 'plouf') mare.tape(px, force); else mare.bulles(px) }
const sc = scene($('route'), { fondDecor: $('decor'), quand, ...c0 })
const mot = n => n === 3 ? 'Il n’y arrive pas du tout.' : n === 4 ? 'Il force, elle retombe.' : n < 7 ? 'Une face après l’autre.' : n < 12 ? 'Elle avance en cognant.' : n < 30 ? 'Elle roule presque.' : n <= 60 ? 'Elle roule.' : 'Trop ronde, il la perd.'
const ok = $('hero').querySelector('.ok')
function lis(t, bouge = true) {
  const m = t.match(/state\s+sides\s*=\s*(\d+)/), n = m ? +m[1] : 0, bon = n >= 3 && n <= 9999
  ok.className = bon ? 'ok' : 'ok non'; ok.textContent = bon ? 'Aucun problème' : m ? 'De 3 à 9999 côtés' : 'sides attend un nombre entier'
  if (!bon) return; $('verdict').textContent = mot(n); clearTimeout(lis.t); if (!bouge) sc.cotes(n, true); else lis.t = setTimeout(() => { sc.cotes(n); sc.va(n < 5 ? 5.6 : n < 30 ? 9 : 11.5) }, lis.vite ? 0 : 430); lis.vite = false
  if (typeof tuto === 'function' && $('ecran').querySelector('.tuto')) tuto(n)
}
const depart = +q.get('n') || 4
const ed = volet($('ecran'), (etroit ? ECRAN.replace(';\n\nexport', ';\n\n\nexport') : ECRAN).replace('= 4', '= ' + depart), { change: lis, apres: h => h.replace(/(sides<?\/?\w*>? ?<span class="op">=<\/span> )<span class="nu2">(\d+)/, '$1<span class="nu2 mut">$2') })
volet($('roueflet'), ROUE); const recadre = () => { c0 = cadre(); sc.cadre(c0); mare.peins() }; recadre(); lis(ed.texte, false)
// ---------- le petit tuto, accroche au nombre
const bulle = document.createElement('div'); bulle.className = 'tuto'; bulle.setAttribute('role', 'status'); $('ecran').append(bulle)
const pose = () => {
  const s = $('ecran').querySelector('.mut'); if (!s) { bulle.hidden = true; return }
  bulle.hidden = false; const a = s.getBoundingClientRect(), b = $('ecran').getBoundingClientRect(), l = bulle.offsetWidth, sous = a.right - b.left + 30 + l > b.width - 8, x = sous ? Math.max(8, Math.min(a.left - b.left - 24, b.width - l - 8)) : a.right - b.left + 30
  bulle.classList.toggle('dessous', sous); bulle.style.left = x + 'px'; bulle.style.top = a.top - b.top + (sous ? a.height + 9 : a.height / 2) + 'px'; bulle.style.setProperty('--fleche', a.left - b.left + a.width / 2 - x - 5 + 'px')
}
let frappe = 0
function ecris(n) {                                                            // comme au clavier : on efface, puis on tape
  const z = ed.zone, moi = ++frappe, a = z.value.match(/state\s+sides\s*=\s*/), d = a.index + a[0].length, fin = d + z.value.slice(d).match(/^\d*/)[0].length, s = String(n); let i = 0
  const met = t => { z.value = t; z.dispatchEvent(new Event('input')) }, av = z.value.slice(0, d), ap = z.value.slice(fin)
  const tape = () => { if (moi !== frappe) return; if (i < s.length) { i++; ed.mets(av + s.slice(0, i) + ap); pose(); if (i === s.length) { lis.vite = true; met(av + s + ap) } else setTimeout(tape, 170) } }
  ed.mets(av + ' ' + ap); setTimeout(tape, 200)
}
function tuto(n) {
  const [t, c] = n < 5 ? [`Changez ce ${n}`, [8, 30]] : n < 30 ? ['Et avec 30 ?', [30]] : n <= 60 ? ['Et avec 100 ?', [100, 4]] : ['Trop ronde !', [4, 30]]
  bulle.innerHTML = `<span>${t}</span>`; for (const v of c) { const b = document.createElement('button'); b.type = 'button'; b.textContent = v; b.onclick = () => ecris(v); bulle.append(b) }
  pose()
}
addEventListener('resize', () => { recadre(); pose() }); document.fonts.ready.then(pose)
tuto(depart)
await document.fonts.ready; recadre(); pose()
if (q.get('t')) { mare.simule(.5); sc.fige(+q.get('t')); mare.simule(+q.get('eau') || .25) } else { sc.demarre(); setTimeout(() => sc.va(2.7), 1400) }
// ---------- Tadpole : la grenouille joue le programme, en code ou en noeuds
const pd = $('piste'), larg = () => Math.round(pd.clientWidth / Math.max(.15, Math.min(.2, pd.clientWidth / 2100)))
const cadre2 = () => { const l = larg(); pd.setAttribute('viewBox', `0 0 ${l} 800`); return { largeur: l, x: Math.round(l * .4) + 499 } }
const parole = $('parole'); let tp
const dit = t => { const r = pd.getBoundingClientRect(), s = r.width / larg(); parole.textContent = t; parole.style.left = Math.round((larg() * .4 + 210) * s) + 'px'; parole.hidden = false; clearTimeout(dit.t); dit.t = setTimeout(() => { parole.hidden = true }, 1700) }
const danseuse = scene(pd, { ...cadre2(), seule: true, quand: (n, a) => { if (n === 'parole' && a) dit(a) } }); danseuse.cadre(cadre2()); danseuse.demarre()
const lecture = document.createElement('div'); lecture.className = 'lecture'
const td = tadpole($('toile'), { change: t => { dd?.mets(t); etatDanse(null) }, joue: (f, a) => f ? danseuse.fait(f, a) : danseuse.stop(), ligne: n => { lecture.style.opacity = n ? 1 : 0; if (n) lecture.style.transform = `translateY(${(n - 1) * 100}%)` } })
const etatDanse = f => { $('danseEtat').className = f ? 'ok non' : 'ok'; $('danseEtat').textContent = f ? `Ligne ${f[0]} : ${f[1]}` : 'Aucun problème' }
const dd = volet($('danse'), td.code(), { change: t => etatDanse(td.recoit(t)) }); $('danse').querySelector('pre').parentNode.prepend(lecture)
$('lance').onclick = () => td.lance(); for (const b of document.querySelectorAll('[data-ajoute]')) b.onclick = () => td.ajoute(b.dataset.ajoute)
addEventListener('resize', () => { danseuse.cadre(cadre2()); td.range() }); td.range()
// ---------- le defilement tire un peu sur l'eau et sur les personnages
const tire = (s, d = 0) => { const r = document.documentElement.style; r.setProperty('--tire', s.toFixed(2) + 'px'); r.setProperty('--pli', (s / 10).toFixed(3)); sc.tire(s / 8, d); danseuse.tire(s / 8, d) }
ressort((s, d, dt) => { mare.tire(d * dt); tire(s, d) }); if (q.get('tire')) setTimeout(() => tire(+q.get('tire')), 700); if (q.get('saut')) { sc.tire(-1, -2400); sc.simule(.05); sc.tire(-1); sc.simule(+q.get('saut')) }
// ---------- les autres langages : les programmes de Examples/Interop
const A = [
  ['Rust', 'words.rs', 'rust', `/// The words written most, the most frequent first.
pub fn most_used(text: &str, how_many: usize) -> Vec<Count> {
    let mut times: HashMap<String, usize> = HashMap::new();
    for word in text.split_whitespace() {
        *times.entry(word.to_lowercase()).or_insert(0) += 1;
    }
    …`, `import words.{most_used}

for (count in most_used("the frog saw the fly and the fly saw the frog", 3)) {
    print("\${count.word}: \${count.times}");
}`, 'the: 4\nfly: 2\nfrog: 2'],
  ['Python', 'tools.py', 'python', `def greet(name: str, times: int = 1) -> str:
    """Says hello, several times when asked."""
    return ", ".join(["hello " + name] * times)


def mean(values: list[float]) -> float:
    return sum(values) / len(values)`, `import tools.{greet, mean}

print(greet("Ada", times: 3));
print(mean([1.0, 2.0, 6.0]));`, 'hello Ada, hello Ada, hello Ada\n3'],
  ['C', 'physics.c', 'c', `#include "physics.h"

Vec2 step(Vec2 at, Vec2 *speed, double dt) {
    speed->y -= GRAVITY * dt;
    return (Vec2){ at.x + speed->x * dt, at.y + speed->y * dt };
}`, `import physics.{step, Vec2}

Vec2 at = Vec2(x: 0.0, y: 100.0);
Vec2 speed = Vec2(x: 3.0, y: 0.0);
at = step(at, ref speed, 1.0);
print("after 1 s: \${at}");`, 'after 1 s: Vec2(3, 90.19)'],
  ['Java', 'Geometry.java', 'java', `/** A path, drawn from one point to the next. */
public static class Path {
    /** The points that \`wanted\` accepts. */
    public List<Point> those(Predicate<Point> wanted) {
        return points.stream().filter(wanted).toList();
    }
    …`, `import Geometry.{Point, Path}

Path path = Path().to(Point(x: 0.0, y: 0.0)).to(Point(x: 3.0, y: 4.0));
print("\${path.length()} m long");
print(path.those(fun(point) => point.y > 1.0));`, '5 m long\n[Point(3, 4)]'],
  ['C#', 'Tools.cs', 'cs', `public static List<Count> MostUsed(string text, int howMany) =>
    text.Split(' ')
        .GroupBy(word => word)
        .Select(group => new Count(group.Key, group.Count()))
        .OrderByDescending(count => count.Times)
        .Take(howMany)
        .ToList();`, `import Tools.{MostUsed}

for (count in MostUsed("the frog saw the fly and the fly saw the frog", 3)) {
    print("\${count.Word}: \${count.Times}");
}`, 'the: 4\nfly: 2\nfrog: 2'],
]
const li = $('langages')
function montre(i) { const [, f, l, e, g, s] = A[i]; $('nomEtranger').textContent = f; volet($('etranger'), e, { langue: l }); volet($('importe'), g); $('sortie').textContent = s; [...li.children].forEach((b, j) => b.setAttribute('aria-selected', j === i)) }
A.forEach(([n, f], i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.innerHTML = `<span>${n}</span><span>${f}</span>`; b.onclick = () => montre(i); li.append(b) }); montre(+q.get('langage') || 0)
// ---------- la syntaxe d'un jeu
const LOOT = 'drop ruby at level 5 chance 20%\ndrop crown at level 10 chance 3%\n'
const GRAM = `language drops {
    forms = module
    start = Table
}
tokens {
    skip ws = /[ \\t\\r\\n]+/
    keywords "drop" "at" "level" "chance" as keyword
    token ID = /[a-zA-Z]+/ as variable
    token NUMBER = /[0-9]+/ as number
    token PERCENT = "%" as operator
}
rules {
    Table = entries:Drop+ EOF
    Drop = "drop" name:ID "at" "level" minimum:NUMBER "chance" probability:NUMBER PERCENT
           @define(item, name, unique)
           @node(outline: name, symbol: function)
}
lower {
    Table = """{each entries sep "\\n"}"""
    Drop = """
        export fun {name}(level: Int, roll: Int): Bool {
            return level >= {minimum} && roll >= 0 && roll < 100 && roll < {probability};
        }
    """
}`
const COFFRE = n => `include "rewards.loot" as rewards;

fun openChest(level: Int, roll: Int): String {
    if (rewards.crown(level, roll)) { return "crown"; }
    if (rewards.ruby(level, roll)) { return "ruby"; }
    return "nothing";
}

print(openChest(level: 12, roll: ${n}));`
let butin = {}, de = 60
const litLoot = t => {
  butin = {}; let faute = ''
  t.split('\n').forEach((l, i) => { if (!l.trim()) return; const m = l.match(/^\s*drop\s+([a-zA-Z]+)\s+at\s+level\s+(\d+)\s+chance\s+(\d+)\s*%\s*$/); if (m) butin[m[1]] = [+m[2], +m[3]]; else faute ||= `rewards.loot, ligne ${i + 1} : elle ne suit pas la grammaire` })
  faute ||= !butin.crown ? 'main.flet, ligne 4 : il n’y a plus de crown dans rewards' : !butin.ruby ? 'main.flet, ligne 5 : il n’y a plus de ruby dans rewards' : ''
  $('lootEtat').className = faute ? 'ok non' : 'ok'; $('lootEtat').textContent = faute || 'Aucun problème'; return !faute
}
volet($('loot'), LOOT, { change: litLoot }); volet($('gram'), GRAM); const cf = volet($('coffre'), COFFRE(de), { apres: h => h.replace(/(<span class="nu2">)(\d+)(<\/span><span class="pu">\)<\/span><span class="pu">\)<\/span><span class="pu">;)/, '<span class="nu2 mut">$2$3') }); litLoot(LOOT)
const NOM = { ruby: 'Un rubis !', crown: 'La couronne !', nothing: 'Rien cette fois.' }, IMG = { ruby: 'rubis.svg', crown: 'couronne.svg', nothing: 'debout.svg' }
$('ouvre').onclick = () => {
  if (!litLoot($('loot').querySelector('textarea').value)) return
  de = Math.floor(Math.random() * 100); cf.mets(COFFRE(de)); const o = k => 12 >= butin[k][0] && de < butin[k][1], g = o('crown') ? 'crown' : o('ruby') ? 'ruby' : 'nothing'
  $('tirage').textContent = g; const im = $('tresor').firstElementChild; im.src = IMG[g]; $('annonce').textContent = NOM[g]
  im.animate([{ transform: 'none' }, { transform: g !== 'nothing' ? 'translateY(-14px)' : 'translateY(-4px)' }, { transform: 'none' }], { duration: g !== 'nothing' ? 340 : 200, easing: 'cubic-bezier(.3,0,.2,1)' })
}
// ---------- les vieux reflexes
const REGLES = [[/\blet\b/g, 'var'], [/\bconsole\.log\(/g, 'print('], [/\.push\(/g, '.add(']]
const repare = l => REGLES.reduce((s, [a, b]) => s.replace(a, b), l)
const etat = t => { const n = t.split('\n').filter(l => repare(l) !== l).length; $('corrigeEtat').textContent = n ? `${n} ${n > 1 ? 'lignes' : 'ligne'} à corriger` : 'Aucun problème'; $('corrigeEtat').className = n ? 'ok non' : 'ok'; return n }
const VIEUX = 'let pond = ["Kero", "Lily"];\npond.push("Moss");\nconsole.log(pond);\n'
const vr = volet($('reflexe'), VIEUX, { change: etat }); etat(VIEUX)
$('corrige').onclick = () => {
  const l = vr.texte.split('\n'), n = etat(vr.texte); if (!n) { vr.mets(VIEUX); etat(VIEUX); return }
  const code = $('reflexe').querySelector('code'); code.innerHTML = l.map(x => repare(x) === x ? teinte(x, 'froglet') : `<span class="barree">${ech(x)}</span>  ${teinte(repare(x), 'froglet')}`).join('\n')
  setTimeout(() => { vr.mets(l.map(repare).join('\n')); $('corrigeEtat').className = 'ok'; $('corrigeEtat').textContent = `${n} ${n > 1 ? 'lignes corrigées' : 'ligne corrigée'}` }, 1300)
}
