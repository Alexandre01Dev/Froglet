'use strict';
const $ = id => document.getElementById(id);
const panes = ['grammar', 'sample', 'output'];
const tabs = ['tokens', 'suggestions', 'links', 'issues'];
const ready = new Set();
const projects = new Map();
const storage = 'ribbit.languages.v1';
let current, draft, result = {}, active = 'tokens', revision = 0, timer, toastTimer;

function notify(message) {
  $('toast').textContent = message;
  $('toast').hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => $('toast').hidden = true, 4300);
}

function persist() {
  try {
    localStorage.setItem(storage, JSON.stringify({ current, projects: [...projects] }));
    $('persistence').textContent = 'Saved in this browser';
  } catch {
    $('persistence').textContent = 'Storage unavailable · export to save';
  }
}

function send(pane, message) {
  if (ready.has(pane)) $(pane).contentWindow.postMessage({
    froglet: 'message', channel: 'ribbit', payload: JSON.stringify(message)
  }, location.origin);
}

function openEditor(pane) {
  if (!draft) return;
  const path = $({grammar: 'gname', sample: 'sname', output: 'fname'}[pane]).textContent;
  send(pane, {op: 'open', path, language: 'froglet', text: pane === 'output' ? result.froglet ?? '' : draft[pane],
    theme: 'dark', locale: 'en', minimap: false, chrome: false, readOnly: pane === 'output',
    colors: JSON.stringify({'editor.background':'#11161e', 'editor.foreground':'#dfe8f4',
      'editor.lineHighlightBackground':'#18212c', 'editor.wordHighlightBackground':'#273445',
      'editorLineNumber.foreground':'#64778d', 'editorCursor.foreground':'#79e8b3'})});
  diagnostics(pane);
}

function diagnostics(pane) {
  const items = (result.issues || []).filter(x => x.pane === pane).map(x => ({...x, severity: 'error', source: 'Froglet'}));
  send(pane, {op: 'diagnostics', items});
}

window.addEventListener('message', e => {
  if (e.origin !== location.origin || e.data?.froglet !== 'send' || e.data.channel !== 'ribbit') return;
  const pane = panes.find(p => $(p).contentWindow === e.source);
  if (!pane) return;
  const {op, text} = JSON.parse(e.data.payload);
  if (op === 'ready') {
    ready.add(pane);
    openEditor(pane);
  } else if (draft && op === 'change' && pane !== 'output' && text !== draft[pane]) {
    draft[pane] = text;
    schedule(150);
  } else if (draft && (op === 'run' || op === 'save')) schedule();
});

function select(id) {
  document.querySelectorAll('[data-startup]').forEach(button => button.disabled = false);
  current = id;
  draft = projects.get(id).draft;
  $('projects').replaceChildren(...Array.from(projects, ([key, p]) => new Option(p.title, key)));
  $('projects').value = current;
  $('gname').textContent = projects.get(id).grammarFile;
  $('sname').textContent = draft.filename + '.' + draft.extension;
  $('fname').textContent = draft.filename + '.flet';
  result = {};
  active = 'tokens';
  panes.forEach(openEditor);
  schedule();
}

function create(title, grammarFile, data) {
  const key = crypto.randomUUID();
  projects.set(key, { title, grammarFile, original: {...data}, draft: data });
  select(key);
}

function post(url, data) {
  return fetch(url, {method: 'POST', headers: {'Content-Type': 'application/json'}, body: JSON.stringify(data)});
}

function schedule(delay = 0, cursor = null) {
  const version = ++revision;
  persist();
  clearTimeout(timer);
  $('status').className = '';
  $('status').textContent = 'Checking…';
  $('export').disabled = $('save').disabled = $('copy').disabled = true;
  timer = setTimeout(async () => {
    try {
      const response = await post('/preview', {...draft, cursor});
      if (!response.ok) throw new Error('Preview failed (' + response.status + ')');
      const data = await response.json();
      if (version === revision) display(data);
    } catch (e) {
      if (version === revision) display({ issues: [{pane:'studio', code:'ERROR', message:e.message}] });
    }
  }, delay);
}

