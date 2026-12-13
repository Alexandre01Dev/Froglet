// An ordered tree is both the visual layout and the source of the grammar.
// Only the layout knows about line breaks. Whitespace stays insignificant.
export const fresh = () => crypto.randomUUID();
export function part(kind,value='',name='',children) {
  return {key:fresh(),kind,value,name,children};
}
export function flatten(nodes) {
  return nodes.flatMap(n => [n,...flatten(n.children || [])]);
}
export const examples = [
  () => [part('literal','player'),part('TEXT','Luna','name'),part('group','{}','',[
    part('row','','',[part('literal','speed'),part('symbol','='),part('NUMBER','12','speed')]),
    part('row','','',[part('literal','team'),part('symbol','='),part('WORD','blue','team')])
  ])],
  () => [part('literal','give'),part('group','()','',[part('TEXT','potion','item'),part('symbol',','),part('NUMBER','3','amount')])],
  () => [part('WORD','potion','item'),part('symbol','='),part('NUMBER','25','price')],
  () => [part('literal','donner'),part('WORD','potion','value1'),part('NUMBER','3','value2')],
  () => []
];

function lex(text) {
  return [...text.matchAll(/"[^"\\\r\n]*"|[\p{L}_][\p{L}\p{M}0-9_]*|[0-9]+|[^\s]/gu)].map(match => {
    const value = match[0];
    const kind = value.startsWith('"') && value.length>=2 ? 'TEXT' :
      /^[\p{L}_]/u.test(value) ? 'WORD' : /^\d+$/.test(value) ? 'NUMBER' : 'SYMBOL';
    return {kind,value,start:match.index};
  });
}


export function fromText(one,two,tr) {
  const tokens = lex(one), other = lex(two);
  if (!tokens.length || tokens.length>120)
    throw new Error(tr('Enter 1 to 120 elements.','Entre 1 et 120 éléments.'));
  if (other.length && other.length!==tokens.length)
    throw new Error(tr('Use the same structure twice.','Garde la même structure dans les deux exemples.'));
  let i=0;
  const root=[], stack=[root], closes=[];
  tokens.forEach((t,index) => {
    const alt=other[index], list=stack.at(-1);
    if (alt && (alt.kind!==t.kind || (t.kind==='SYMBOL' && alt.value!==t.value)))
      throw new Error(tr('Only vary the values.','Change uniquement les valeurs.'));
    if (t.kind==='SYMBOL') {
      const pair = ['{}','()','[]'].find(p=>p[0]===t.value);
      if (pair) {
        const node=part('group',pair,'',[]);
        list.push(node);
        stack.push(node.children);
        closes.push(pair[1]);
      } else if (closes.length && closes.at(-1)===t.value) {
        stack.pop();
        closes.pop();
      } else list.push(part('symbol',t.value));
    } else if (alt ? alt.value!==t.value : t.kind!=='WORD') {
      list.push(part(t.kind,t.kind==='TEXT'?t.value.slice(1,-1):t.value,'value'+(++i)));
    } else list.push(part('literal',t.value));
  });
  if (closes.length) throw new Error(tr('Missing delimiter ','Délimiteur manquant ')+closes.at(-1));
  return root;
}

export function printSample(nodes,indent='') {
  let text='';
  for (const n of nodes) {
    const inner = n.children && printSample(n.children,indent+(n.value==='{}'?'    ':''));
    const v=n.kind==='row'?inner:n.kind==='group'?
      n.value==='{}'?'{\n'+indent+'    '+inner+'\n'+indent+'}':n.value[0]+inner+n.value[1]:
      n.kind==='TEXT'?JSON.stringify(n.value):n.value;
    if (text && n.kind==='row') text+='\n'+indent;
    else if (text && !['(', ',', ';', '.', ':', '%'].includes(v[0]) && !text.endsWith('.')) text+=' ';
    text+=v;
  }
  return text;
}

