import {el,button} from './view.js';

const samples = [
  ['Block','Bloc','player "Luna" {\n  speed = 12\n}','player "Milo" {\n  speed = 24\n}'],
  ['Call','Appel','give("potion", 3)','give("ruby", 5)'],
  ['Assignment','Affectation','potion = 25','sword = 90'],
  ['Sentence','Phrase','donner potion 3','donner épée 2'],
  ['Custom','Libre','','']
];

function lex(text) {
  return [...text.matchAll(/"[^"\\\r\n]*"|[\p{L}_][\p{L}\p{M}0-9_]*|[0-9]+|[^\s]/gu)].map(match => {
    const value = match[0];
    const kind = value.startsWith('"') && value.length>=2 ? 'TEXT' :
      /^[\p{L}_]/u.test(value) ? 'WORD' : /^\d+$/.test(value) ? 'NUMBER' : 'SYMBOL';
    return {kind,value,start:match.index};
  });
}

function infer(one, two, name, forced, tr) {
  const tokens = lex(one), other = lex(two);
  if (!tokens.length) throw new Error(tr('Write an example to get started.','Écris un exemple pour commencer.'));
  if (tokens.length > 120) throw new Error(tr('Use a shorter example.','Choisis un exemple plus court.'));
  if (other.length && other.length!==tokens.length)
    throw new Error(tr('Keep the same structure in both examples, or clear the second.','Garde la même structure ou efface le second exemple.'));
  const patterns = {WORD:'/[\\p{L}_][\\p{L}\\p{M}_0-9]*/ as variable',
    TEXT:'/"[^"\\\\\\r\\n]*"/ as string',NUMBER:'/[0-9]+/ as number'};
  const used = new Set(), fixed = new Map(), values = [];
  for (const [i,t] of tokens.entries()) {
    const alt = other[i];
    if (alt && (alt.kind !== t.kind || (t.kind==='SYMBOL' && alt.value!==t.value)))
      throw new Error(tr('Only change values of the same kind.','Change les valeurs en gardant le même type.'));
    const variable = forced.get(i) ?? (alt ? alt.value!==t.value : ['TEXT','NUMBER'].includes(t.kind));
    if (variable && t.kind!=='SYMBOL') {
      t.label = 'value'+(values.length+1);
      t.type = t.kind==='NUMBER'?'Int':'String';
      values.push(t);
      used.add(t.kind);
      t.ref = t.label + ':' + t.kind;
    } else {
      if (!fixed.has(t.value)) fixed.set(t.value,'FIXED'+(fixed.size+1));
      t.ref = fixed.get(t.value);
    }
  }
  const lines = ['language '+name+' {','    forms = module','    start = Entry','}','tokens {','    skip ws = /[ \\t\\r\\n]+/'];
  for (const [v,id] of fixed) lines.push('    token '+id+' = '+JSON.stringify(v)+(/^[\p{L}_]/u.test(v)?' as keyword':' as operator'));
  for (const id of used) lines.push('    token '+id+' = '+patterns[id]);
  lines.push('}', 'rules {','    Entry = '+tokens.map(t=>t.ref).join(' ')+' EOF','}', 'lower {','    Entry = """');
  for (const t of values) {
    const hole = '{'+t.label+'}';
    lines.push('        export fun '+t.label+'(): '+t.type+' { return '+(t.kind==='WORD'?'"'+hole+'"':hole)+'; }');
  }
  if (!values.length) lines.push('        export fun matches(): Bool { return true; }');
  lines.push('    """','}','');
  return {grammar:lines.join('\n'),tokens,values};
}