function display(data) {
  const previous = result;
  result = data;
  if (previous.froglet !== data.froglet) openEditor('output');
  panes.forEach(diagnostics);
  const errors = data.issues.length;
  $('status').className = errors ? 'error' : '';
  $('status').textContent = errors ? errors + (errors === 1 ? ' problem' : ' problems') : '✓  Syntax valid';
  $('export').disabled = $('save').disabled = $('copy').disabled = errors > 0 || data.froglet == null;
  $('issues').classList.toggle('error', errors > 0);
  $('summary').textContent = data.id ? data.id + '   ·   Start ' + data.start + '   ·   ' + data.rules.length + ' rules' : '';
  inspect(active === 'suggestions' && data.cursor ? active : errors ? 'issues' : active === 'issues' ? 'tokens' : active);
}

function reveal(pane, pos) {
  send(pane, {op:'reveal', line:pos.line, column:pos.column});
  send(pane, {op:'focus'});
}

function inspect(tab) {
  active = tab;
  for (const id of tabs) {
    $(id).setAttribute('aria-pressed', id === tab);
    $(id).querySelector('span').textContent = result[id]?.length ?? 0;
  }
  const area = $('inspector');
  area.replaceChildren();
  function item(text, caption, style, action) {
    const button = document.createElement('button');
    const label = document.createElement('small');
    const code = document.createElement('span');
    label.textContent = caption;
    code.textContent = text;
    if (style === 'problem') button.className = style;
    else code.className = style || '';
    button.append(label, code);
    button.onclick = action;
    area.append(button);
  }
  if (tab === 'suggestions' && result.cursor) {
    const position = document.createElement('select');
    position.setAttribute('aria-label', 'Test completion position');
    position.add(new Option('End of sample', ''));
    for (const token of result.tokens) {
      const prefix = token.pos.line + ':' + token.pos.column + '  ';
      const selected = token.pos.line === result.cursor.line && token.pos.column === result.cursor.column;
      position.add(new Option(prefix + token.text, token.offset, false, selected));
    }
    position.onchange = () => schedule(0, position.value === '' ? null : Number(position.value));
    const expected = document.createElement('span');
    expected.textContent = 'Expected   ' + (result.expected.join('  ·  ') || '—');
    const row = document.createElement('div');
    row.className = 'completion-row';
    row.append(position, expected);
    area.append(row);
  }
  for (const entry of result[tab] || []) {
    if (tab === 'tokens') {
      item(entry.text, entry.name, entry.semanticType, () => reveal('sample', entry.pos));
    } else if (tab === 'suggestions') {
      item(entry.label, entry.detail || 'Literal', 'keyword', async () => {
        try { await navigator.clipboard.writeText(entry.label); notify('Suggestion copied'); }
        catch { notify('Clipboard unavailable'); }
      });
    } else if (tab === 'links') {
      const {from, to} = entry;
      item(entry.text, from.line + ':' + from.column + ' → ' + to.line + ':' + to.column, 'variable', () => {
        reveal('output', to);
        reveal('sample', from);
      });
    } else {
      const where = entry.line ? ' · ' + entry.line + ':' + entry.column : '';
      item(entry.message, entry.code + ' · ' + entry.pane + where, 'problem',
        () => entry.pane === 'settings' ? settings(false) : reveal(entry.pane, entry));
    }
  }
  if (!area.childElementCount) area.textContent = {issues:'No syntax problems.', tokens:'No tokens to inspect.', links:'No verbatim source ranges.', suggestions:'Fix the grammar to try completions.'}[tab];
}
for (const tab of tabs) $(tab).onclick = () => inspect(tab);
$('projects').onchange = e => select(e.target.value);
$('reset').onclick = () => {
  if (!confirm('Restore the original grammar and sample? Your edits to this workspace will be lost.')) return;
  const project = projects.get(current);
  project.draft = {...project.original};
  select(current);
};

function download(blob, name) {
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = name;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 2000);
}
$('export').onclick = async () => {
  try {
    // Allow the embed's debounced change event to reach the host before taking a snapshot.
    await new Promise(resolve => setTimeout(resolve, 160));
    if ($('export').disabled) return notify('Wait for a valid preview before exporting.');
    const data = {...draft};
    const response = await post('/export', data);
    if (!response.ok) throw new Error('Export failed. Check the Problems panel.');
    download(await response.blob(), data.filename + '-' + data.extension + '.zip');
  } catch (e) { notify(e.message); }
};
$('copy').onclick = async () => {
  try { await navigator.clipboard.writeText(result.froglet); notify('Froglet copied'); }
  catch { notify('Clipboard unavailable. Use Download Froglet.'); }
};
$('save').onclick = () => download(new Blob([result.froglet], { type:'text/plain' }), $('fname').textContent);

