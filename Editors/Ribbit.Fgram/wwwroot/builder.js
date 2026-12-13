import {el,button,field,downloadZip} from './view.js';
import {examples,fromText,part,flatten,printSample,compileShape,fresh} from './shapes.js';

const paths={
  back:'M19 12H5m7-7-7 7 7 7', undo:'M9 5 3 11l6 6M3 11h11a6 6 0 0 1 6 6v2',redo:'m15 5 6 6-6 6m6-6H10a6 6 0 0 0-6 6v2',
  plus:'M12 5v14M5 12h14',copy:'M9 8h11v13H9zM5 16H3V3h11v2',
  trash:'M4 6h16M9 6V3h6v3m-9 0 1 15h10l1-15M10 10v7m4-7v7',
  up:'m5 14 7-7 7 7',down:'m5 10 7 7 7-7',layers:'m3 8 9-5 9 5-9 5zM3 12l9 5 9-5M3 16l9 5 9-5',
  play:'M6 4v16l14-8z', close:'M6 6l12 12M6 18 18 6', code:'m7 7-5 5 5 5m10-10 5 5-5 5M14 4l-4 16',
  grip:'M9 6h.1M15 6h.1M9 12h.1M15 12h.1M9 18h.1M15 18h.1'
};
function icon(key) {
  const node=document.createElementNS('http://www.w3.org/2000/svg','svg');
  node.setAttribute('viewBox','0 0 24 24');
  node.setAttribute('aria-hidden','true');
  const path=document.createElementNS(node.namespaceURI,'path');
  path.setAttribute('d',paths[key]);
  node.append(path);
  return node;
}
function tool(key,text,action,show=false) {
  const b=button(show?text:'',action);
  b.title=text;
  b.setAttribute('aria-label',text);
  b.prepend(icon(key));
  return b;
}

