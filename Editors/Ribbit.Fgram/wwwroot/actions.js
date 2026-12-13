import {el,button} from './view.js';

// The action identity is opaque to the picker. Labels, shortcuts and placement are presentation only.
const groups = [
  ['home','Essentials','Essentiels','M3 11 12 3l9 8v10h-6v-7H9v7H3z'],
  ['language','Languages','Langages','M4 5h5q3 0 3 4v6q0 4 3 4h5M4 19h2q3 0 3-4V9q0-4 4-4h7M17 2l3 3-3 3M17 16l3 3-3 3'],
  ['go','Navigate','Naviguer','M3 12 21 3l-8 18-2-8z'],
  ['write','Edit','Écrire','m4 16 13-13 4 4-13 13-5 1zM14 6l4 4'],
  ['view','Workspace','Espace de travail','M3 4h18v16H3zM10 4v16m0-7h11'],
  ['settings','Preferences','Préférences','M2 7h8m4 0h8M2 17h3m4 0h13M10 4h4v6h-4zM5 14h4v6H5z'],
  ['recent','Recent','Récentes','M3 11a9 9 0 1 1 2 7M3 5v6h6M12 7v5l4 3']
];
const essentials = ['fgram.new','fgram.show','workbench.action.quickOpen','actions.find','editor.action.rename','workbench.action.openSettings'];
function group(id) {
  if (id.startsWith('fgram.')) return 'language';
  if (/Settings|Theme|Locale|Keybindings|LanguageMode/.test(id)) return 'settings';
  if (/goto|Definition|References|navigate|quickOpen|find|marker/.test(id)) return 'go';
  if (/workbench|ribbit|Minimap|Zoom/.test(id)) return 'view';
  return 'write';
}

export function mountActions() {
  const host = document.getElementById('ribbit-actions');
  if (!host || host.shadowRoot) return;
  const root = host.attachShadow({mode:'open'});
  const sheet = el('link');
  sheet.rel = 'stylesheet';
  sheet.href = new URL('./actions.css',import.meta.url);
  const dialog = el('dialog');
  dialog.setAttribute('aria-labelledby','title');
  dialog.innerHTML = `<header><h2 id="title"></h2><button id="close" aria-label="Close">×</button></header>
    <div class="body"><nav></nav><section><input type="search" autocomplete="off" spellcheck="false">
    <div class="actions"></div></section></div><footer></footer>`;
  root.append(sheet,dialog);
  const input = dialog.querySelector('input');
  const results = dialog.querySelector('.actions');
  const nav = dialog.querySelector('nav');
  let category, recent=[], items=[], cursor, buttons, french;
  const tr = (en,fr) => french ? fr : en;
  function glyph(id) {
    const icon = document.createElementNS('http://www.w3.org/2000/svg','svg');
    icon.setAttribute('viewBox','0 0 24 24');
    const line = document.createElementNS(icon.namespaceURI,'path');
    line.setAttribute('d',groups.find(g => g[0]===id)[3]);
    icon.append(line);
    return icon;
  }
  function finish(id='') {
    if (id) recent = [id,...recent.filter(key=>key!==id)].slice(0,12);
    dialog.close();
    host.dataset.picked = id;
    host.dispatchEvent(new Event('ribbit-pick'));
  }
  function select(index) {
    if (!buttons.length) return;
    cursor = Math.max(0,Math.min(index,buttons.length-1));
    buttons.forEach((b,i) => b.classList.toggle('selected',i===cursor));
    input.setAttribute('aria-activedescendant',buttons[cursor].id);
    buttons[cursor].scrollIntoView({block:'nearest'});
  }
  const normalized = s => s.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g,'');
  function draw() {
    const query = normalized(input.value.trim());
    const list = query ? items.filter(action => query.split(/\s+/).every(word => action.words.includes(word)))
      : ['home','recent'].includes(category)
        ? (category==='home'?essentials:recent).map(id => items.find(a=>a.id===id)).filter(Boolean)
        : items.filter(action => action.group===category);
    for (const b of nav.children) b.setAttribute('aria-pressed',!query && b.dataset.group===category);
    results.classList.toggle('home',!query && category==='home');
    results.replaceChildren();
    buttons = list.map((item,i) => {
      const node = button('',() => finish(item.id),'tile '+item.group);
      node.id = 'action-'+i;
      node.dataset.action = item.id;
      const icons = {'fgram.new':'M12 5v14M5 12h14','actions.find':'M17 10a7 7 0 1 1-14 0 7 7 0 0 1 14 0M15 15l6 6','workbench.action.quickOpen':'M3 19V5h7l2 3h9v11z'};
      const symbol = glyph(item.group);
      if (Object.hasOwn(icons,item.id)) symbol.firstChild.setAttribute('d',icons[item.id]);
      node.append(symbol,el('span',item.label),el('kbd',item.key));
      node.onfocus = () => select(i);
      results.append(node);
      return node;
    });
    if (!buttons.length) results.append(el('p',query ? tr('Try a different word.','Essaie un autre mot.') :
      tr('Your recent actions will appear here.','Tes dernières actions apparaîtront ici.')));
    results.scrollTop = 0;
    select(0);
  }
  input.oninput = draw;
  dialog.oncancel = e => {e.preventDefault(); finish();};
  dialog.querySelector('#close').onclick = () => finish();
  dialog.addEventListener('keydown',e => {
    e.stopPropagation();
    if (e.target!==input) return;
    const columns = getComputedStyle(results).gridTemplateColumns.split(' ').length;
    if (e.key==='Enter') {e.preventDefault(); buttons[cursor]?.click();}
    const directions = {ArrowDown:columns,ArrowUp:-columns,ArrowRight:1,ArrowLeft:-1};
    if (e.key in directions && (!input.value || !['ArrowLeft','ArrowRight'].includes(e.key))) {
      e.preventDefault();
      select(cursor+directions[e.key]);
    }
  });
  new MutationObserver(() => {
    french = host.lang==='fr';
    const titles = {
      'fgram.new':tr('Create a language','Créer un langage'),
      'fgram.show':tr('Open the designer','Ouvrir le créateur'),
      'fgram.preview':tr('Refresh preview','Actualiser l’aperçu')
    };
    items = JSON.parse(host.dataset.items).filter(([id]) => id!=='workbench.action.showCommands').map(([id,title,key]) => {
      const label = Object.hasOwn(titles,id) ? titles[id] : title;
      return {id,label,key,group:group(id),words:normalized([label,title,key,...groups.find(g=>g[0]===group(id)).slice(1,3)].join(' '))};
    });
    nav.replaceChildren();
    for (const [id,en,fr] of groups) {
      const link = button(tr(en,fr),() => {category=id; input.value=''; draw(); input.focus();});
      link.dataset.group = id;
      link.prepend(glyph(id));
      nav.append(link);
    }
    category='home';
    dialog.querySelector('h2').textContent=tr('What would you like to do?', 'Que veux-tu faire ?');
    dialog.querySelector('footer').textContent=tr('Arrows to navigate     Enter to choose     Esc to close','Flèches pour naviguer     Entrée pour choisir     Échap pour fermer');
    input.placeholder = tr('Find an action by name','Cherche une action par son nom');
    input.setAttribute('aria-label',input.placeholder);
    input.value='';
    if (!dialog.open) dialog.showModal();
    draw();
    input.focus();
  }).observe(host,{attributes:true,attributeFilter:['data-items']});
  host.dataset.ready='true';
}