const patterns = {
  WORD:'/[\\p{L}_][\\p{L}\\p{M}_0-9]*/ as variable',
  TEXT:'/"[^"\\\\\\r\\n]*"/ as string', NUMBER:'/[0-9]+/ as number'
};
export function compileShape(state,tr) {
  const id=state.title.trim().normalize('NFD').toLowerCase().replace(/[\u0300-\u036f]/g,'').replace(/[^a-z0-9_]+/g,'_');
  if (!/^[a-z][a-z0-9_]{0,30}$/.test(id) || ['pad','flet','fletx','fgram'].includes(id))
    throw new Error(tr('Choose a different language name.','Choisis un autre nom de langage.'));
  const fixed=new Map(), types=new Set(), rules=[], lower=[];
  function literal(value) {
    if (!value || /\s/.test(value)) throw new Error(tr('Use a single word or symbol.','Utilise un seul mot ou symbole.'));
    if (!fixed.has(value)) fixed.set(value,'FIXED'+(fixed.size+1));
    return fixed.get(value);
  }
  for (const [i,shape] of state.forms.entries()) {
    const name='Shape'+(i+1), values=new Map();
    function emit(nodes) {
      return nodes.flatMap(n=>{
        if (n.kind==='row') {
          if (!n.children.length) throw new Error(tr('Place a block on the empty line.','Dépose une brique sur la ligne vide.'));
          return emit(n.children);
        }
        if (n.kind==='group') return [literal(n.value[0]),...emit(n.children),literal(n.value[1])];
        if (n.kind==='choice') {
          const options=[...new Set(n.options.split(',').map(s=>s.trim()))];
          if (options.length<2 || !options.includes(n.value) || options.some(s=>!s || /\s/.test(s)))
            throw new Error(tr('Enter at least two words and choose one.','Indique au moins deux mots et sélectionne une valeur.'));
          return ['('+options.map(literal).join(' / ')+')'];
        }
        if (!Object.hasOwn(patterns,n.kind)) return [literal(n.value)];
        if (!/^[a-zA-Z_][a-zA-Z0-9_]*$/.test(n.name) || values.has(n.name))
          throw new Error(tr('Give each value a unique identifier in ','Donne un identifiant unique à chaque valeur dans ')+shape.title+'.');
        if (n.kind==='TEXT' && /["\\\r\n]/.test(n.value))
          throw new Error(tr('Use text without quotes or backslashes.','Utilise du texte sans guillemets ni barres inverses.'));
        values.set(n.name,n.kind);
        types.add(n.kind);
        return [n.name+':'+n.kind];
      });
    }
    const parts=emit(shape.nodes);
    if (!parts.length) throw new Error(tr('Add an element to ','Ajoute une brique à ')+shape.title+'.');
    rules.push('    '+name+' = '+parts.join(' ')+' EOF');
    lower.push('    '+name+' = """');
    for (const [key,kind] of values) {
      const hole='{'+key+'}';
      lower.push('        export fun '+key+'(): '+(kind==='NUMBER'?'Int':'String')+' { return '+(kind==='WORD'?'"'+hole+'"':hole)+'; }');
    }
    if (!values.size) lower.push('        export fun matches(): Bool { return true; }');
    lower.push('    """');
  }
  const lines=['language '+id+' {','    forms = module','    start = Entry','}','tokens {','    skip ws = /[ \\t\\r\\n]+/'];
  for (const [value,name] of fixed)
    lines.push('    token '+name+' = '+JSON.stringify(value)+(/^[\p{L}_]/u.test(value)?' as keyword':' as operator'));
  for (const kind of types) lines.push('    token '+kind+' = '+patterns[kind]);
  lines.push('}','rules {','    Entry = '+state.forms.map((_,i)=>'Shape'+(i+1)).join(' / '),...rules,'}','lower {',...lower,'}','');
  const literals=new Map([...fixed].map(([value,name])=>[name,value]));
  return {id,grammar:lines.join('\n'),literals};
}