export function builder(root, process, create, extend, fr) {
  const tr = (en, french) => fr ? french : en;
  const page = el('div',undefined,'builder');
  page.innerHTML = '<div class="build-inner"><div class="build-head"><button id="leave"></button><span class="space"></span><span id="hint"></span></div><h1></h1><p></p><div id="presets"></div><div class="examples"></div><div id="deduced"></div><div id="explain"></div><div class="launch"></div></div>';
  root.append(page);
  const get = selector => page.querySelector(selector);
  get('#leave').textContent = tr('‹  Back','‹  Retour');
  get('#leave').onclick = () => page.remove();
  const module = button(tr('Extend Froglet','Étendre Froglet')+'  ↗',extend);
  module.id = 'extend';
  get('.build-head').append(module);
  get('#hint').textContent = 'Ribbit  /  Fgram';
  get('h1').textContent = tr('What does your language look like?', 'À quoi ressemble ton langage ?');
  get('p').textContent = tr('Edit the examples. Ribbit spots what changes.', 'Modifie les exemples. Ribbit repère ce qui change.');
  function example(title) {
    const wrap = el('label',title);
    const input = el('textarea');
    input.spellcheck = false;
    input.maxLength = 4000;
    input.oninput = () => {forced.clear(); update();};
    wrap.append(input);
    get('.examples').append(wrap);
    return input;
  }
  const first = example(tr('An example','Un exemple'));
  const second = example(tr('A variation · optional','Une variante (facultative)'));
  const name = el('input');
  name.placeholder = tr('Language name','Nom du langage');
  name.setAttribute('aria-label',name.placeholder);
  name.maxLength = 28;
  name.oninput = () => update();
  const ext = el('span','','suffix');
  const start = button(tr('Create language','Créer le langage'),() => {
    if (!ready) return;
    const {id,grammar} = ready;
    page.remove();
    create(name.value.trim() || id,grammar,first.value,'example.'+id,id+'.fgram',true);
  },'primary');
  get('.launch').append(name,ext,start);
  const forced = new Map();
  let ready, revision = 0, timer;
  function update() {
    const seq = ++revision;
    clearTimeout(timer);
    start.disabled = true;
    ready = null;
    const id = (name.value || 'demo').normalize('NFD').toLowerCase().replace(/[\u0300-\u036f]/g,'').replace(/[^a-z0-9_]+/g,'_');
    ext.textContent = '.'+id;
    const outline = get('#deduced'), note = get('#explain');
    outline.replaceChildren();
    note.classList.remove('bad');
    const invalid = e => {note.textContent=e.message;note.classList.add('bad');};
    try {
      if (!/^[a-z]/.test(id) || ['pad','flet','fletx','fgram'].includes(id)) throw new Error(tr('Choose another name.','Choisis un autre nom.'));
      const {tokens,grammar} = infer(first.value,second.value,id,forced,tr);
      let offset = 0;
      tokens.forEach((t,i) => {
        outline.append(first.value.slice(offset,t.start));
        const title = t.label ? tr('Make fixed','Rendre fixe') : tr('Make variable','Rendre variable');
        if (t.kind==='SYMBOL') outline.append(t.value);
        else {
          const word = button(t.label?t.type:t.value,() => {forced.set(i,!t.label);update();},t.label?'capture '+t.type:'fixed');
          word.title = title+' · '+t.value;
          outline.append(word);
        }
        offset = t.start+t.value.length;
      });
      note.textContent = tr('Checking both examples…','Vérification des exemples…');
      timer = setTimeout(async () => {
        try {
          for (const sample of [first.value,second.value].filter(s => s.trim())) {
            const result = await process({grammar,sample,extension:id,filename:'example'});
            if (seq!==revision) return;
            if (result.issues.length) throw new Error(result.issues[0].message);
          }
          note.textContent = tr('Click a word to switch between fixed and variable.','Clique sur un mot pour le rendre fixe ou variable.');
          start.disabled = false;
          ready = {id,grammar};
        } catch(e) { if (seq===revision) invalid(e); }
      },130);
    } catch (e) {invalid(e);}
  }
  for (const [en,french,one,two] of samples) {
    const b = button(tr(en,french),() => {
      for (const other of get('#presets').children) other.setAttribute('aria-pressed',other===b);
      first.value = one;
      second.value = two;
      forced.clear();
      update();
      if (!one) first.focus();
    });
    get('#presets').append(b);
  }
  get('#presets').firstChild.click();
}
