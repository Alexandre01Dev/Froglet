import {builder} from './builder.js';
import {moduleEditor} from './module.js';
import {view,el,button,field,download,downloadZip} from './view.js';
import {createGraph} from './graph.js';

export function createWorkspace(root, send, process) {
  const box = el('div');
  box.innerHTML = view;
  root.append(box.firstElementChild);
  const $ = id => root.getElementById(id);
  const surface = root.querySelector('.surface');
  const dialog = root.querySelector('dialog');
  const key = 'ribbit.fgram.1:' + location.pathname;
  const projects = new Map();
  let selected, draft, result = {}, version = 0, pending, announce, diagnosticTimer, grammarSource;
  let active = 'play';
  const quick = root.querySelector('.quick');
  function simple(show) {
    quick.hidden = !show;
    if (show) send('design');
  }
  function showValues() {
    const fr = document.getElementById('ribbit-actions')?.lang === 'fr';
    const tr = (en, french) => fr ? french : en;
    $('quick-new').textContent = tr('＋ New language','＋ Nouveau langage');
    $('edit-design').hidden=!draft.design;
    $('edit-design').textContent=tr('Edit design','Modifier le design');
    $('edit-design').onclick=()=>builder(surface,process,project,extend,fr,draft.design);
    $('advanced').textContent = tr('Advanced editor ↗','Éditeur avancé ↗');
    $('quick-title').textContent = tr('Try your language','Teste ton langage');
    $('quick-help').textContent = tr('Edit the sample to see which values Ribbit recognizes.','Modifie ton exemple pour voir les valeurs reconnues par Ribbit.');
    $('quick-label').textContent = draft.filename + '.' + draft.extension;
    $('quick-values').textContent = tr('Recognized values','Valeurs reconnues');
    $('quick-code').textContent = tr('View source','Voir le code');
    $('quick-export').textContent = tr('Export project ↓','Exporter le projet ↓');
    $('quick-export').disabled = $('export').disabled;
    const target = $('values');
    target.replaceChildren();
    if (result.issues.length) {
      target.append(el('div', result.issues[0].message, 'bad'));
      return;
    }
    const names = {WORD:'String',TEXT:'String',NUMBER:'Int'};
    for (const token of result.tokens.filter(t => Object.hasOwn(names,t.name))) {
      const row = el('div',undefined,'row');
      row.append(el('span',names[token.name],'capture '+names[token.name]),el('strong',token.text));
      target.append(row);
    }
    if (!target.childElementCount) target.append(el('p',tr('The sample matches.','Exemple reconnu.')));
  }
  $('simple').onclick = () => simple(true);
  $('advanced').onclick = () => simple(false);
  $('quick-new').onclick = () => create();
  $('quick-code').onclick = () => {simple(false); reveal(0);};
  $('quick-export').onclick = () => $('export').click();
  $('try').oninput = () => send('edit',{slot:1,before:root.host.dataset.sample,text:$('try').value});
  const graph = createGraph($, edit, reveal, error, notify);
  function error(message) {
    $('error').textContent = message;
    $('error').hidden = !message;
    if (message) notify(message);
  }
  function notify(message) {
    const node = root.querySelector('.notice');
    node.textContent = message;
    node.hidden = false;
    clearTimeout(announce);
    announce = setTimeout(() => node.hidden = true, 4000);
  }
  function save() {
    try {
      localStorage.setItem(key,JSON.stringify({selected,projects:[...projects]}));
      $('saved').textContent = 'Draft saved locally';
    } catch { $('saved').textContent = 'Export to save changes'; }
  }
  function reveal(slot, pos = {}) {
    send('reveal', {slot,line:pos.line || 1,column:pos.column || 1});
  }
  function files() {
    send('files');
    return JSON.parse(root.host.dataset.files);
  }
  function select(id) {
    surface.querySelectorAll('.builder').forEach(page => page.remove());
    selected = id;
    draft = projects.get(id);
    $('projects').replaceChildren(...Array.from(projects, ([k,d]) => new Option(d.title,k)));
    $('projects').value = id;
    $('simple').hidden = !draft.auto;
    simple(!!draft.auto);
    $('source').textContent = draft.sampleFile;
    $('generated').textContent = draft.filename + '.flet';
    $('sample').value = draft.sample;
    result = {};
    graph.reset();
    active = 'play';
    send('open',draft);
    send('design');
  }
  function add(data) {
    const existing = files();
    let outputFile;
    do { outputFile = '.fgram/' + crypto.randomUUID().slice(0,8) + '/' + data.filename + '.flet'; }
    while (existing.includes(outputFile));
    projects.set(outputFile,{...data,outputFile});
    select(outputFile);
  }
  function project(title, grammar, sample, file, grammarName, auto = false, design) {
    const [filename, extension] = file.split('.');
    const folder = 'languages/' + title.replace(/[^a-zA-Z0-9_-]/g,'_') + '-' + crypto.randomUUID().slice(0,5) + '/';
    add({title, auto, design, grammar, sample, filename, extension, grammarFile:folder + grammarName, sampleFile:folder + file});
  }
  async function example(file) {
    const response = await fetch(new URL('samples/' + file,import.meta.url));
    if (!response.ok) throw new Error('Missing example ' + file);
    return (await response.text()).replaceAll('\r\n','\n');
  }
  async function start(createNew) {
    let stored;
    try { stored = JSON.parse(localStorage.getItem(key)); } catch {}
    if (stored?.projects?.length) {
      for (const [k,v] of stored.projects) projects.set(k,v);
      select(stored.selected);
    } else {
      for (const [title,grammarFile,sampleFile] of [['Loot tables','drops.fgram','rewards.loot'],['Moss styles','styles.fgram','card.moss'],['Mini C','minic.fgram','math.monc']]) {
        const [filename,extension] = sampleFile.split('.');
        const outputFile = '.fgram/' + crypto.randomUUID().slice(0,8) + '/' + filename + '.flet';
        const folder = 'languages/' + extension + '/';
        projects.set(outputFile,{title,grammarFile:folder+grammarFile,sampleFile:folder+sampleFile,
          filename,extension,outputFile,grammar:await example(grammarFile),sample:await example(sampleFile)});
      }
      select(projects.keys().next().value);
    }
    if (createNew || !stored?.projects?.length) create();
  }
  function changed(grammar, sample) {
    if (!draft) return;
    if (draft.grammar !== grammar) error('');
    Object.assign(draft,{grammar,sample});
    if ($('try').value !== sample) $('try').value = sample;
    if ($('sample').value !== sample) $('sample').value = sample;
    save();
    refresh();
  }
  function refresh() {
    if (!draft) return;
    const seq = ++version;
    clearTimeout(pending);
    $('export').disabled = $('quick-export').disabled = true;
    $('status').textContent = 'Checking…';
    pending = setTimeout(async () => {
      try {
        const data = await process({...draft,cursor:$('sample').selectionStart});
        if (seq !== version) return;
        result = data;
        grammarSource = draft.grammar;
        paint();
      } catch (e) {
        if (seq === version) { $('status').textContent = 'Preview unavailable'; error(e.message); }
      }
    },85);
  }
  function diagnostics() {
    ['grammar','sample','output'].forEach((pane,slot) =>
      send('diagnostics',{slot,items:(result.issues || []).filter(d => d.pane === pane)}));
  }
  function paint() {
    const issues = result.issues.length;
    $('count').textContent = issues || '';
    $('count').classList.toggle('bad',!!issues);
    $('status').classList.toggle('bad',!!issues);
    $('status').textContent = issues ? result.issues[0].message : '✓  Syntax valid';
    $('export').disabled = !!issues || result.froglet == null;
    $('copy').disabled = $('download').disabled = result.froglet == null;
    $('preview').textContent = result.froglet ?? result.issues[0]?.message ?? '';
    send('output',{slot:2,text:result.froglet ?? ''});
    if (result.designer) {
      const keywords = result.designer.tokens.filter(t => t.isKeyword || t.semanticType === 'keyword')
        .map(t => t.literal).filter(Boolean);
      send('language',{slot:1,text:JSON.stringify({id:'fgram-'+draft.outputFile,name:result.id,keywords,quotes:['"']})});
    }
    diagnostics();
    clearTimeout(diagnosticTimer);
    diagnosticTimer = setTimeout(diagnostics,430);
    graph.update(result,grammarSource);
    if (draft.auto) showValues();
    inspect(active);
  }
  async function edit(text, at = 0, after) {
    error('');
    const seq = version;
    const before = grammarSource;
    if (draft.grammar !== before) return error('The source has changed. Try again after the preview refreshes.');
    if (text === before) return notify('Already up to date');
    try {
      const check = await process({...draft,grammar:text});
      if (seq !== version) return error('The source has changed. Try again.');
      const invalid = check.issues.find(x => x.pane === 'grammar');
      if (invalid) return error(invalid.message);
      const prefix = text.slice(0,at);
      after?.();
      send('edit',{slot:0,before,text,line:prefix.split('\n').length,column:at-prefix.lastIndexOf('\n')});
    } catch(e) { error(e.message); }
  }
  function inspect(tab) {
    active = tab;
    root.querySelectorAll('[data-tab]').forEach(node => node.setAttribute('aria-pressed', node.dataset.tab === tab));
    $('play').hidden = tab !== 'play';
    const area = $('details');
    area.hidden = tab === 'play';
    if (area.hidden) return;
    area.replaceChildren();
    if (tab === 'lower') return graph.lower(area);
    if (tab === 'lex') for (const t of result.tokens || []) {
      const item = button(t.text,() => reveal(1,t.pos),'chip ' + (t.semanticType || ''));
      item.prepend(el('small',t.name));
      area.append(item);
    }
    if (tab === 'links') for (const link of result.links || []) {
      const jump = button(link.text,() => reveal(1,link.from),'chip');
      jump.prepend(el('small',link.from.line+':'+link.from.column+' → '+link.to.line+':'+link.to.column));
      area.append(jump);
      area.append(button('↗',() => reveal(2,link.to)));
    }
    if (tab === 'errors') for (const issue of result.issues || []) {
      area.append(button(issue.code+'  '+issue.pane+' '+issue.line+':'+issue.column+'   '+issue.message,
        () => issue.pane === 'settings' ? create(true) : reveal(['grammar','sample','output'].indexOf(issue.pane),issue),'problem'));
    }
    if (tab === 'complete' && result.cursor) {
      const picker = field(area,'Position','',[['','End of sample'],...(result.tokens || []).map(t => [t.offset,t.pos.line+':'+t.pos.column+'  '+t.text])]);
      const current = result.tokens.find(t => t.pos.line===result.cursor.line && t.pos.column===result.cursor.column);
      picker.value = current?.offset ?? '';
      picker.onchange = () => {
        const at = picker.value === '' ? draft.sample.length : Number(picker.value);
        $('sample').setSelectionRange(at,at);
        refresh();
      };
      area.append(el('div','Expected  ' + (result.expected.join(' · ') || '—'),'expected'));
      for (const item of result.suggestions) area.append(button(item.label,async () => {
        try { await navigator.clipboard.writeText(item.label); notify('Suggestion copied'); }
        catch { notify('Clipboard unavailable'); }
      },'chip keyword'));
    }
    if (!area.childElementCount) area.textContent = tab === 'errors' ? 'No problems.' : 'No results for this sample.';
  }

  function showForm(title, action, callback) {
    dialog.querySelector('h2').textContent = title;
    $('fields').replaceChildren();
    $('accept').textContent = action;
    dialog.querySelector('form').onsubmit = async e => {
      e.preventDefault();
      try { await callback(); dialog.close(); }
      catch (error) { notify(error.message); }
    };
    dialog.showModal();
  }
  function extend() {
    send('design');
    moduleEditor(surface,process,document.getElementById('ribbit-actions')?.lang === 'fr');
  }
  $('module').onclick = extend;
  function create(rename = false) {
    if (!rename) {
      send('design');
      surface.querySelectorAll('.builder').forEach(page => page.remove());
      builder(surface,process,project,extend,document.getElementById('ribbit-actions')?.lang === 'fr');
      return;
    }
    showForm('Sample file','Apply',() => {
      const file = base.value + '.' + ext.value;
      if (['flet','fletx','pad','fgram'].includes(ext.value)) throw new Error('Choose a custom file extension.');
      const path = draft.sampleFile.slice(0,draft.sampleFile.lastIndexOf('/')+1)+file;
      if (path !== draft.sampleFile && files().includes(path)) throw new Error('That sample already exists.');
      Object.assign(draft,{sampleFile:path,filename:base.value,extension:ext.value});
      select(selected);
    });
    function input(title, value, pattern) {
      const node = field($('fields'),title,value);
      node.pattern = pattern;
      node.required = true;
      return node;
    }
    const base = input('Sample filename',draft.filename,'[a-zA-Z_][a-zA-Z0-9_]{0,47}');
    const ext = input('Extension without the dot',draft.extension,'[a-z][a-z0-9_]{0,30}');
    base.focus();
  }
  $('files').onclick = () => {
    const names = files();
    const grammars = names.filter(p => p.endsWith('.fgram'));
    const samples = names.filter(p => !/\.(fgram|flet|fletx|pad)$/.test(p));
    if (!grammars.length || !samples.length) return notify('Open a .fgram and sample with Open first.');
    showForm('Use Ribbit files','Open in designer',() => {
      const existing = [...projects].find(([,d]) => d.grammarFile === g.value && d.sampleFile === s.value);
      if (existing) return select(existing[0]);
      const [filename,extension] = s.value.split('/').at(-1).split('.');
      if (!extension) throw new Error('Choose a sample with a file extension.');
      add({title:g.value.split('/').at(-1),grammarFile:g.value,sampleFile:s.value,filename,extension,grammar:'',sample:''});
    });
    const g = field($('fields'),'Grammar',grammars[0],grammars);
    const s = field($('fields'),'Sample',samples[0],samples);
  };
  $('upload').onchange = async e => {
    const files = Array.from(e.target.files);
    e.target.value = '';
    const grammar = files.find(f => f.name.endsWith('.fgram'));
    const sample = files.find(f => f !== grammar);
    if (!grammar || files.length > 2 || files.some(f => f.size > 524288)) return notify('Select a .fgram and optionally a sample, up to 512 KB each.');
    project(grammar.name.slice(0,-6),await grammar.text(),sample ? await sample.text() : '',sample?.name || 'example.demo',grammar.name);
  };
  $('sample').oninput = () => send('edit',{slot:1,before:root.host.dataset.sample,text:$('sample').value,line:1,column:1});
  $('settings').onclick = () => create(true);
  $('source').onclick = () => reveal(1);
  $('generated').onclick = () => reveal(2);
  $('projects').onchange = e => select(e.target.value);
  $('open').onclick = () => $('upload').click();
  $('new').onclick = () => create();
  $('cancel').onclick = () => dialog.close();
  for (const id of ['design','split','classic','undo','redo']) $(id).onclick = () => send(id,{slot:0});
  root.querySelectorAll('[data-tab]').forEach(node => node.onclick = () => inspect(node.dataset.tab));
  $('copy').onclick = async () => {
    try { await navigator.clipboard.writeText(result.froglet); notify('Froglet copied'); }
    catch { notify('Clipboard unavailable'); }
  };
  $('download').onclick = () => download(draft.filename+'.flet',new Blob([result.froglet],{type:'text/plain'}));
  $('export').onclick = async () => {
    try {
      const data = {...draft,archive:true};
      const response = await process(data);
      if (!response.archive) return notify('Fix the problems before exporting.');
      downloadZip(data.filename+'-'+data.extension,response.archive);
    } catch (e) { notify(e.message); }
  };
  surface.addEventListener('keydown',e => {
    if (e.ctrlKey && e.key === 'Enter') refresh();
    if (e.ctrlKey && e.key.toLowerCase() === 'z' && !['INPUT','TEXTAREA'].includes(e.target.tagName)) {
      e.preventDefault();
      send(e.shiftKey ? 'redo' : 'undo',{slot:0});
    }
  });
  return {start,create,changed,refresh,error,layout(full) {
    surface.classList.toggle('compact',!full);
    $('design').setAttribute('aria-pressed',full);
    $('split').setAttribute('aria-pressed',!full);
  }};
}
