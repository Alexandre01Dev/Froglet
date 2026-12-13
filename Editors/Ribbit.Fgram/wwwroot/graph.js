import {el,button,field} from './view.js';

export function createGraph($, edit, reveal, error, notify) {
  let grammar, data, rule, chosen, drag, state;
  const props = $('properties');
  const canvas = $('canvas');
  const surface = canvas.closest('.surface');
  function choose(name) {
    rule = data.rules.find(r => r.name === name);
    chosen = rule.branches.flat().find(b => b.label) || rule.branches[0][0];
    draw();
    if (!$('details').hidden && $('details').querySelector('textarea')) lower($('details'));
  }
  function update(result,text) {
    if (text === grammar && !!data === !!result.designer) return;
    data = result.designer;
    grammar = text;
    state = result;
    for (const id of ['rules','tokens','words','canvas','properties','rule']) $(id).replaceChildren();
    for (const id of ['rule','code','add','newRule','newToken']) $(id).disabled = !data;
    if (!data) {
      canvas.append(el('h3','Fix the grammar to resume visual editing'),
        el('p',result.issues[0]?.message),button('Open source',() => reveal(0,result.issues[0]),'primary'));
      return;
    }
    for (const r of data.rules) {
      $('rule').add(new Option(r.name,r.name));
      const b = button(r.name,() => choose(r.name),'entry');
      b.dataset.rule = r.name;
      b.prepend(el('span','◇','rule'));
      if (r.name === result.start) b.append(el('small','Start'));
      $('rules').append(b);
    }
    for (const t of data.tokens) {
      if (t.isKeyword) {
        $('words').append(button(t.literal,() => addBlock('literal',t.literal),'word'));
      } else {
        const b = button(t.name,() => tokenForm(t),'entry');
        b.prepend(el('span',t.skip?'∅':'T','token'));
        b.append(el('small',t.skip?'skip':t.semanticType || t.literal));
        $('tokens').append(b);
      }
    }
    const last = rule?.name;
    rule = data.rules.find(r => r.name===last) || data.rules.find(r => r.name!==result.start) || data.rules[0];
    const blocks = rule.branches.flat();
    chosen = blocks.find(b => b.start === chosen?.start) || blocks.find(b => b.label) || blocks[0];
    draw();
  }

  function draw() {
    $('rule').value = rule.name;
    for (const b of $('rules').children) b.setAttribute('aria-pressed', b.dataset.rule===rule.name);
    canvas.replaceChildren();
    const title = el('div',undefined,'route');
    title.append(button(state.start,() => choose(state.start)));
    if (rule.name!==state.start) title.append(el('span','›'),el('strong',rule.name));
    title.append(el('span','','space'),button('＋ Alternative',alternative));
    canvas.append(title);
    for (const [j,branch] of rule.branches.entries()) {
      if (j) canvas.append(el('div','or','or'));
      const rail = el('div',undefined,'rail');
      for (const [i,b] of branch.entries()) {
        const wrap = el('div',undefined,'step');
        const node = button('',() => {chosen=b; mark(); properties();},'node '+b.kind);
        node.dataset.offset = b.start;
        node.draggable = true;
        node.title = grammar.slice(b.start,b.end);
        node.ondragstart = e => {drag = b; e.dataTransfer.setData('text/plain',node.title);};
        node.ondragend = () => drag = null;
        node.ondragover = e => {if (branch.includes(drag)) e.preventDefault();};
        node.ondrop = e => {e.preventDefault(); if (branch.includes(drag)) move(branch,branch.indexOf(drag),i);};
        node.append(el('small', b.label || ({literal:'Keyword',token:'Token',rule:'Rule',group:'Group'})[b.kind]),
          el('strong', b.kind==='literal' ? '“'+b.value+'”' : b.value));
        if (b.repeat) node.append(el('b',b.repeat));
        wrap.append(node);
        rail.append(wrap);
      }
      const plus = button('＋',() => {chosen=branch.at(-1); addBlock();},'append');
      plus.title = 'Append a block';
      rail.append(plus);
      canvas.append(rail);
    }
    const note = el('div',undefined,'legend');
    for (const [k,v] of [['literal','Keyword'],['token','Token'],['rule','Rule']]) note.append(el('span',v,k));
    note.append(el('span','','space'),el('span','Drag to reorder'));
    canvas.append(note);
    mark();
    properties();
    surface.classList.remove('editing');
  }
  function mark() {
    for (const node of canvas.querySelectorAll('.node')) node.setAttribute('aria-pressed', Number(node.dataset.offset)===chosen?.start);
  }
  function form(title,show = true) {
    props.replaceChildren();
    $('propertyTitle').textContent = title;
    if (show) surface.classList.add('editing');
    error('');
  }
  function action(title,fn) { props.append(button(title,fn,'primary wide')); }
  function move(branch,from,to) {
    if (from===to || to<0 || to>=branch.length) return;
    const values = branch.map(b => grammar.slice(b.start,b.end));
    values.splice(to,0,values.splice(from,1)[0]);
    let text = grammar;
    for (let i=branch.length-1;i>=0;i--) {
      const b = branch[i];
      text = text.slice(0,b.start) + values[i] + text.slice(b.end);
    }
    const offset = branch[to].start + values.slice(0,to).reduce((n,v,i) => n+v.length-branch[i].end+branch[i].start,0);
    edit(text,offset,() => chosen={start:offset});
  }
  function patch(start,end,code,after) {
    edit(grammar.slice(0,start)+code+grammar.slice(end),start,after);
  }
  function properties(adding=false, preset, alternative=false) {
    if (!chosen) return;
    const b = chosen;
    const branch = rule.branches.find(list => list.includes(b));
    const i = branch.indexOf(b);
    form(adding ? alternative ? 'New alternative' : 'New block' : 'Block properties');
    if (!adding) {
      const group = el('div',undefined,'row');
      const back = button('←',() => move(branch,i,i-1));
      const next = button('→',() => move(branch,i,i+1));
      back.title = 'Move left'; next.title = 'Move right';
      back.disabled = i === 0;
      next.disabled = i === branch.length-1;
      const remove = button('Remove',() => patch(b.start,b.end,''),'danger');
      remove.disabled = branch.length===1;
      group.append(back,next,el('span','','space'),remove);
      props.append(group);
    }
    if (!adding && b.kind==='group') {
      props.append(el('pre',b.value),button('Edit group in Ribbit',() => reveal(0,{line:rule.line})));
      return;
    }
    const model = adding ? preset : b;
    const kind = field(props,'Kind',model.kind,[['literal','Keyword'],['token','Token'],['rule','Rule']]);
    const holder = el('div');
    props.append(holder);
    let value;
    function values() {
      holder.replaceChildren();
      const names = kind.value==='rule' ? data.rules.map(r=>r.name) :
        [...data.tokens.filter(t=>!t.skip && !t.isKeyword).map(t=>t.name),'EOF'];
      if (kind.value==='literal') value = field(holder,'Spelling',model.kind==='literal'?model.value:'');
      else {
        if (model.kind===kind.value && !names.includes(model.value)) names.push(model.value);
        value = field(holder,'Reference',model.kind===kind.value?model.value:names[0],names);
      }
    }
    values();
    kind.onchange = values;
    const label = field(props,'Capture name',model.label || '');
    label.placeholder = 'Optional';
    const repeat = field(props,'Repetition',model.repeat || '',[['','Exactly once'],['?','?   Optional'],['*','*   Zero or more'],['+','+   One or more']]);
    action(adding?'Insert block':'Apply changes',() => {
      const name = label.value.trim();
      if (name && !/^[a-zA-Z_][a-zA-Z_0-9]*$/.test(name)) return error('Enter a valid capture name.');
      if (!value.value) return error('Choose a reference or enter a spelling.');
      const literal = kind.value==='literal';
      const code = (name?name+':':'') + (literal?JSON.stringify(value.value):value.value) + repeat.value;
      const start = alternative ? rule.branches.at(-1).at(-1).end : adding ? b.end : b.start;
      const prefix = alternative?' / ':adding?' ':'';
      let text = grammar.slice(0,start)+prefix+code+grammar.slice(adding?start:b.end);
      let offset = start + prefix.length;
      if (literal && !data.tokens.some(t=>t.literal===value.value) && data.tokensEnd>=0) {
        const line = '    keywords '+JSON.stringify(value.value)+' as keyword\n';
        text = text.slice(0,data.tokensEnd)+line+text.slice(data.tokensEnd);
        if (data.tokensEnd < start) offset += line.length;
      }
      edit(text,offset,() => chosen={start:offset});
    });
    if (!adding && b.kind==='rule') props.append(button('Open '+b.value,() => choose(b.value),'wide'));
    if (!adding && b.kind==='token') {
      const t = data.tokens.find(t => t.name === b.value);
      if (t) props.append(button('Edit '+t.name+' token',() => tokenForm(t),'wide'));
    }
    if (adding) props.append(button('Cancel',draw,'wide'));
  }
  function addBlock(kind='token',value) {
    if (!data) return;
    properties(true,{kind,value:value || data.tokens.find(t=>!t.skip && !t.isKeyword)?.name || 'EOF'});
  }
  function alternative() { properties(true,{kind:'literal',value:''},true); }
  function tokenForm(token) {
    form(token?'Token definition':'New token');
    const name = field(props,'Name',token?.name || '');
    name.disabled = !!token;
    const raw = token ? grammar.slice(token.pattern.start,token.pattern.end) : '/[a-z]+/';
    const type = field(props,'Match',raw[0]==='/'?'pattern':'literal',[['pattern','Regular expression'],['literal','Literal text']]);
    const value = field(props,'Value',token?.literal ?? raw.slice(1,-1));
    action(token?'Update token':'Create token',() => {
      if (!/^[a-zA-Z][a-zA-Z_0-9]*$/.test(name.value)) return error('Enter a token name such as NUMBER.');
      const code = type.value==='literal'?JSON.stringify(value.value):'/'+value.value+'/';
      if (token) patch(token.pattern.start,token.pattern.end,code);
      else patch(data.tokensEnd,data.tokensEnd,'    token '+name.value+' = '+code+'\n');
    });
    if (token && !token.skip) props.append(button('Insert in '+rule.name,() => addBlock('token',token.name),'wide'));
  }
  $('newRule').onclick = () => {
    form('New rule');
    const name = field(props,'Rule name','');
    const choices = data.tokens.filter(t => !t.skip && !t.isKeyword).map(t => t.name);
    choices.push('EOF');
    const first = field(props,'First token',choices[0],choices);
    action('Create rule',() => {
      if (!/^[A-Z][a-zA-Z_0-9]*$/.test(name.value)) return error('Rule names start with an uppercase letter.');
      patch(data.rulesEnd,data.rulesEnd,'    '+name.value+' = '+first.value+'\n',() => rule={name:name.value});
    });
  };
  $('newToken').onclick = () => tokenForm();
  $('rule').onchange = e => choose(e.target.value);
  $('code').onclick = () => reveal(0,{line:rule.line});
  $('add').onclick = () => addBlock();
  $('dismiss').onclick = () => surface.classList.remove('editing');
  function lower(area) {
    area.replaceChildren();
    if (!rule?.template || !data) return area.append(el('p','Declare a lowering for this rule in the source.'));
    const span = rule.template;
    const input = el('textarea');
    input.value = grammar.slice(span.start,span.end);
    input.spellcheck = false;
    input.setAttribute('aria-label','Lowering template');
    area.append(input,button('Apply template',() => patch(span.start,span.end,input.value),'primary'));
  }
  return {update,lower,reset(){grammar = rule = chosen = data = null; props.replaceChildren();}};
}
