// froglet-dev.js: what a dev build (frog build --target web --dev) adds to a web module, never a production one: the
// agent of the evaluation console (Docs/froglet/web.md, "Dev eval"). It is appended to the module after its own code,
// so that $ev's direct eval sees the module's variables (g…), functions (f…) and definitions (R…, N…, O…).
// The host posts {id, js} on the channel "froglet.eval" (the code FletWebEvalSession compiled from the expression); the
// agent runs it and sends back on the same channel {id, ok: true, tree, ms} or {id, ok: false, error: {message}, ms}.
// tree is the value bounded as FletValuePreview bounds it (20 elements or fields, 4 levels, strings of 4096 characters),
// which the host formats with the debugger's formatter: one text for one value, whichever runs it.
// Lines starting with "//" are dropped from the built file.
function $ev($evc){return eval($evc)}
const $pv=(v,d,s)=>{
if(v===null||v===undefined)return{k:"n"};
if(typeof v=="boolean")return{k:"b",t:v?"true":"false"};
if(typeof v=="number"||typeof v=="bigint")return{k:"i",t:String(v)};
if(typeof v=="string")return{k:"s",t:v.length>4096?v.slice(0,4096):v};
if(v instanceof $F)return{k:"f",t:Object.is(v.f,-0)?"-0":String(v.f)};
const box=(k,all,x,name)=>{const o={k,n:all};if(name!=null)o.name=name;if(all>0&&(d>=4||s.has(v))){o.e=1;return o}s.add(v);o.i=x();s.delete(v);return o};
if(Array.isArray(v))return box("l",v.length,()=>v.slice(0,20).map(x=>[null,$pv(x,d+1,s)]));
if(v instanceof Map)return box("m",v.size,()=>{const o=[];for(const[a,b]of v){if(o.length==20)break;o.push([$pv(a,d+1,s),$pv(b,d+1,s)])}return o});
if(v instanceof $R)return box("r",v.v.length,()=>v.v.slice(0,20).map((x,j)=>[v.d.fn&&v.d.fn[j]!=null?v.d.fn[j]:String(j),$pv(x,d+1,s)]),v.d.n);
if(v instanceof $O)return box("o",v.f.length,()=>v.f.slice(0,20).map((x,j)=>[v.c.fn?v.c.fn[j]:String(j),$pv(x,d+1,s)]),v.c.n);
if(v instanceof $N)return box("e",v.v.length,()=>v.v.slice(0,20).map(x=>[null,$pv(x,d+1,s)]),v.d.n+"."+v.d.k[v.k]);
return{k:"x",t:$tn(v)}};
const $dv=p=>{let q;try{q=JSON.parse(p)}catch{return}const t=performance.now();let r;
try{const v=$ev(q.js);r={id:q.id,ok:true,tree:$pv(v,0,new Set),rt:$tn(v),ms:performance.now()-t}}
catch(e){r={id:q.id,ok:false,error:{message:e&&e.message!==undefined?String(e.message):String(e)},ms:performance.now()-t}}
const h=globalThis.froglet;if(h&&typeof h.send=="function")h.send("froglet.eval",JSON.stringify(r))};