const dialog = document.querySelector('dialog');
function settings(isNew) {
  $('name').disabled = !isNew;
  $('name').value = '';
  $('base').value = isNew ? 'example' : draft.filename;
  $('ext').value = isNew ? '' : draft.extension;
  dialog.querySelector('h2').textContent = isNew ? 'Create a language' : 'Sample file';
  $('confirm').textContent = isNew ? 'Create language' : 'Apply';
  dialog.showModal();
}
$('new').onclick = () => settings(true);
$('rename').onclick = () => settings(false);
$('cancel').onclick = () => dialog.close();
dialog.querySelector('form').onsubmit = e => {
  e.preventDefault();
  const filename = $('base').value, extension = $('ext').value, name = $('name').value;
  dialog.close();
  if ($('name').disabled) {
    Object.assign(draft, {filename, extension});
    select(current);
  } else {
    const grammar = starterGrammar.replace('language greetings', 'language ' + name);
    create(name, name + '.fgram', {filename, extension, grammar, sample: starterSample});
  }
};
$('open').onclick = () => $('files').click();
$('files').onchange = async e => {
  const files = Array.from(e.target.files);
  e.target.value = '';
  const grammar = files.find(f => f.name.endsWith('.fgram'));
  const sample = files.find(f => f !== grammar);
  if (!grammar || files.length > 2 || files.some(f => f.size > 524288))
    return notify('Choose one .fgram and optionally one sample file, up to 512 KB each.');
  const parts = sample?.name.split('.');
  try {
    create(grammar.name.slice(0, -6), grammar.name, {filename:parts?.[0] ?? 'example', extension:parts?.at(-1) ?? 'demo',
      grammar:await grammar.text(), sample:sample ? await sample.text() : ''});
  } catch { notify('Unable to read the selected files.'); }
};

for (const id of ['horizontal', 'vertical']) {
  const handle = $(id), horizontal = id === 'horizontal';
  const resize = value => document.documentElement.style.setProperty(horizontal ? '--left' : '--top', Math.min(75, Math.max(25, value)) + '%');
  handle.onpointerdown = e => handle.setPointerCapture(e.pointerId);
  handle.onpointermove = e => {
    if (!handle.hasPointerCapture(e.pointerId)) return;
    const rect = handle.parentElement.getBoundingClientRect();
    resize(100 * (horizontal ? (e.clientX - rect.left) / rect.width : (e.clientY - rect.top) / rect.height));
  };
  handle.onkeydown = e => {
    const direction = horizontal ? ['ArrowLeft','ArrowRight'] : ['ArrowUp','ArrowDown'];
    if (!direction.includes(e.key)) return;
    e.preventDefault();
    const rect = handle.parentElement.getBoundingClientRect(), pos = handle.getBoundingClientRect();
    resize(100 * (horizontal ? (pos.left - rect.left) / rect.width : (pos.top - rect.top) / rect.height) + (e.key === direction[0] ? -3 : 3));
  };
}

let starterGrammar, starterSample;
async function start() {
  for (const pane of panes) $(pane).src = '/ribbit/embed.html?theme=dark&minimap=0&chrome=0';
  [starterGrammar, starterSample] = await Promise.all([sample('greetings.fgram'), sample('example.hi')]);
  let saved;
  try { saved = JSON.parse(localStorage.getItem(storage)); } catch {}
  if (saved?.projects?.length) {
    for (const [k,p] of saved.projects) projects.set(k,p);
    select(saved.current);
    return;
  }
  async function sample(path) {
    const response = await fetch('/samples/' + path);
    if (!response.ok) throw new Error('Missing example ' + path);
    return (await response.text()).replaceAll('\r\n', '\n');
  }
  for (const [title,grammarFile,filename,extension] of [
    ['Loot tables','drops.fgram','rewards','loot'], ['Moss styles','styles.fgram','card','moss'], ['Mini C','minic.fgram','math','monc']
  ]) {
    const data = {filename, extension, grammar:await sample(grammarFile), sample:await sample(filename + '.' + extension)};
    projects.set(extension, {title,grammarFile,original:{...data},draft:data});
  }
  select('loot');
}
start().catch(e => notify(e.message));
