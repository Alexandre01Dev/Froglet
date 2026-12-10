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
const $dv=p=>{let q;try{q=JSON.parse(p)}catch{return}if(q&&q.type==="reload"){$drl(q);return}const t=performance.now();let r;
try{const v=$ev(q.js);r={id:q.id,ok:true,tree:$pv(v,0,new Set),rt:$tn(v),ms:performance.now()-t}}
catch(e){r={id:q.id,ok:false,error:{message:e&&e.message!==undefined?String(e.message):String(e)},ms:performance.now()-t}}
const h=globalThis.froglet;if(h&&typeof h.send=="function")h.send("froglet.eval",JSON.stringify(r))};
// Hot reload (Docs/froglet/web.md, "Hot reload"). The host posts {type: "reload", js, templates} on "froglet.eval": js
// is the app's new dev build (FletWebEvalSession.PrepareReload), templates its markup templates by id. The compiler
// writes $dst (each store field: its name as the reload message says it, its type, a getter and a setter of its
// variable) and $ddef (each record, enum and class by name: its definition and its shape, the names and types of its
// fields or variants) before this file. This module's fields are read, the new module is imported, this one stops (its
// timers cleared, its listeners removed, the body put back as it was before start), the new one takes the values back
// by field name ($drs) and starts, and this module hands it the page's messages from then on ($dn). The page answers on
// "froglet.eval" {type: "reloaded", statePreserved, reason?}, or {type: "reloadFailed", reason} when the new module
// did not load (this one then keeps running).
let $dn=null,$db=null;
const $dtm=new Set,$dls=[];
{const d=globalThis.document;if(d&&d.body)$db=[...d.body.childNodes].map(n=>n.cloneNode(true))}
{const t=$fl.timer,o=$fl.on,c=$fl.clear;
$fl.timer=(f,d,r)=>{if(typeof f!="function")return t(f,d,r);let i;i=t(r?f:()=>{$dtm.delete(i);f()},d,r);$dtm.add(i);return i};
$fl.clear=i=>{$dtm.delete(Number(i));return c(i)};
$fl.on=(x,y,f)=>{const r=o(x,y,f);$dls.push([x,y,f]);return r};
var $dstop=()=>{for(const i of[...$dtm])c(i);$dtm.clear();for(const[x,y,f]of $dls.splice(0))try{$fl.off(x,y,f)}catch{}
const d=globalThis.document;if(d&&d.body&&$db)d.body.replaceChildren(...$db.map(n=>n.cloneNode(true)))}}
// A value of the old module made with this module's definitions: a definition whose shape changed refuses it.
const $dmv=(v,s,od)=>{
if(v===null||v===undefined)return null;
if(typeof v=="function")throw Error("a function cannot be carried over");
if(typeof v!="object")return v;
if(s.has(v))return s.get(v);
const k=v.constructor&&v.constructor.name;let r;
if(Array.isArray(v)){r=[];s.set(v,r);for(const x of v)r.push($dmv(x,s,od));return r}
if(v instanceof Map){r=new Map;s.set(v,r);for(const[a,b]of v)r.set($dmv(a,s,od),$dmv(b,s,od));return r}
if(k=="$F")return new $F(v.f);
const def=(w,n)=>{const a=$ddef[w][n],b=od[w][n];if(!a||!b||a[1]!==b[1])throw Error(`${w=="r"?"the record":w=="n"?"the enum":"the class"} ${n} changed`);return a[0]};
if(k=="$R"){const d=def("r",v.d.n);r=new $R(d,v.v.map(x=>$dmv(x,s,od)));s.set(v,r);return r}
if(k=="$N"){const d=def("n",v.d.n);return v.v.length?new $N(d,v.k,v.v.map(x=>$dmv(x,s,od))):$ne(d,v.k)}
if(k=="$O"){const c=def("o",v.c.n);r=new $O(c);s.set(v,r);r.f=v.f.map(x=>$dmv(x,s,od));return r}
throw Error(`a ${$tn(v)} cannot be carried over`)};
// The new module's side: the old module's fields ({n, t, v}) and definitions put back by name.
const $drs=(old,od,b)=>{$db=b;const r=[],o=new Map(old.map(e=>[e.n,e]));
for(const[n,t,,set]of $dst){const e=o.get(n);if(!e)continue;
let why=e.t!==t?"type changed":null;
if(!why)try{set($dmv(e.v,new Map,od))}catch(x){why=String(x&&x.message||x)}
if(why){r.push(`field ${n}: ${why}`);console.warn(`froglet: hot reload: field ${n}: ${why}, it restarts from its default`)}}
return r};
const $drl=async q=>{
const old=$dst.map(([n,t,g])=>({n,t,v:g()})),d=globalThis.document;
if(d&&q.templates)for(const id of Object.keys(q.templates))if(!d.getElementById(id)){const e=d.createElement("template");e.setAttribute("id",id);e.innerHTML=q.templates[id];(d.querySelector("head")||d.documentElement).appendChild(e)}
let m;try{m=await import("data:text/javascript;charset=utf-8,"+encodeURIComponent(q.js))}
catch(e){$dsend({type:"reloadFailed",reason:"the new module did not load: "+(e&&e.message||e)});return}
if(!m.__froglet_dev){$dsend({type:"reloadFailed",reason:"the new module is not a dev build"});return}
$dstop();
const r=m.__froglet_dev.restore(old,$ddef,$db);
$dn=m.__froglet;
if(typeof m.start=="function")try{m.start()}catch(e){console.error("froglet: "+(e&&e.message||e))}
$dsend(r.length?{type:"reloaded",statePreserved:false,reason:r.join("; ")}:{type:"reloaded",statePreserved:true})};
const $dsend=o=>{const h=globalThis.froglet;if(h&&typeof h.send=="function")h.send("froglet.eval",JSON.stringify(o))};
const $dhot={restore:$drs};
