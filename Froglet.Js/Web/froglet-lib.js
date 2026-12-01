// The runtime of a Froglet module compiled to JavaScript (frog build --target web). Each chunk starts with a line
// "//# <name> <the chunks it needs>"; the compiler keeps only the chunks the module's code names and what they need,
// in this file's order, so a module pays only for what it uses. Lines starting with "//" are dropped from the output.
//
// Values: Int is a Number while it is a safe integer (|n| <= 2^53 - 1) and a BigInt beyond that, up to the 64-bit
// range Froglet's Int has, so every Int operation is exact and overflow fails with FLET2003 exactly where the virtual
// machine fails (FROGLET_SPEC.md §15.3). String is a JS string (UTF-16, as the VM's). Bool, null as such. List is an
// Array, Map a JS Map (insertion order), a record {d, v} and an enum value {d, k, v} with d their definition.
// Collections carry a version (c.v) that every mutation bumps, for the VM's FLET2504 during iteration.

//# E
const $E=(c,m)=>{const e=new Error(c+": "+m);e.code=c;throw e};
//# tn
const $tn=v=>v===null?"Null":typeof v=="boolean"?"Bool":typeof v=="string"?"String":typeof v=="number"||typeof v=="bigint"?"Int":typeof v=="function"?"Function":Array.isArray(v)?"List":v instanceof Map?"Map":v.d?v.d.n:typeof Node!="undefined"&&v instanceof Node?"Element":v.j!==undefined?"Json":"Any";
//# B E
const $B=r=>r< -9223372036854775808n||r>9223372036854775807n?$E("FLET2003","Integer arithmetic overflow."):r>=-9007199254740991n&&r<=9007199254740991n?Number(r):r;
//# a B
const $a=(a,b)=>{if(typeof a=="number"&&typeof b=="number"){const r=a+b;if(r>=-9007199254740991&&r<=9007199254740991)return r}return $B(BigInt(a)+BigInt(b))};
//# s B
const $s=(a,b)=>{if(typeof a=="number"&&typeof b=="number"){const r=a-b;if(r>=-9007199254740991&&r<=9007199254740991)return r}return $B(BigInt(a)-BigInt(b))};
//# m B
const $m=(a,b)=>{if(typeof a=="number"&&typeof b=="number"){const r=a*b;if(r>=-9007199254740991&&r<=9007199254740991)return r+0}return $B(BigInt(a)*BigInt(b))};
//# d B E
const $d=(a,b)=>{if(b==0)$E("FLET2002","Division by zero.");return typeof a=="number"&&typeof b=="number"?Math.trunc(a/b)+0:$B(BigInt(a)/BigInt(b))};
//# r B E
const $r=(a,b)=>{if(b==0)$E("FLET2002","Division by zero.");if(typeof a=="number"&&typeof b=="number")return a%b+0;if(a==-9223372036854775808n&&b==-1)$E("FLET2003","Integer arithmetic overflow.");return $B(BigInt(a)%BigInt(b))};
//# n B
const $n=a=>typeof a=="number"?0-a:$B(-BigInt(a));
//# I
const $I=v=>typeof v=="number"||typeof v=="bigint";
//# X I a s m d r E tn
const $X=(o,a,b)=>{if(o=="+"&&typeof a=="string"&&typeof b=="string")return a+b;if(!$I(a)||!$I(b))$E("FLET2001",`Operator '${o}' requires numeric operands, found ${$tn(a)} and ${$tn(b)}.`);return o=="+"?$a(a,b):o=="-"?$s(a,b):o=="*"?$m(a,b):o=="/"?$d(a,b):$r(a,b)};
//# C I E tn
const $C=(o,a,b)=>{if(!$I(a)||!$I(b))$E("FLET2001",`Operator '${o}' requires numeric operands, found ${$tn(a)} and ${$tn(b)}.`);return o=="<"?a<b:o=="<="?a<=b:o==">"?a>b:a>=b};
//# N0 I E tn
const $N0=a=>$I(a)?a:$E("FLET2001",`Unary '-' requires a number, found ${$tn(a)}.`);
//# t
const $t=v=>v!==null&&v!==false&&v!==0&&v!==""&&!(Array.isArray(v)?!v.length:v instanceof Map&&!v.size);
//# q
const $q=(a,b)=>{if(a===b)return true;if(a===null||b===null||typeof a!="object"||typeof b!="object"||!a.d||a.d!==b.d||a.k!==b.k)return false;for(let i=0;i<a.v.length;i++)if(!$q(a.v[i],b.v[i]))return false;return true};
//# S
const $S=v=>v===null?"null":typeof v=="string"?v:typeof v!="object"?String(v):Array.isArray(v)?"["+v.map($S).join(", ")+"]":v instanceof Map?"{"+[...v].map(([k,x])=>$S(k)+": "+$S(x)).join(", ")+"}":v.k===undefined?v.d.n+"("+v.v.map($S).join(", ")+")":v.v.length?v.d.k[v.k]+"("+v.v.map($S).join(", ")+")":v.d.k[v.k];
//# P S
const $P=(...a)=>{console.log(a.map($S).join(" "));return null};
//# L tn E
const $L=v=>typeof v=="string"?v.length:Array.isArray(v)?v.length:v instanceof Map?v.size:$E("FLET2001",`len expects a String or a collection, found ${$tn(v)}.`);
//# ck E tn
const $ck=(v,p,c,n)=>p(v)?v:$E(c,`Expected a value of type '${n}', found '${$tn(v)}'.`);
//# V
const $V=c=>{c.v=(c.v|0)+1};
//# K E
const $K=k=>k!==null&&typeof k=="object"?$E("FLETJS005","A record, an enum value or a collection as a Map key is not in the web build yet."):k;
//# ix
const $ix=(n,i)=>{if(typeof i=="number"){if(i<0)i+=n;if(i>=0&&i<n)return i}return -1};
//# M V K
const $M=e=>{const m=new Map;for(const[k,x]of e)m.set($K(k),x);return m};
//# gi ix K E tn
const $gi=(c,i)=>{if(Array.isArray(c)){const j=$ix(c.length,i);return j<0?$E("FLET2501","List index must be an Int within bounds."):c[j]}if(c instanceof Map)return c.has($K(i))?c.get(i):$E("FLET2502",`Map key '${i}' was not found.`);$E("FLET2503",`Type '${$tn(c)}' does not support indexing.`)};
//# si ix K V E tn
const $si=(c,i,x)=>{if(Array.isArray(c)){const j=$ix(c.length,i);if(j<0)$E("FLET2501","List index must be an Int within bounds.");c[j]=x}else if(c instanceof Map)c.set($K(i),x);else $E("FLET2503",`Type '${$tn(c)}' does not support indexed assignment.`);$V(c);return x};
//# xr gi si E tn
const $xr=(c,i)=>Array.isArray(c)||c instanceof Map?{g:()=>$gi(c,i),s:x=>$si(c,i,x)}:$E("FLET2503",`Type '${$tn(c)}' does not support indexed assignment.`);
//# la V
const $la=(c,x)=>{c.push(x);$V(c);return null};
//# lr ix V E
const $lr=(c,i)=>{const j=$ix(c.length,i);if(j<0)$E("FLET3002","removeAt index must be within the List bounds.");$V(c);return c.splice(j,1)[0]};
//# lc q
const $lc=(c,x)=>c.some(y=>$q(y,x));
//# lx q
const $lx=(c,x)=>c.findIndex(y=>$q(y,x));
//# lk V
const $lk=c=>{c.length=0;$V(c);return null};
//# lp V E
const $lp=c=>c.length?($V(c),c.pop()):$E("FLET2507","pop() requires a non-empty List.");
//# ll E
const $ll=c=>c.length?c[c.length-1]:$E("FLET2507","last requires a non-empty List.");
//# mh K
const $mh=(c,k)=>c.has($K(k));
//# mg K
const $mg=(c,k,f=null)=>c.has($K(k))?c.get(k):f;
//# ms K V
const $ms=(c,k,x)=>{c.set($K(k),x);$V(c);return x};
//# mr K V
const $mr=(c,k)=>{const r=c.delete($K(k));if(r)$V(c);return r};
//# mk V
const $mk=c=>{c.clear();$V(c);return null};
//# sa E
const $sa=(v,m)=>typeof v=="string"?v:$E("FLET3002",m);
//# sr E
const $sr=(s,a,b)=>typeof a!="string"||typeof b!="string"||!a.length?$E("FLET3002","replace expects two Strings and a non-empty search value."):s.split(a).join(b);
//# ss E
const $ss=(s,a,n)=>{if(typeof a!="number"||a<0||a>s.length)$E("FLET3002","substring start must be within the String bounds.");if(n===undefined)return s.slice(a);if(typeof n!="number"||n<0||n>s.length-a)$E("FLET3002","substring length must remain within the String bounds.");return s.substr(a,n)};
//# st
const $st=s=>s.replace(/^[\t-\r \x85\xa0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]+|[\t-\r \x85\xa0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]+$/g,"");
//# su
const $su=s=>s.replace(/[a-z]+|[^\0-\x7f]/g,c=>{const u=c.toUpperCase();return u.length==c.length?u:c});
//# sl
const $sl=s=>s.replace(/[A-Z]+|[^\0-\x7f]/g,c=>{const u=c.toLowerCase();return u.length==c.length?u:c});
//# iv E tn
const $iv=c=>Array.isArray(c)||c instanceof Map?c.v|0:$E("FLET2503",`Type '${$tn(c)}' is not iterable.`);
//# ic E
const $ic=(c,v)=>(c.v|0)!==v?$E("FLET2504","A collection cannot be modified while it is being iterated."):Array.isArray(c)?c.length:c.size;
//# ii ic
const $ii=(c,i,v)=>{$ic(c,v);if(Array.isArray(c))return c[i];if(c.kv!==(c.v|0)||!c.ks){c.ks=[...c.keys()];c.kv=c.v|0}return c.ks[i]};
//# rs E
const $rs=s=>s==0?$E("FLET2505","A range step cannot be zero."):s;
//# rg rs
const $rg=(a,b,s=1)=>{$rs(s);const l=[];if(s>0)for(let i=a;i<b;i+=s)l.push(i);else for(let i=a;i>b;i+=s)l.push(i);return l};
//# R
class $R{constructor(d,v){this.d=d;this.v=v}}
//# ru R
const $ru=(r,i,x)=>{const v=r.v.slice();v[i]=x;return new $R(r.d,v)};
//# N
class $N{constructor(d,k,v){this.d=d;this.k=k;this.v=v}}
//# ne N
const $ne=(d,k)=>(d.c||(d.c=[]))[k]||(d.c[k]=new $N(d,k,[]));
//# np E
const $np=(x,i)=>x instanceof Object&&x.k!==undefined&&i<x.v.length?x.v[i]:$E("FLET2001","Enum payload access does not match the selected variant.");
//# mn I E tn
const $mn=(a,b)=>$I(a)&&$I(b)?(b<a?b:a):$E("FLET2001",`min expects numbers, found ${$tn(a)} and ${$tn(b)}.`);
//# mx I E tn
const $mx=(a,b)=>$I(a)&&$I(b)?(b>a?b:a):$E("FLET2001",`max expects numbers, found ${$tn(a)} and ${$tn(b)}.`);
//# cl E
const $cl=(v,a,b)=>a>b?$E("FLET3002","clamp bounds are out of order."):v<a?a:v>b?b:v;
//# as E
const $as=(c,m)=>c===true?null:$E("FLET2011",m===undefined?"Assertion failed":m);
//# pf
const $pf=()=>typeof matchMedia=="function"&&matchMedia("(hover: none) and (pointer: coarse)").matches?Math.min(screen.width,screen.height)>=600?"tablet":"mobile":"desktop";
// A function value called with n arguments (CallValue): the VM's FLET2028 and FLET2029.
//# cv E
const $cv=(f,n)=>typeof f!="function"?$E("FLET2028","The called value is not a function belonging to this runtime."):f.length!==n?$E("FLET2029",`Function expects ${f.length} argument(s), but received ${n}.`):f;
// A std.dom or std.json receiver that may be null (getElementById found nothing): FLET3304 where JavaScript would
// throw a TypeError, as a native build fails.
//# nn E
const $nn=v=>v===null||v===undefined?$E("FLET3304","The receiver of a page call is null (an element that was not found?)."):v;
// std.dom's helpers where the browser's own call needs the checks a native host makes (Docs/froglet/dom.md): no
// event handler attributes, no srcdoc, no script URLs, no data: URL other than a raster image, no script, frame or
// plug-in elements created or moved in, no children for script, style or frame elements; listeners and timers that
// report a failure on the console instead of stopping the page; timers bounded. __froglet is the page runtime's way in.
//# fl E S
const $fl=(()=>{
const W=new WeakMap,T=new Set,MT=4096,F=[];
const BT=/^(script|iframe|frame|frameset|object|embed|applet|portal|fencedframe|base|meta|link|noscript|style|title|set|animate|animatemotion|animatetransform|discard|handler|listener)$/i,BS="script,iframe,frame,frameset,object,embed,applet,portal,fencedframe,base,meta,link,noscript,style,title,set,animate,animatemotion,animatetransform,discard,handler,listener";
const BP=/^(script|style|iframe|frame|frameset|object|embed|applet|noscript|title)$/i;
const NAME=/^[A-Za-z_:][-A-Za-z0-9_:.]*$/,URLA=/^(href|src|srcset|imagesrcset|action|formaction|poster|data|background|cite|ping|codebase|manifest|longdesc|lowsrc|dynsrc|archive|classid|icon|profile|usemap)$/i,CP=/^(--[-A-Za-z0-9_]+|-?[A-Za-z][-A-Za-z0-9]*)$/;
const RAW=/^data:image\/(png|jpeg|gif|webp|bmp|avif|x-icon|vnd\.microsoft\.icon)[;,]/;
const refuse=m=>$E("FLET3305",m);
const report=x=>console.error(x&&x.code?x.message:String(x));
const run=(f,a)=>{try{f(...a.slice(0,f.length))}catch(x){report(x)}};
const wrap=f=>{if(typeof f!="function")$E("FLET2028","A listener must be a function.");let w=W.get(f);if(!w){w=e=>run(f,[e]);W.set(f,w)}return w};
const url=(n,v)=>{const u=v.replace(/[\0-\x20\x7f]+/g,"").toLowerCase();const each=/srcset$/i.test(n)?u.split(","):[u];for(const c of each){if(/^(javascript|vbscript):/.test(c)||/^data:/.test(c)&&!RAW.test(c))refuse(`The URL of ${n} is refused (script and non-raster data: URLs).`)}};
const css=v=>{if(/(javascript|vbscript):|expression\s*\(|-moz-binding|behavior\s*:/i.test(v))refuse("A style with a script URL or a CSS expression is refused.")};
const attr=(n,v)=>{if(typeof n!="string"||!NAME.test(n))refuse(`'${n}' is not an attribute name.`);if(/^on/i.test(n)||/^srcdoc$/i.test(n)||/^formaction$/i.test(n)&&/^\s*(javascript|vbscript):/i.test(v))refuse(`The attribute ${n} is refused (event handler attributes and srcdoc).`);if(URLA.test(n.replace(/^.*:/,"")))url(n,v);if(/^style$/i.test(n))css(v)};
const node=n=>{if(!(n instanceof Node))$E("FLET2005","Expected a value of type 'Element'.");if(BT.test(n.nodeName)||n.querySelector&&n.querySelector(BS))refuse(`A ${n.nodeName.toLowerCase()} element cannot be put in the page.`);return n};
const parent=p=>{if(p===null||p===undefined)$E("FLET3304","The element has no parent.");if(BP.test(p.nodeName))refuse(`A ${p.nodeName.toLowerCase()} element cannot take children.`);return p};
const ms=v=>Math.max(0,Math.min(2147483647,Number(v)));
const fl={
on(t,y,f){t.addEventListener(y,wrap(f));return null},
off(t,y,f){const w=typeof f=="function"&&W.get(f);if(w)t.removeEventListener(y,w);return null},
timer(f,d,r){if(typeof f!="function")$E("FLET2028","A timer's callback must be a function.");if(T.size>=MT)$E("FLET3306",`More than ${MT} timers at once.`);let id;const go=()=>{if(!r)T.delete(id);run(f,[])};id=r?setInterval(go,ms(d)):setTimeout(go,ms(d));T.add(id);return id},
clear(id){if(T.delete(Number(id))){clearTimeout(Number(id));clearInterval(Number(id))}return null},
send(c,p){const h=globalThis.froglet;if(h&&typeof h.send=="function")h.send(String(c),String(p));return null},
onMessage(f){if(typeof f!="function")$E("FLET2028","A message listener must be a function.");F.push(f);return null},
message(c,p){for(const f of F.slice())run(f,[c,p]);return null},
create(d,t){if(typeof t!="string"||!/^[A-Za-z][A-Za-z0-9-]*$/.test(t))refuse(`'${t}' is not an element name.`);if(BT.test(t))refuse(`A ${t.toLowerCase()} element cannot be created.`);return d.createElement(t)},
text(e,v){if(BP.test(e.nodeName))refuse(`The text of a ${e.nodeName.toLowerCase()} element cannot be set.`);e.textContent=v;return v},
setAttribute(e,n,v){attr(n,v);e.setAttribute(n,v);return null},
toggleAttribute(e,n,f){attr(n,"");return f===undefined?e.toggleAttribute(n):e.toggleAttribute(n,f)},
append(p,n){parent(p).append(node(n));return null},
appendChild(p,n){parent(p).appendChild(node(n));return n},
prepend(p,n){parent(p).prepend(node(n));return null},
insertBefore(p,n,c){parent(p).insertBefore(node(n),c);return n},
replaceWith(e,n){parent(e.parentNode);e.replaceWith(node(n));return null},
before(e,n){parent(e.parentNode).insertBefore(node(n),e);return null},
after(e,n){parent(e.parentNode).insertBefore(node(n),e.nextSibling);return null},
content(e){return e instanceof HTMLTemplateElement?e.content:$E("FLET3304","content is a template element's.")},
value(e){const v=e.value;return typeof v=="string"?v:e.getAttribute("value")??""},
setValue(e,v){if("value" in e)e.value=v;else e.setAttribute("value",v);return v},
flag(e,n,b){e.toggleAttribute(n,b===true);return b},
focus(e){if(typeof e.focus=="function")e.focus();return null},
blur(e){if(typeof e.blur=="function")e.blur();return null},
element(t){return t instanceof Element?t:t instanceof Node&&t.parentElement?t.parentElement:null},
active(d){const a=d.activeElement;return a&&a!==d.body?a:null},
closest(e,s){return e.closest?e.closest(s):null},
matches(e,s){return e.matches?e.matches(s):false},
setStyle(s,p,v){if(typeof p!="string"||!CP.test(p)||p.length>256)refuse(`'${p}' is not a CSS property.`);css(String(v));s.setProperty(p,v);return null},
log(v){console.log(v instanceof Node||v instanceof Event?v:$S(v));return null},
error(v){console.error(v instanceof Node||v instanceof Event?v:$S(v));return null}
};
return fl})();
// std.json: a value read from JSON text. Objects are Maps (the text's order, a repeated name keeps its first place and
// its last value), numbers keep their text, strings are JS strings (an unpaired \u surrogate becomes U+FFFD).
//# J
class $J{constructor(v){this.j=v}toString(){return $J.w(this.j)}static w(v){return v===null?"null":typeof v=="boolean"?String(v):typeof v=="string"?JSON.stringify(v):v instanceof $Jn?v.t:Array.isArray(v)?"["+v.map($J.w).join(",")+"]":"{"+[...v].map(([k,x])=>JSON.stringify(k)+":"+$J.w(x)).join(",")+"}"}}
class $Jn{constructor(t){this.t=t}}
//# fj J E B
const $fj=(()=>{
const MB=33554432,MD=256,MV=1000000;
const bad=(m,i)=>$E("FLET3303",`Not JSON: ${m} at ${i}.`);
const parse=s=>{
if(typeof s!="string")$E("FLET2005","parse expects a String.");
if(s.length>MB/3&&new TextEncoder().encode(s).length>MB)$E("FLET3303",`The JSON text is longer than ${MB} bytes.`);
let i=0,n=0;const ws=()=>{for(;;){const c=s.charCodeAt(i);if(c===32||c===9||c===10||c===13)i++;else return}};
const str=()=>{i++;let o="";for(;;){if(i>=s.length)bad("an unterminated string",i);const c=s.charCodeAt(i);if(c===34){i++;return o}if(c<32)bad("a control character in a string",i);if(c!==92){const j=i;while(i<s.length){const d=s.charCodeAt(i);if(d===34||d===92||d<32)break;i++}o+=s.slice(j,i);continue}const e=s[i+1];i+=2;switch(e){case'"':o+='"';break;case"\\":o+="\\";break;case"/":o+="/";break;case"b":o+="\b";break;case"f":o+="\f";break;case"n":o+="\n";break;case"r":o+="\r";break;case"t":o+="\t";break;case"u":{const h=s.slice(i,i+4);if(!/^[0-9a-fA-F]{4}$/.test(h))bad("a bad \\u escape",i);i+=4;let u=parseInt(h,16);if(u>=0xd800&&u<=0xdbff){const l=s.slice(i,i+6);if(/^\\u[dD][c-fC-F][0-9a-fA-F]{2}$/.test(l)){i+=6;o+=String.fromCharCode(u,parseInt(l.slice(2),16));break}u=0xfffd}else if(u>=0xdc00&&u<=0xdfff)u=0xfffd;o+=String.fromCharCode(u);break}default:bad("a bad escape",i-1)}}};
const val=d=>{if(d>MD)$E("FLET3303",`The JSON text is nested deeper than ${MD} levels.`);if(++n>MV)$E("FLET3303",`The JSON text holds more than ${MV} values.`);ws();const c=s[i];
if(c==="{"){i++;const m=new Map;ws();if(s[i]==="}"){i++;return m}for(;;){ws();if(s[i]!=='"')bad("a name expected",i);const k=str();ws();if(s[i]!==":")bad("':' expected",i);i++;m.set(k,val(d+1));ws();if(s[i]===","){i++;continue}if(s[i]==="}"){i++;return m}bad("',' or '}' expected",i)}}
if(c==="["){i++;const a=[];ws();if(s[i]==="]"){i++;return a}for(;;){a.push(val(d+1));ws();if(s[i]===","){i++;continue}if(s[i]==="]"){i++;return a}bad("',' or ']' expected",i)}}
if(c==='"')return str();
if(s.startsWith("true",i)){i+=4;return true}if(s.startsWith("false",i)){i+=5;return false}if(s.startsWith("null",i)){i+=4;return null}
const r=/-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][-+]?[0-9]+)?/y;r.lastIndex=i;const x=r.exec(s);if(!x||!x[0].length||x[0]==="-")bad("a value expected",i);i=r.lastIndex;return new $Jn(x[0])};
const v=val(1);ws();if(i!==s.length)bad("text after the value",i);return new $J(v)};
const obj=v=>v instanceof Map,J=v=>new $J(v);
const int=t=>{if(/^-?[0-9]+$/.test(t)){const b=BigInt(t);return b< -9223372036854775808n||b>9223372036854775807n?0:$B(b)}const f=Math.trunc(Number(t));return Number.isFinite(f)&&Math.abs(f)<9223372036854775807?(Number.isSafeInteger(f)?f+0:$B(BigInt(f))):0};
return{parse,
get(j,k){return obj(j.j)&&j.j.has(k)?J(j.j.get(k)):null},
at(j,x){x=Number(x);return Array.isArray(j.j)&&x>=0&&x<j.j.length?J(j.j[x]):null},
has(j,k){return obj(j.j)&&j.j.has(k)},
keys(j){return obj(j.j)?[...j.j.keys()]:[]},
items(j){return Array.isArray(j.j)?j.j.map(J):[]},
length(j){const v=j.j;return Array.isArray(v)?v.length:obj(v)?v.size:typeof v=="string"?v.length:0},
text(j){const v=j.j;return typeof v=="string"?v:v===null?"null":typeof v=="boolean"?String(v):v instanceof $Jn?v.t:""},
int(j){return j.j instanceof $Jn?int(j.j.t):0},
bool(j){return j.j===true},
kind(j){const v=j.j;return v===null?0:typeof v=="boolean"?1:v instanceof $Jn?2:typeof v=="string"?3:Array.isArray(v)?4:5}}})();
