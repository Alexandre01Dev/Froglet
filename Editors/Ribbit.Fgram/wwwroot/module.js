import {el,button,field,downloadZip} from './view.js';

export function moduleEditor(surface,process,fr) {
  const tr = (en,french) => fr ? french : en;
  const page = el('div',undefined,'builder module');
  const body = el('div',undefined,'build-inner');
  const top = el('div',undefined,'build-head');
  const leave = button(tr('‹  Back','‹  Retour'),() => {
    clearTimeout(timer);
    page.remove();
    surface.querySelector('#extend')?.focus();
  });
  top.append(leave,el('span','','space'),el('span','Ribbit  /  Froglet'));
  const columns = el('div',undefined,'module-grid');
  const controls = el('div',undefined,'words');
  const preview = el('div',undefined,'module-source');
  const tabs = el('div',undefined,'row');
  const source = el('pre');
  source.tabIndex = 0;
  let files, revision = 0, timer, selected = 'main.flet';
  const key = 'ribbit.module.1:'+location.pathname;
  const names = ['model','system','component'];
  let initial = names;
  try {
    const saved = JSON.parse(localStorage.getItem(key));
    if (Array.isArray(saved) && saved.length === 3 && saved.every(x => typeof x === 'string')) initial = saved;
  } catch {}
  const inputs = [
    [tr('Class','Classe'),'class Inventory'],
    [tr('Class with an interface','Classe avec interface'),'class Checkout : System'],
    [tr('List field','Champ de type liste'),'List<Int> prices']
  ].map(([label,example],i) => {
    const input = field(controls,label,initial[i]);
    input.id = 'word-'+names[i];
    input.maxLength = 48;
    input.oninput = update;
    input.spellcheck = false;
    controls.append(el('code','→ '+example));
    return input;
  });
  controls.append(button(tr('Reset keywords','Rétablir les mots-clés'),() => {
    inputs.forEach((input,i) => input.value = names[i]);
    update();
  }));
  function render() {
    for (const tab of tabs.children) tab.setAttribute('aria-pressed',tab.dataset.file === selected);
    const text = files?.[selected] ?? '';
    source.replaceChildren();
    if (selected.endsWith('.flet') || selected.endsWith('.fletx')) {
      for (const token of text.split(/(<\/?[a-z][a-z0-9]*>|\b[A-Za-z_][A-Za-z_0-9]*\b)/g)) {
        if (token.startsWith('<')) source.append(el('span',token,'markup'));
        else if (words().includes(token)) source.append(el('strong',token));
        else source.append(token);
      }
    } else source.textContent = text;
  }
  for (const name of ['main.flet','web/app.fletx','project.pad','froglet-package.json']) {
    const tab = button(name.split('/').pop(),() => {selected=name;render();source.scrollTop=0;});
    tab.dataset.file = name;
    tabs.append(tab);
  }
  preview.append(tabs,source);
  columns.append(controls,preview);
  const footer = el('div',undefined,'launch');
  const status = el('span');
  status.setAttribute('role','status');
  const words = () => inputs.map(i => i.value.trim());
  const save = button(tr('Export module ↓','Exporter le module ↓'),async () => {
    const seq = revision;
    try {
      const result = await process({words:words(),archive:true});
      if (seq!==revision || !page.isConnected) return;
      if (!result.archive) throw new Error(result.problem);
      downloadZip('froglet-module',result.archive);
    } catch (e) {status.textContent = e.message;}
  },'primary');
  footer.append(status,save);
  body.append(top,el('h1',tr('Extend Froglet','Étendre Froglet')),
    el('p',tr('Choose the keywords for this module. Try them in both file types.',
      'Choisis les mots-clés du module et compare les deux fichiers.')),columns,footer);
  page.append(body);
  surface.append(page);
  function update() {
    const seq = ++revision;
    clearTimeout(timer);
    save.disabled = true;
    status.classList.remove('bad');
    status.textContent = tr('Checking main.flet…','Vérification de main.flet…');
    timer = setTimeout(async () => {
      try {
        const result = await process({words:words()});
        if (seq!==revision || !page.isConnected) return;
        files = result.files;
        render();
        if (result.problem === 'keywords') throw new Error(tr('Use three distinct identifiers.','Choisis trois identifiants distincts.'));
        if (result.problem) throw new Error(result.problem);
        try { localStorage.setItem(key,JSON.stringify(words())); } catch {}
        status.textContent = tr('✓  main.flet compiled','✓  main.flet compilé');
        save.disabled = false;
      } catch (e) {
        if (seq!==revision) return;
        status.textContent = e.message;
        status.classList.add('bad');
      }
    },160);
  }
  update();
  inputs[0].focus();
}