export function builder(root,process,create,extend,fr,existing) {
  const tr=(en,french)=>fr?french:en;
  const page=el('div',undefined,'builder studio');
  page.innerHTML=`
    <div class="st-head"><div class="st-name"></div><div class="st-controls"></div>
      <span class="space"></span><button id="extend"></button><button class="primary" id="finish"></button>
    </div>
    <div class="st-body">
      <aside class="st-library"><h3></h3><div class="st-elements"></div><div class="st-presets"></div></aside>
      <div class="st-middle">
        <div class="st-tabs"></div>
        <div class="st-board">
          <div class="st-paper"><div class="st-caption"></div><div class="st-structure"></div></div>
          <div class="st-hint"></div>
        </div>
        <div class="st-test">
          <div class="st-run"></div>
          <div class="st-results"><textarea id="trial" spellcheck="false"></textarea><pre></pre></div>
        </div>
      </div>
      <aside class="st-inspector"><div class="st-edit"></div><div class="st-tree"></div></aside>
    </div>`;
  root.append(page);
  const get=sel=>page.querySelector(sel);
  const labels=[tr('Character','Personnage'),tr('Call','Appel'),tr('Assignment','Affectation'),tr('Sentence','Phrase'),tr('Blank','Vide')];
  const library={
    literal:['if',tr('Keyword','Mot-clé'),'spawn'],symbol:['≠',tr('Symbol','Symbole'),'='],choice:['a|b',tr('Choice','Choix'),'fire'],
    WORD:['Aa',tr('Identifier','Identifiant'),'ruby','item'],TEXT:['“ ”',tr('Text','Texte'),'Milo','title'],
    NUMBER:['123',tr('Integer','Nombre'),'5','count'],group:['{ }',tr('Block','Bloc'),'{}'],
    args:['( )',tr('Parentheses','Parenthèses'),'()'],list:['[ ]',tr('Brackets','Crochets'),'[]'],
    row:['↵',tr('Line','Ligne'),'']
  };
  const make=i=>({title:labels[i],nodes:examples[i]()});
  const storage='ribbit.canvas.2:'+location.pathname;
  let state=existing?structuredClone(existing):{title:'Realm',forms:[make(0)],active:0};
  let saved,dirty=false;
  try {saved=JSON.parse(localStorage.getItem(storage));} catch {}
  const form=()=>state.forms[state.active];
  let selected=form().nodes[2]?.children?.[0]?.children?.at(-1)?.key || form().nodes[0]?.key;
  let target=null,drag=null,mode='froglet',timer,revision=0,ready,zoom=100;
  const undo=[],redo=[];
  const name=el('input'),trial=get('#trial'),output=get('.st-results pre'),finish=get('#finish');
  const bar=get('.st-controls'),tools=get('.st-head'),run=get('.st-run');
  const status=el('span',undefined,'st-status');
  status.setAttribute('role','status');
  const leave=tool('back',tr('Back','Retour'),()=>{clearTimeout(timer);page.remove();});
  leave.id='leave';
  tools.prepend(leave);
  name.maxLength=30;
  name.placeholder=tr('Language name','Nom du langage');
  name.setAttribute('aria-label',name.placeholder);
  const suffix=el('span');
  get('.st-name').append(name,suffix);
  const previous=tool('undo',tr('Undo','Annuler'),()=>history(undo,redo));
  const next=tool('redo',tr('Redo','Rétablir'),()=>history(redo,undo));
  bar.append(previous,next);
  if (!existing && saved?.forms?.length && JSON.stringify(saved)!==JSON.stringify(state)) {
    const resume=button(tr('Resume ','Reprendre ')+saved.title,()=>{
      record();state=structuredClone(saved);selected=null;resume.remove();render();
    },'st-resume');
    bar.append(resume);
  }
  get('#extend').textContent=tr('Extend Froglet','Étendre Froglet');
  get('#extend').onclick=extend;
  finish.textContent=tr('Try language','Essayer le langage');
  const save=button(tr('Export ↓','Exporter ↓'),async()=>{
    if (!ready) return;
    const seq=revision;
    const {id,grammar}=ready;
    try {
      const data=await process({grammar,extension:id,filename:'example',sample:trial.value,archive:true});
      if (seq!==revision || !page.isConnected) return;
      if (!data.archive) throw new Error(data.issues[0]?.message);
      downloadZip(id,data.archive);
    } catch (e) {output.textContent=e.message;}
  });
  save.id='save-design';
  finish.before(save);
  finish.onclick=()=>{
    if (!ready) return;
    const {id,grammar}=ready;
    page.remove();
    create(state.title.trim(),grammar,trial.value,'example.'+id,id+'.fgram',true,structuredClone(state));
  };
  const snapshot=()=>structuredClone({state,selected});
  function record() {
    dirty=true;
    undo.push(snapshot());
    if (undo.length>80) undo.shift();
    redo.length=0;
  }
  function history(from,to) {
    if (!from.length) return;
    dirty=true;
    to.push(snapshot());
    ({state,selected}=from.pop());
    render();
  }
  function locate(key,nodes=form().nodes) {
    for (const [i,n] of nodes.entries()) {
      if (n.key===key) return {n,nodes,i};
      const found=n.children && locate(key,n.children);
      if (found) return found;
    }
  }
  const kind=n=>n.kind==='group'?({'()':'args','[]':'list','{}':'group'})[n.value]:n.kind;
  const label=n=>n.name||n.value||library[n.kind][1];
  function unique(base,used) {
    let v=base,i=2;
    while(used.has(v)) v=base+i++;
    used.add(v);
    return v;
  }
  function instantiate(type) {
    const [,,value,key]=library[type];
    const group=['group','list','args'].includes(type);
    const node=part(group?'group':type,value,key,group||type==='row'?[]:undefined);
    if (type==='choice') node.options='fire, water, earth';
    return node;
  }
  function insert(payload,dest,index) {
    const old=payload.key && locate(payload.key);
    if (old && (old.n.children===dest || flatten(old.n.children||[]).some(n=>n.children===dest))) return;
    const node=old?old.n:payload.copy?structuredClone(payload.copy):instantiate(payload.type);
    if (!old) {
      const used=new Set(flatten(form().nodes).map(x=>x.name));
      for (const n of flatten([node])) {
        n.key=fresh();
        if (n.name) n.name=unique(n.name,used);
      }
    }
    record();
    if (old) {
      old.nodes.splice(old.i,1);
      if (dest===old.nodes && old.i<index) index--;
    }
    dest.splice(index,0,node);
    selected=node.key;
    render();
  }
  function add(type) {
    const hit=locate(selected);
    if (hit?.n.children) insert({type},hit.n.children,hit.n.children.length);
    else if (hit) insert({type},hit.nodes,hit.i+1);
    else insert({type},form().nodes,form().nodes.length);
  }
  function remove() {
    const hit=locate(selected);
    if (!hit) return;
    record();
    hit.nodes.splice(hit.i,1);
    selected=(hit.nodes[hit.i]||hit.nodes.at(-1))?.key;
    render();
  }
  function move(delta) {
    const hit=locate(selected);
    if (!hit || !hit.nodes[hit.i+delta]) return;
    insert({key:selected},hit.nodes,hit.i+(delta<0?-1:2));
  }
  function duplicate() {
    const hit=locate(selected);
    if (hit) insert({copy:hit.n},hit.nodes,hit.i+1);
  }
  function select(key) {
    selected=key;
    for (const b of page.querySelectorAll('[data-key]')) b.setAttribute('aria-pressed',b.dataset.key===key);
    inspect();
  }
  function clearDrag() {
    target?.classList.remove('st-over');
    target=null;
    drag=null;
    page.classList.remove('st-dragging');
  }
  function draggable(node,payload) {
    node.draggable=true;
    node.ondragstart=e=>{
      e.stopPropagation();
      drag=payload;
      e.dataTransfer.effectAllowed=payload.key?'move':'copy';
      e.dataTransfer.setData('text/plain',node.textContent);
      page.classList.add('st-dragging');
    };
    node.ondragend=clearDrag;
  }
  function accept(node,dest,index) {
    node.ondragover=e=>{
      if (!drag) return;
      e.preventDefault();e.stopPropagation();
      if (target!==node) {
        target?.classList.remove('st-over');
        target=node;
        node.classList.add('st-over');
      }
    };
    node.ondrop=e=>{
      if (!drag) return;
      e.preventDefault();e.stopPropagation();
      const item=drag;
      clearDrag();
      insert(item,dest,index);
    };
  }
  const palette=get('.st-elements');
  get('.st-library h3').textContent=tr('Building blocks','Briques');
  for (const [type,[glyph,text]] of Object.entries(library)) {
    if (type==='WORD' || type==='group') palette.append(el('hr'));
    const b=button('',()=>add(type),'st-tool st-'+type);
    b.dataset.type=type;
    b.append(el('code',glyph),el('span',text),icon('grip'));
    draggable(b,{type});
    palette.append(b);
  }
  const templates=get('.st-presets');
  const pick=field(templates,tr('Templates','Modèles'),'',labels.map((v,i)=>[i,v]));
  pick.value='0';
  templates.append(button(tr('Use template','Utiliser ce modèle'),()=>{
    record();state.forms[state.active]=make(Number(pick.value));selected=form().nodes[0]?.key;render();
  }),button(tr('From an example…','Depuis un exemple…'),importExample));
  function importExample() {
    const modal=el('dialog',undefined,'st-import');
    const one=el('textarea'),two=el('textarea'),note=el('div','','bad');
    one.placeholder='give("ruby", 2)';
    two.placeholder='give("potion", 5)';
    for (const text of [one,two]) text.maxLength=4000;
    modal.append(el('h3',tr('Build from examples','Construire à partir d’exemples')),
      el('label',tr('Example','Exemple')),one,el('label',tr('Variation (optional)','Variante (facultative)')),two,note,
      button(tr('Cancel','Annuler'),()=>modal.close()),button(tr('Use in this form','Remplacer la forme'),()=>{
        try {
          const nodes=fromText(one.value,two.value,tr);
          record();form().nodes=nodes;selected=nodes[0].key;render();modal.close();
        } catch(e) {note.textContent=e.message;}
      },'primary'));
    modal.onclose=()=>modal.remove();
    page.append(modal);modal.showModal();
  }
  function tabs() {
    const bar=get('.st-tabs');
    bar.replaceChildren();
    state.forms.forEach((s,i)=>{
      const b=button(s.title||'…',()=>{
        state.active=i;selected=form().nodes[0]?.key;render();
      });
      b.prepend(icon('layers'));
      b.setAttribute('aria-pressed',i===state.active);
      bar.append(b);
    });
    const plus=tool('plus',tr('Add form','Ajouter une forme'),()=>{
      record();
      state.active=state.forms.length;
      state.forms.push({title:tr('Form ','Forme ')+(state.forms.length+1),nodes:[]});
      selected=null;render();
      get('.st-caption input').select();
    },true);
    plus.id='new-form';
    bar.append(plus);
    const caption=get('.st-caption');
    const title=el('input');
    title.maxLength=24;
    title.setAttribute('aria-label',tr('Form name','Nom de la forme'));
    title.value=form().title;
    bind(title,v=>{form().title=v;bar.children[state.active].lastChild.textContent=v||'…';});
    caption.replaceChildren(icon('layers'),title,el('span','','space'));
    if (state.forms.length>1) caption.append(tool('trash',tr('Remove this form','Supprimer la forme'),()=>{
      record();state.forms.splice(state.active,1);state.active=Math.max(0,state.active-1);selected=null;render();
    }));
    const scale=button(zoom+'%',()=>{zoom=100;resize();});
    function resize() {
      scale.textContent=zoom+'%';
      get('.st-structure').style.fontSize=zoom/100+'em';
    }
    caption.append(button('−',()=>{zoom=Math.max(65,zoom-10);resize();}),scale,button('+',()=>{zoom=Math.min(155,zoom+10);resize();}));
    resize();
  }
  function draw() {
    const tree=get('.st-tree');
    tree.replaceChildren(el('h3',tr('Layers','Calques')));
    function show(nodes,depth) {
      const strip=el('div',undefined,'st-strip');
      const socket=i=>{
        const slot=el('span',undefined,'st-slot');
        slot.dataset.index=i;
        accept(slot,nodes,i);
        return slot;
      };
      for (const [i,n] of nodes.entries()) {
        const type=kind(n);
        const layer=button('',()=>select(n.key),'st-layer st-'+type);
        layer.style.paddingLeft=8+depth*15+'px';
        layer.dataset.key=n.key;
        layer.append(el('code',library[type][0]),el('span',label(n)));
        tree.append(layer);
        draggable(layer,{key:n.key});
        const tile=button('',()=>select(n.key),'st-tile st-'+type);
        tile.dataset.key=n.key;
        tile.title=library[type][1];
        tile.setAttribute('aria-label',tile.title+' '+label(n));
        tile.append(icon('grip'));
        if (n.name) tile.append(el('small',n.name));
        tile.append(el('code',n.kind==='TEXT'?'"'+n.value+'"':n.value||'↵'));
        tile.ondblclick=()=>get('.st-edit input')?.select();
        draggable(tile,{key:n.key});
        accept(tile,n.children||nodes,n.children?n.children.length:i+1);
        const before=socket(i);
        if (n.kind==='row' || type==='group') before.classList.add('st-break');
        strip.append(before);
        if (n.children) {
          const frame=el('div',undefined,'st-frame st-'+type);
          frame.append(tile,show(n.children,depth+1));
          accept(frame,n.children,n.children.length);
          strip.append(frame);
        } else strip.append(tile);
      }
      const end=socket(nodes.length);
      end.classList.add('st-end');
      if (nodes.length && ['row','group'].includes(kind(nodes.at(-1)))) end.classList.add('st-break');
      if (!nodes.length) {
        end.textContent=tr('Drop elements here','Dépose tes briques ici');
        end.classList.add('st-empty');
      }
      strip.append(end);
      accept(strip,nodes,nodes.length);
      return strip;
    }
    get('.st-structure').replaceChildren(show(form().nodes,0));
    for (const b of page.querySelectorAll('[data-key]')) b.setAttribute('aria-pressed',b.dataset.key===selected);
  }
  function bind(input,write,redraw=false) {
    let editing=false;
    input.onblur=()=>{editing=false;};
    input.oninput=()=>{
      if (!editing) record();
      editing=true;
      write(input.value);
      if (redraw) draw();
      check(true);
    };
  }
  function inspect() {
    const panel=get('.st-edit');
    panel.replaceChildren(el('h3',tr('Properties','Propriétés')));
    const hit=locate(selected);
    if (!hit) {
      panel.append(el('p',tr('Select a block to customize it.','Sélectionne une brique pour la modifier.')));
      return;
    }
    const {n,nodes,i}=hit, type=kind(n);
    const heading=el('div',undefined,'st-selected st-'+type);
    heading.append(el('code',library[type][0]),el('strong',library[type][1]));
    panel.append(heading);
    const input=(title,key)=>{
      const text=field(panel,title,n[key]);
      text.maxLength=50;
      text.dataset.prop=key;
      bind(text,v=>n[key]=v,true);
    };
    if (n.kind==='choice') {
      const options=field(panel,tr('Words separated by commas','Mots séparés par des virgules'),n.options);
      const pick=field(panel,tr('Example','Exemple'),n.value,[]);
      function choices(v) {
        n.options=v;
        const words=[...new Set(v.split(',').map(s=>s.trim()).filter(Boolean))];
        pick.replaceChildren(...words.map(s=>new Option(s,s)));
        if (!words.includes(n.value)) n.value=words[0]||'';
        pick.value=n.value;
      }
      choices(n.options);
      bind(options,choices,true);
      pick.onchange=()=>{record();n.value=pick.value;render();};
    } else if (n.kind==='group') {
      const pair=field(panel,tr('Delimiters','Délimiteurs'),n.value,['{}','()','[]']);
      pair.onchange=()=>{record();n.value=pair.value;render();};
    } else if (n.kind!=='row') {
      const select=field(panel,tr('Kind','Type'),type,['literal','symbol','WORD','TEXT','NUMBER'].map(k=>[k,library[k][1]]));
      select.onchange=()=>{
        record();
        const replacement=instantiate(select.value);
        if (!replacement.name) n.name='';
        else if (!n.name) n.name=unique(replacement.name,new Set(flatten(form().nodes).map(x=>x.name)));
        n.kind=replacement.kind;
        if ((n.kind==='NUMBER' && !/^\d+$/.test(n.value)) ||
            (n.kind==='WORD' && !/^[\p{L}_][\p{L}\p{M}0-9_]*$/u.test(n.value))) n.value=replacement.value;
        render();
      };
      if (n.name || ['WORD','NUMBER','TEXT'].includes(type)) input(tr('Exported name','Nom exporté'),'name');
      input(n.name?tr('Example value','Valeur d’exemple'):tr('Literal','Valeur fixe'),'value');
    }
    const actions=el('div',undefined,'st-actions');
    const up=tool('up',tr('Move earlier','Déplacer avant'),()=>move(-1));
    const down=tool('down',tr('Move later','Déplacer après'),()=>move(1));
    up.disabled=i===0;down.disabled=i===nodes.length-1;
    actions.append(up,down,tool('copy',tr('Duplicate','Dupliquer'),duplicate),tool('trash',tr('Delete','Supprimer'),remove));
    panel.append(actions);
  }
  get('.st-hint').textContent=tr('Drag to arrange. Click a block to edit it.','Glisse les briques pour les organiser. Clique pour les modifier.');
  const reset=button(tr('Reset','Réinitialiser'),()=>check(true));
  const resultTab=button('Froglet',()=>{mode='froglet';check(false);});
  const grammarTab=button('.fgram',()=>{mode='grammar';check(false);});
  run.append(icon('play'),el('strong',tr('Playground','Essai')),reset,status,el('span','','space'),resultTab,grammarTab);
  trial.setAttribute('aria-label',tr('Test your syntax','Teste ta syntaxe'));
  trial.oninput=()=>check(false);
  bind(name,v=>state.title=v);
  function check(reset) {
    const seq=++revision;
    clearTimeout(timer);
    previous.disabled=!undo.length;next.disabled=!redo.length;
    ready=null;finish.disabled=save.disabled=true;
    if (reset) trial.value=printSample(form().nodes);
    resultTab.setAttribute('aria-pressed',mode==='froglet');
    grammarTab.setAttribute('aria-pressed',mode==='grammar');
    status.classList.remove('bad');status.textContent='…';
    output.textContent='';suffix.textContent='';
    function fail(message) {
      status.textContent=tr('Check syntax','À corriger');
      status.classList.add('bad');
      output.textContent=message;
    }
    try {
      const {id,grammar,literals}=compileShape(state,tr);
      suffix.textContent='.'+id;
      if (mode==='grammar') output.textContent=grammar;
      timer=setTimeout(async()=>{
        try {
          const samples=state.forms.map((f,i)=>i===state.active?trial.value:printSample(f.nodes));
          for (const [i,sample] of samples.entries()) {
            const result=await process({grammar,sample,extension:id,filename:'example'});
            if (seq!==revision || !page.isConnected) return;
            if (result.issues.length) {
              const d=result.issues[0];
              const detail=d.message.replace(/\bFIXED\d+\b/g,key=>literals.has(key)?'“'+literals.get(key)+'”':key);
              return fail(state.forms[i].title+' · '+d.line+':'+d.column+'  '+detail);
            }
            if (i===state.active && mode==='froglet') output.textContent=result.froglet.trim();
          }
          ready={id,grammar};
          status.textContent=tr('Valid','Valide');
          finish.disabled=save.disabled=false;
          if (dirty) {
            try { localStorage.setItem(storage,JSON.stringify(state)); } catch {}
          }
        } catch(e) {if (seq===revision) fail(e.message);}
      },110);
    } catch(e) {fail(e.message);}
  }
  function render() {
    name.value=state.title;
    tabs();draw();inspect();check(true);
  }
  page.onkeydown=e=>{
    if (page.querySelector('dialog[open]')) return;
    e.stopPropagation();
    if (['INPUT','TEXTAREA','SELECT'].includes(e.target.tagName)) return;
    const cmd=e.ctrlKey||e.metaKey;
    if (cmd && e.key.toLowerCase()==='z') history(...(e.shiftKey?[redo,undo]:[undo,redo]));
    else if (cmd && e.key.toLowerCase()==='y') history(redo,undo);
    else if (cmd && e.key.toLowerCase()==='d') duplicate();
    else if (e.key==='Delete') remove();
    else if (e.altKey && e.key==='ArrowLeft') move(-1);
    else if (e.altKey && e.key==='ArrowRight') move(1);
    else return;
    e.preventDefault();
  };
  render();
}
