// froglet-vm.js: runs a module's bytecode in the browser, for `frog build --target web` of the frog written in Froglet:
// the page of a screen (.fletx, Tools/FrogCliSelfHost/src/Cli/PageWriter.flet) and the page a program includes
// (`include "counter.html" as page;`, Cli/WebEmitter.flet), both written by PageWriter.flet's writePageModule. A
// program's page handles (page.more.onClick, page.line.setText) are ordinary Froglet classes the compiler writes on
// std.dom (Html/HtmlModule.flet), so they run on the NATIVE table below. The built page loads <name>.js, which imports this file and hands
// it the compiled module: its constants, its instructions, its functions, records, enums and classes, and the names
// of the host functions it calls. Nothing is translated ahead of time: each function's instructions are interpreted
// here, with the values of Froglet.Js/Web/froglet-lib.js (written before this file in the built froglet-vm.js), so a
// value's members are found when the page runs: a state or a derived value whose type was not written works.
//
// std.ui, the Froglet that markup, state, derived and effect compile to, is part of the module; what it calls of the
// page (std.dom) is the table NATIVE below, each entry the browser's own call or a $fl helper of froglet-lib.js, as
// Froglet/StandardLibrary/Dom/DomApi.cs names them for the C# web build. Two differences with that table: setting the
// attribute "value" of a field also sets the field's value, and toggling "checked" also sets the box's checked state,
// so that a field or a box bound to a state follows it after the person typed or clicked.

class $Thr{constructor(v){this.v=v}}

// The operations, by name: the module lists the names its instructions use, mapped to these indexes when it loads.
const OPS=["LoadConstant","LoadGlobal","StoreGlobal","LoadLocal","StoreLocal","CreateLocalReference","CreateGlobalReference",
"CreateObjectFieldReference","CreateNativePropertyReference","CreateIndexReference","LoadReference","StoreReference",
"StoreReferenceDiscard","CheckType","TypeIs","CopyValue","Duplicate","Add","Subtract","Multiply","Divide","Remainder",
"Negate","Not","Equal","NotEqual","Less","LessOrEqual","Greater","GreaterOrEqual","ToBoolean","Jump","JumpIfFalse",
"CallFlet","CallObjectMethod","CallNative","CreateObject","CreateError","GetObjectField","SetObjectField",
"InitializeObjectField","CreateList","CreateMap","GetIndex","SetIndex","SliceList","GetIterationVersion",
"GetIterationCount","GetIterationItem","CheckRangeStep","EnterTry","LeaveTry","LeaveCatch","Throw","GetNativeProperty",
"CallNativeMethod","Return","Pop","Halt","AppendChildren","MakeClosure","LoadUpvalue","StoreUpvalue",
"CreateUpvalueReference","CallValue","FreshLocalCell","FreshGlobalCell","MakeEnum","IsEnumVariant","GetEnumPayload",
"MakeRecord","CopyRecord","GetRecordField","UpdateRecordField","CallExtern","CreateCollection","CreateFuture",
"CompleteFuture","CompletedFuture","FutureThen","CastType","GetIterationValue"];

// A failure of the runtime as a Froglet Error value ({c, m, e: 1}), for a catch.
const $te=x=>x instanceof $Thr?x.v:x instanceof RangeError&&/call stack/.test(x.message)?$er("FLET2027","The page ran out of room for calls: a function calls itself too deep."):x&&typeof x.code=="string"?$er(x.code,String(x.message).startsWith(x.code+": ")?String(x.message).slice(x.code.length+2):String(x.message)):$er("FLET3000",String(x&&x.message||x));
const $msg=v=>v&&v.e===1?v.c+": "+v.m:v instanceof $O?$S(v):String(v);

// The DOM types a type name may name, for is, as and the checks of a declared type.
const DOMT={Element:()=>typeof Element!="undefined"?Element:null,Node:()=>typeof Node!="undefined"?Node:null,
Text:()=>typeof Text!="undefined"?Text:null,DocumentFragment:()=>typeof DocumentFragment!="undefined"?DocumentFragment:null,
Event:()=>typeof Event!="undefined"?Event:null,Document:()=>typeof Document!="undefined"?Document:null};

// The narrower integer types with their bounds, and the types a value of another kind is not of.
const INTT={Int8:[-128,127],Int16:[-32768,32767],Int32:[-2147483648,2147483647],UInt8:[0,255],Byte:[0,255],UInt16:[0,65535],
UInt32:[0,4294967295],UInt64:[0,9223372036854775807n]};
const ABSENT=/^(Set|Deque|PriorityQueue|SortedSet|SortedMap|SlotMap|PersistentList|PersistentMap|Future|Length|LengthUnit|Worker|WorkerChannel|Result)(<|$)/;
// The two types of a Result<T, E>.
const $rt=t=>{let d=0;for(let i=7;i<t.length;i++){const c=t[i];if(c=="<"||c=="(")d++;else if(c==">"||c==")")d--;
else if(c==","&&d==0)return[t.slice(7,i),t.slice(i+1,-1).trim()]}return["Any","Any"]};

// Whether a value is of a type named as the compiler names it, as the virtual machine tells it
// (IsRuntimeValueAssignableTo). What the value is comes first: an object is of its class and of what that extends and
// implements, a record of the definition whose key the name starts with, an enum value of its enum. A type of the
// program may so be called as one of the page's (a class Node, an enum Event). For any other value a name this runtime
// does not know answers true (the compiler checked the program already: a check here only catches what a value of
// unknown type turns out to be).
const $is=(v,t)=>{
if(t.startsWith("fun(")||t[0]=="("&&!t.endsWith("?")||t=="Function"&&!TYPES.has(t))return typeof v=="function";
if(t.endsWith("?"))return v===null||$is(v,t.slice(0,-1));
if(t.startsWith("Optional<"))return v===null||$is(v,t.slice(9,-1));
if(t=="Any")return v!==null;
if(t=="Null"||t=="Void")return v===null;
if(v instanceof $R)return t[0]=="\x1f"&&v.d.k==t.slice(0,t.indexOf("\x1e"));
if(v instanceof $O)return v.c.n==t||v.c.a.includes(t);
if(v instanceof $Q)return t.split("<")[0]==v.q;if(v instanceof $W)return /^Future(<|$)/.test(t);if(v instanceof $Y)return $tq(v)==t;
if(v instanceof $N)return v.d.n=="Result"&&t.startsWith("Result<")?$is(v.v[0],$rt(t)[v.d.k[v.k]=="Ok"?0:1]):v.d.n==t;
switch(t){case"Int":case"Int64":return $I(v);case"Float":case"Float64":case"Number":return $I(v)||v instanceof $F;
case"Float32":return $I(v)||v instanceof $F&&!(Math.abs(v.f)>3.4028234663852886e38&&Number.isFinite(v.f));
case"Duration":case"Angle":return v instanceof $F;case"String":return typeof v=="string";case"Bool":return typeof v=="boolean";
case"Json":return $tn(v)=="Json";case"Error":return v!==null&&v.e===1}
if(INTT[t])return $I(v)&&v>=INTT[t][0]&&v<=INTT[t][1];
if(/^(Read)?List(<|$)/.test(t))return Array.isArray(v);
if(/^(Read)?Map(<|$)/.test(t))return v instanceof Map;
const k=DOMT[t]?DOMT[t]():undefined;
if(k)return v instanceof k;
if(t[0]=="\x1f"||TYPES.has(t)||ABSENT.test(t))return false;
if(t=="Style"||t=="__ui.Style")return typeof v=="string";
return k===undefined||v!==null&&typeof v=="object"};
// The names of the module's classes, of what they extend and implement, and of its enums.
let TYPES=new Set;
// A type's name as a message writes it: without the key of a record (FletTypeFacts.DisplayRuntimeTypeName).
const $dn=t=>t.replace(/\x1f[^\x1e]*\x1e/g,"");
// The name of a value's type: a node's or an event's own ($tn calls every node an Element).
const $ty=v=>{if(v!==null&&typeof v=="object")for(const n of["Element","Text","DocumentFragment","Document","Event"]){const k=DOMT[n]();if(k&&v instanceof k)return n}return $tq(v)};
// The collections that are neither a List nor a Map (CreateCollection's kinds 17 to 24): q its type, v its version. l
// holds the values in order: of a Set and the persistent and sorted ones too, whose keys `ks` maps to their place; of a
// PriorityQueue with their priority and their turn. A sorted one is kept in order.
const QK=["Set","Deque","PriorityQueue","PersistentList","PersistentMap","SortedSet","SortedMap","SlotMap"];
// What is done with them (QF) is set by CreateCollection, the one operation that makes one: a page without it is cut
// free of all of it (PageShake.flet).
let QF=null;
class $Q{constructor(q){this.q=q;this.v=0;this.l=[];this.x=[];this.k=new Map;this.n=0}}
// A key by its value: a Float equal to an Int is that Int, a record or an enum value its parts, an object itself.
const $hk=k=>{if(k===null||typeof k!="object")return typeof k=="string"&&k.charCodeAt(0)==0?"\0s"+k:k;
if(k instanceof $F)return Number.isSafeInteger(k.f)?k.f:"\0f"+$fs(k.f);
const p=l=>l.map(x=>{const h=$hk(x);return typeof h+":"+(typeof h=="object"&&h?"#"+$oid(h):String(h).length+":"+h)}).join("\0");
if(k instanceof $R||k instanceof $N)return"\0r"+(k.d.k&&typeof k.d.k=="string"?k.d.k:k.d.n)+"\0"+(k instanceof $N?k.k:"")+"\0"+p(k.v);
if(k instanceof $O)return k.c.m.equals||k.c.m.hashCode?$ho(k):k.c.s?"\0o"+k.c.n+"\0"+p(k.f):k;
return k instanceof $Q&&k.q[1]=="e"?"\0"+k.q+"\0"+(k.q=="PersistentList"?p(k.l):[...k.k.values()].map(p).sort().join("\0\0")):k};
// An object whose class says what is equal to it stands for itself as a key, or for the first one equal to it.
// A class's own toString, equals or hashCode, which may not come back to the object it is asked of.
const ASKED=new Set;
const $hc=(o,n,...a)=>{const k=n+$oid(o);if(ASKED.has(k))$E("FLET2601",`Value method '${o.c.n}.${n}' called itself recursively.`);ASKED.add(k);try{return o.c.m[n](o,...a)}finally{ASKED.delete(k)}};
const OK=new Map;
const $ho=k=>{const h=k.c.n+"\0"+(k.c.m.hashCode?$S($hc(k,"hashCode")):""),l=(OK.get(h)||[]).filter(w=>w.deref()),f=l.find(w=>$xe(w.deref(),k));if(!f)l.push(new WeakRef(k));OK.set(h,l);return f?f.deref():k};
const OID=new WeakMap;let oid=0;const $oid=o=>{if(!OID.has(o))OID.set(o,++oid);return OID.get(o)};
const $qv=c=>{c.v++;c.s=null};
// A Map's key: a JavaScript Map tells two objects apart, so a Float, a record or an enum value is kept as the first one
// seen that is equal to it, for as long as something holds that one.
const KEYS=new Map;const GONE=new FinalizationRegistry(h=>{const r=KEYS.get(h);if(r&&!r.deref())KEYS.delete(h)});
const $kc=k=>{const h=$hk(k);if(h===k||typeof h!="string")return h;let r=KEYS.get(h)?.deref();if(!r){r=k=$sv(k);KEYS.set(h,new WeakRef(k));GONE.register(k,h)}return r};
const $ko=k=>k!==null&&typeof k=="object";
const $mz=(c,n,k,x)=>{k=$kc(k);const h=c.has(k);if(n=="get")return h?c.get(k):x;if(n=="set")c.set(k,x);else if(n=="remove"&&h)c.delete(k);else return h;$V(c);return n=="set"?x:true};
const $my=(c,k)=>$mz(c,"containsKey",k)?$mz(c,"get",k):$E("FLET2502",`Map does not contain key '${$Sh(k)}'.`);
// A PersistentMap is read in the virtual machine's order: that of its keys' hashes (FletValue.GetHashCode), five bits a
// level, the keys alone under their bits before those that share them.
const $hf=h=>{h^=h>>>16;h=Math.imul(h,0x85EBCA6B);h^=h>>>13;h=Math.imul(h,0xC2B2AE35);return(h^h>>>16)>>>0};
const $hm=(a,n)=>(a^n+0x9E3779B9+(a<<6)+(a>>>2))>>>0;
const $ht=s=>{let h=2166136261;for(let i=0;i<s.length;i++){const c=s.charCodeAt(i);h=Math.imul(Math.imul(h^c&255,16777619)^c>>>8,16777619)}return $hf(h)};
const UNITS=["px","em","rem","vw","vh","%","fr"];
const HB=new DataView(new ArrayBuffer(8));
const $hn=f=>{if(!f)return 0;HB.setFloat64(0,f);return((Number.isNaN(f)?0:HB.getInt32(4))^HB.getInt32(0)&(Number.isNaN(f)?0x7FF00000:-1))>>>0};
const $hs=(k,l)=>l.reduce((h,x)=>$hm(h,$hv(x)),$hf(0x51ED270B+k));
const $hv=k=>{if(k===null)return 0;const f=$fn(k);if(f!==undefined)return $hn(f);if(typeof k=="string")return $ht(k);if(typeof k=="boolean")return $hm($hf(0x51ED270B+1),k?1:0);
if(k instanceof $R||k instanceof $N){const e=k instanceof $N;return k.v.reduce((h,x)=>$hm(h,$hv(x)),[k.d.n,...e?[k.d.k[k.k]]:[]].reduce((h,x)=>$hm(h,$ht(x)),$hf(0x51ED270B+(e?14:15))))}
if(k instanceof $Q&&k.q=="PersistentList")return $hs(20,k.l);if(k instanceof $Q&&k.q=="PersistentMap")return $hm($hf(0x51ED270B+21),[...k.k.values()].reduce((n,e)=>n+$hm($hv(e[0]),$hv(e[1]))>>>0,0));
if(k instanceof $Y)return k.f===undefined?$hm($hf(0x51ED270B+12),UNITS.indexOf(k.u)):Math.imul($hn(k.f),0xA5555529)+UNITS.indexOf(k.u)>>>0;
if(k instanceof $O&&!k.c.m.hashCode&&k.c.s)return k.f.reduce((h,x)=>$hm(h,$hv(x)),$hf(0x51ED270B+6));if(k instanceof $O&&k.c.m.hashCode){const h=BigInt.asUintN(64,BigInt($hc(k,"hashCode")));return Number((h^h>>32n)&0xFFFFFFFFn)}return $hf(typeof k=="object"||typeof k=="function"?$oid(k):0)};
const $ho5=(l,s)=>{if(l.length<2||s>30)return l;const b=[],one=[],more=[];for(const e of l)(b[e[1]>>>s&31]||=[]).push(e);for(const g of b)if(g)g.length>1?more.push(...$ho5(g,s+5)):one.push(g[0]);return one.concat(more)};
const $pe=c=>c.o||(c.o=$ho5([...c.k.values()].map(e=>[e,$hf($hv(e[0]))]),0).map(e=>e[0]));
// What a loop reads: a Set's values, a Map's keys, a queue in the order it gives them.
const $qs=c=>c.s||(c.s=c.q=="Set"?[...c.k.values()].map(e=>e[0]):c.q=="PersistentMap"?$pe(c).map(e=>e[0]):c.q=="PriorityQueue"?c.l.slice().sort((a,b)=>a[1]-b[1]||a[2]-b[2]).map(e=>e[0]):c.l);
const $qn=c=>c.q=="Set"||c.q=="PersistentMap"?c.k.size:c.l.length;
const $qe=(c,n)=>$E("FLET2507",`${n} requires a non-empty ${c.q}.`);
const $qo=k=>typeof k=="string"||$I(k)||k instanceof $F&&!Number.isNaN(k.f);
const $qa=(c,k)=>$qo(k)&&(!c.l.length||(typeof k=="string")==(typeof c.l[0]=="string"));
// Where a key of a sorted collection is, or would be: the first place whose key is not before it.
const $qp=(c,k)=>{let a=0,b=c.l.length;while(a<b){const m=a+b>>1;if($cmp(c.l[m],k)<0)a=m+1;else b=m}return a};
const $qf=(c,k)=>{if(!$qa(c,k))return-1;const i=$qp(c,k);return i<c.l.length&&$cmp(c.l[i],k)==0?i:-1};
const $qr=(c,a,b)=>{if(!$qo(a)||!$qo(b)||(typeof a=="string")!=(typeof b=="string")||!$qa(c,a))$E("FLET2508",`A ${c.q} range needs two bounds of its own key kind, all numbers or all Strings.`);
const r=new $Q("PersistentList");r.l=c.l.filter(k=>$cmp(k,a)>=0&&$cmp(k,b)<0);return r};
const $qc=c=>{const r=new $Q(c.q);r.l=c.l.slice();r.k=new Map(c.k);return r};
// A SlotMap: l its values, x the slot of each, n the first free slot plus one; k by slot its generation and, taken, where
// its value is, or free, the next free one. A handle is the generation times 2^32, plus the slot.
const $qk=(o,n,a)=>{const at=h=>{if(!$I(h)||h<=0)return;const s=Number(h)%4294967296,e=o.k.get(s);return e&&e[0]===Math.floor(Number(h)/4294967296)&&e[1]>=0?[s,e]:undefined},
off=s=>{const e=o.k.get(s);e[1]=-1;if(e[0]<2147483647){e[0]++;e[2]=o.n;o.n=s+1}};
if(n=="insert"){let s=o.n-1;if(s<0)o.k.set(s=o.k.size,[1,-1,0]);else o.n=o.k.get(s)[2];const e=o.k.get(s);e[1]=o.l.length;o.l.push(a[0]);o.x.push(s);$qv(o);return e[0]*4294967296+s}
if(n=="clear"){if(o.l.length){o.x.forEach(off);o.l=[];o.x=[];$qv(o)}return null}
if(n=="handleAt"){const i=a[0];if(!$I(i)||i<0||i>=o.l.length)$E("FLET2501","handleAt index must be an Int within the SlotMap's length.");const s=o.x[i];return o.k.get(s)[0]*4294967296+s}
const f=at(a[0]);if(n=="contains")return!!f;if(n=="get")return f?o.l[f[1][1]]:null;if(!f)return false;
const p=f[1][1],z=o.l.length-1;if(n=="set")o.l[p]=a[1];else{if(p!=z){o.l[p]=o.l[z];o.x[p]=o.x[z];o.k.get(o.x[p])[1]=p}o.l.pop();o.x.pop();off(f[0])}$qv(o);return true};
const $qm=(o,n,a,prop)=>{const q=o.q;
if(n=="length")return $qn(o);if(n=="isEmpty")return $qn(o)==0;
if(q=="SlotMap")return $qk(o,n,a);if(n=="clear"&&!q.startsWith("Persistent")){o.l=[];o.x=[];o.k=new Map;o.n=0;$qv(o);return null}
switch(q){
case"Set":{const h=$hk(a[0]);switch(n){case"add":if(o.k.has(h))return false;o.k.set(h,[a[0]]);$qv(o);return true;
case"remove":if(!o.k.delete(h))return false;$qv(o);return true;case"contains":return o.k.has(h)}break}
case"Deque":switch(n){case"front":return o.l.length?o.l[0]:$qe(o,"front");case"back":return o.l.length?o.l[o.l.length-1]:$qe(o,"back");
case"pushFront":o.l.unshift(a[0]);$qv(o);return null;case"pushBack":o.l.push(a[0]);$qv(o);return null;
case"popFront":{if(!o.l.length)$qe(o,"popFront()");$qv(o);return o.l.shift()}case"popBack":{if(!o.l.length)$qe(o,"popBack()");$qv(o);return o.l.pop()}}break;
case"PriorityQueue":switch(n){case"push":{const p=$fn(a[1]);if(p===undefined||Number.isNaN(p))$E("FLET3002","push priority must be an Int or a Float other than NaN.");o.l.push([a[0],p,o.n++]);$qv(o);return null}
case"pop":case"peek":{if(!o.l.length)$qe(o,n+"()");let i=0;for(let j=1;j<o.l.length;j++)if(o.l[j][1]<o.l[i][1]||o.l[j][1]==o.l[i][1]&&o.l[j][2]<o.l[i][2])i=j;
const r=o.l[i][0];if(n=="pop"){o.l.splice(i,1);$qv(o)}return r}}break;
case"SortedSet":case"SortedMap":{const m=q=="SortedMap";switch(n){case"first":return o.l.length?o.l[0]:$qe(o,"first");case"last":return o.l.length?o.l[o.l.length-1]:$qe(o,"last");
case"add":case"set":{if(!$qa(o,a[0]))$E("FLET2508",`A ${q} orders numbers or Strings, one kind per collection, and cannot hold '${$ty(a[0])}' ${$Sh(a[0])} here.`);const i=$qp(o,a[0]),h=i<o.l.length&&$cmp(o.l[i],a[0])==0;
if(!h){o.l.splice(i,0,a[0]);if(m)o.x.splice(i,0,a[1]);$qv(o)}else if(m){o.x[i]=a[1];$qv(o)}return m?a[1]:!h}
case"remove":{const i=$qf(o,a[0]);if(i<0)return false;o.l.splice(i,1);if(m)o.x.splice(i,1);$qv(o);return true}
case"contains":case"containsKey":return $qf(o,a[0])>=0;case"get":{const i=$qf(o,a[0]);return i<0?a.length>1?a[1]:null:o.x[i]}
case"floor":{if(!$qa(o,a[0]))return null;const i=$qp(o,a[0]);return i<o.l.length&&$cmp(o.l[i],a[0])==0?o.l[i]:i>0?o.l[i-1]:null}
case"ceiling":{if(!$qa(o,a[0]))return null;const i=$qp(o,a[0]);return i<o.l.length?o.l[i]:null}case"range":return $qr(o,a[0],a[1])}break}
case"PersistentList":{const l=o.l;switch(n){case"get":{const i=$ix(l.length,a[0]);return i<0?a.length>1?a[1]:null:l[i]}
case"add":case"set":case"removeAt":{const r=$qc(o);if(n=="add")r.l.push(a[0]);else{const i=$ix(l.length,a[0]);if(i<0)$E("FLET2501","PersistentList index must be an Int within bounds.");if(n=="set")r.l[i]=a[1];else r.l.splice(i,1)}return r}
case"removeLast":{const r=$qc(o);if(!r.l.length)$qe(o,"removeLast()");r.l.pop();return r}
case"toList":return l.slice();case"contains":return $li(l,a[0])>=0;case"last":return l.length?l[l.length-1]:$qe(o,"last");case"first":return l.length?l[0]:$qe(o,"first")}break}
case"PersistentMap":{const h=$hk(a[0]);switch(n){case"get":return o.k.has(h)?o.k.get(h)[1]:a.length>1?a[1]:null;case"containsKey":return o.k.has(h);
case"set":{const r=$qc(o);r.k.set(h,[a[0],a[1]]);return r}case"remove":{const r=$qc(o);r.k.delete(h);return r}
case"toMap":return $M($pe(o))}break}}
$E("FLET3004",`Type '${q}' has no ${prop?"property":"method"} '${n}'.`)};
const $ql=i=>$E("FLET2509",`SlotMap has no live value for handle '${$Sh(i)}': it was removed, or never issued.`);
const $qg=(c,i)=>{if(c.q=="PersistentMap"||c.q=="SortedMap"){const f=c.q=="SortedMap"?$qf(c,i):-1,h=c.k.get($hk(i));return f>=0?c.x[f]:h?h[1]:$E("FLET2502",`${c.q} does not contain key '${$Sh(i)}'.`)}
if(c.q=="Deque"||c.q=="PersistentList"){const j=$ix(c.l.length,i);return j<0?$E("FLET2501",`${c.q} index must be an Int within bounds.`):c.l[j]}if(c.q=="SlotMap")return $qk(c,"contains",[i])?$qk(c,"get",[i]):$ql(i);$E("FLET2503",`Type '${c.q}' does not support indexing.`)};
const $qw=(c,i,v)=>{if(c.q=="Deque"){const j=$ix(c.l.length,i);if(j<0)$E("FLET2501","Deque index must be an Int within bounds.");c.l[j]=v;$qv(c)}else if(c.q=="SortedMap")$qm(c,"set",[i,v]);else if(c.q=="SlotMap"){if(!$qk(c,"set",[i,v]))$ql(i)}else $E("FLET2503",`Type '${c.q}' does not support indexed assignment.`);return v};
const $qz=k=>{QF=QF||{m:$qm,g:$qg,w:$qw,s:$qs,n:$qn,d:$qd};return new $Q(QK[k])};
// The helpers of froglet-lib.js for these values too: how they show, their type's name, whether they hold something.
// How a value shows (FletValue.ToDisplayString): a class's toString, a struct as its fields, at most 16384 characters,
// 4096 values and 256 levels, and what holds itself once.
let SHOWN=null;
const $Sh=v=>{if(SHOWN)return $ds(v,0);if(typeof v=="string"&&v.length<16371)return v;SHOWN={n:16370,e:4096,a:new Set,l:false};try{return $ds(v,0)}finally{SHOWN=null}};
const $da=t=>{const c=SHOWN;if(c.l||!t)return"";if(t.length<=c.n){c.n-=t.length;return t}let p=t.slice(0,c.n);if(/[\ud800-\udbff]$/.test(p))p=p.slice(0,-1);c.l=true;c.n=0;return p+"<output-limit>"};
const $dl=(v,o,l,z,d,f)=>{const c=SHOWN;let t=$da(o);for(let i=0;i<l.length&&!c.l;i++){if(i)t+=$da(", ");if(!c.l)t+=f?f(l[i]):$ds(l[i],d+1)}return c.l?t:t+$da(z)};
const $ds=(v,d)=>{const c=SHOWN;if(c.l)return"";if(d>=256||!c.e){c.l=true;c.n=0;return"<output-limit>"}c.e--;
if(v===null)return $da("null");if(typeof v=="function")return $da("<function>");if(typeof v!="object")return $da(String(v));if(v instanceof $F)return $da($fs(v.f));
if(v instanceof $W)return $da("<future>");if(v instanceof $Y)return $da((v.f===undefined?"":$fs(v.f))+v.u);if(v.e===1)return $da("Error(")+$da(v.c)+$da("): ")+$da(v.m);
const list=Array.isArray(v),named=v instanceof $R||v instanceof $N;if(!list&&!named&&!(v instanceof Map||v instanceof $O||v instanceof $Q))return $da($S(v));
if(named&&v instanceof $N&&!v.v.length)return $da(v.d.k[v.k]);
if(c.a.has(v))return $da(list?"[...]":v instanceof Map?"{...}":v instanceof $Q?QF.d(v,d,true):"<cycle>");c.a.add(v);
const pair=e=>$ds(e[0],d+1)+$da(": ")+$ds(e[1],d+1);let t;
if(list)t=$dl(v,"[",v,"]",d);else if(v instanceof Map)t=$dl(v,"{",[...v],"}",d,pair);else if(named)t=$dl(v,(v instanceof $R?v.d.n:v.d.k[v.k])+"(",v.v,")",d);
else if(v instanceof $Q)t=QF.d(v,d);else if(v.c.m.toString)t=$ds($hc(v,"toString"),d+1);else t=v.c.s?$dl(v,v.c.n+"(",v.f,")",d+1):$da("<"+v.c.n+" #"+v.i+">");
c.a.delete(v);return t};
const $tq=v=>v instanceof $Q?v.q:v instanceof $Y?v.f===undefined?"LengthUnit":"Length":v instanceof $W?"Future":$tn(v);
const $tb=v=>v instanceof $Q?QF.n(v)>0:v instanceof $W||$t(v);
const $qd=(c,d,cycle)=>{const q=c.q,b=/Set$|Map$/.test(q)&&q!="SlotMap",o=q+(b?"{":"["),z=b?"}":"]",pair=e=>$ds(e[0],d+1)+$da(": ")+(q=="PriorityQueue"?$da($fs(e[1])):$ds(e[1],d+1));
return cycle?o+"..."+z:q=="SortedMap"?$dl(c,o,c.l.map((k,i)=>[k,c.x[i]]),z,d,pair):q=="PersistentMap"?$dl(c,o,$pe(c),z,d,pair):q=="PriorityQueue"?$dl(c,o,c.l.slice().sort((a,b)=>a[1]-b[1]||a[2]-b[2]),z,d,pair):$dl(c,o,$qs(c),z,d)};
// A Future: r its Result once it is complete, g the function that waits for it and k the Future of the async function g is
// of, or null, w the others that wait, in twos as well, or null, t the timer it is of, -1 once it is stopped. What waits runs
// after the code that completes it has ended, in the order it asked, as the virtual machine runs its tasks. For cancel(), as
// froglet-rt.h says it: c what it waits for (1 for an async function that runs), a where the request is (1 for its next wait,
// 2 on its way, 3 asked of c, 4 it ended so), o whether something waited for it (2: nothing did, but the program cancelled it).
class $W{constructor(){this.r=this.g=this.k=this.w=this.c=null;this.t=this.a=0;this.o=false}}
let $wz=null;
const $wc=(f,r)=>{const g=f.g,k=f.k,w=f.w;f.r=r;if($wz)$wz.c(f,r);f.c=null;if(g){f.g=f.k=null;$wt(g,r);if(k)k.c=1}else if(r.k==1)$wu(f);
if(w){f.w=null;for(let i=0;i<w.length;i+=2){$wt(w[i],r);if(w[i+1])w[i+1].c=1}}};
// A failure nothing waits for is said once no sleep is left that could end in an await of it (FLET2032).
let SLEEPS=0;const LOST=[];const $wu=f=>{LOST.push(f);setTimeout($wl)};
const $wl=()=>{if(!SLEEPS)for(const f of LOST.splice(0))if(!f.o){const m="A Future failed and nothing awaited it: "+$msg(f.r.v[0]);console.error("froglet: FLET2032: "+m);const e=new Error(m);e.code="FLET2032";throw e}};
const $wt=(g,r)=>queueMicrotask(()=>{try{g(r)}catch(x){console.error("froglet: "+$msg($te(x)));throw x}});
let RESULT={n:"Result",k:["Ok","Err"]};
const $wd=(ok,v)=>new $N(RESULT,ok?0:1,[v]);
const $wa=(f,g,k)=>{if(!(f instanceof $W))$E("FLET2033",`await and then need a Future, but found ${$tn(f)}.`);f.o=true;const r=f.r;
if(r)$wt(g,r);else if(f.g)(f.w||(f.w=[])).push(g,k);else{f.g=g;f.k=k}if(k){k.c=r?1:f;if(k.a)$wz.a(k)}return null};
const $wq=f=>{clearTimeout(f.t);f.t=-1;SLEEPS--;if(LOST.length)setTimeout($wl)};
// cancel(), in $wz once a program calls it: s stops a Future (froglet-rt.c's froglet_future_stop, in its order), c is told of
// each Future that completes, a of each async function that was asked to stop and waits again. $wn: all that waits, in twos.
const $wn=f=>f.g?[f.g,f.k,...f.w||[]]:[];
const $wy={s(s){const r=$wd(false,$er("Cancelled","This Future was cancelled.")),q=[s];while(q.length){const f=q.pop(),c=f.c;if(f.r)continue;
if(c instanceof $W){if(c!==s&&!c.w){f.a=3;q.push(c)}else{const w=$wn(c);$wt(w.splice(w.indexOf(f)-1,2)[0],r);[c.g=null,c.k=null]=w;c.w=w.length>2?w.slice(2):null;f.c=1;f.a=2}continue}
if(c===1){if(f.a!=2)f.a=1;continue}
if(Array.isArray(c)){let alone=true;f.a=1;for(let i=c.length;i--;){const x=c[i];if(!(x instanceof $W)||x.r||c.indexOf(x)<i)continue;
if(x===s||$wn(x).length/2>c.filter(y=>y===x).length)alone=false;else q.push(x)}if(alone)continue}
if(f.t&&f.t!==-1)$wq(f);f.a=4;$wc(f,r);if(typeof c=="function")c()}},
c(f,r){const e=r.k==1&&$is(r.v[0],"Error")?r.v[0]:null,no=e&&(e.e===1?e.c:e.f[e.c.fn.indexOf("code")])=="Cancelled";if(f.o==2)f.o=no;
for(const k of $wn(f))if(k&&k.a==3)k.a=no?2:f.a==1?1:0},
a(k){if(k.a==2)k.a=0;else if(k.a==1&&k.c!==1){k.a=0;$wy.s(k)}}};
const $ws=d=>{const s=$fn(d);if(s===undefined)$E("FLET3002","sleep needs a Duration such as 250ms.");if(!Number.isFinite(s)||s>461168601842.73879)$E("FLET3002","sleep needs a finite Duration.");
const f=new $W,now=()=>globalThis.performance?.now?.()??Date.now(),end=now()+Math.max(0,s*1000),step=()=>{if(f.t===-1)return;const left=end-now();if(left>0){f.t=setTimeout(step,Math.min(2147483647,Math.ceil(left)));return}SLEEPS--;f.t=0;$wc(f,$wd(true,null));if(LOST.length)setTimeout($wl)};SLEEPS++;f.t=setTimeout(step,Math.min(2147483647,Math.max(0,Math.ceil(s*1000))));return f};
// The value a place of this type holds: an Int given to a Float place is a Float (the virtual machine's StoreAs).
const $fa=(v,t)=>(typeof v=="number"||typeof v=="bigint")&&t.startsWith("Float")?new $F(Number(v)):v;
// A value as the page writer writes it (PageWriter.flet's constantJson): a module constant, or a field's default value
// (the value itself, as FletField.DefaultValue holds it, not a constant's index): {"F": text} a Float, {"I": text} an
// Int past 2^53, {"L": text, "U": unit} a Length, else the JSON value.
// A Length: f its number, u its unit ("px"); a LengthUnit is the same without a number.
class $Y{constructor(f,u){this.f=f;this.u=u}}
const $yf=(f,u)=>Number.isFinite(f)?new $Y(f,u):$E("FLET2003","Length arithmetic overflow.");
const $yx=(o,a,b)=>{const x=$fn(a),y=$fn(b);
if(a instanceof $Y&&b instanceof $Y&&(o=="+"||o=="-"))return a.u!==b.u?$E("FLET2001",`Length arithmetic requires matching units, found '${a.u}' and '${b.u}'.`):$yf(o=="+"?a.f+b.f:a.f-b.f,a.u);
if(a instanceof $Y&&y!==undefined&&(o=="*"||o=="/"))return o=="/"&&y===0?$E("FLET2002","Division by zero."):$yf(o=="*"?a.f*y:a.f/y,a.u);
if(b instanceof $Y&&x!==undefined&&o=="*")return $yf(x*b.f,b.u);
$E("FLET2001",`Operator '${o}' is not defined for '${$tq(a)}' and '${$tq(b)}'.`)};
const $xa=(o,a,b)=>a instanceof $Y||b instanceof $Y?$yx(o,a,b):$X(o,a,b);
// Equality (FletValue.Equals): an object is itself unless its class has equals, a struct its fields, a persistent
// collection its items; a List, a Map and the other collections are themselves.
const $xe=(a,b)=>{if(a===b)return!(a instanceof $F)||$q(a,b);if(typeof a!="object"||typeof b!="object"||a===null||b===null||a instanceof $F||b instanceof $F)return $q(a,b);
if(a instanceof $R||a instanceof $N)return a.d===b.d&&a.k===b.k&&a.v.every((x,i)=>$xe(x,b.v[i]));if(a instanceof $Y)return b instanceof $Y&&a.u===b.u&&a.f===b.f;
if(a instanceof $O)return b instanceof $O&&a.c===b.c&&(a.c.m.equals?$hc(a,"equals",b)===true:!!a.c.s&&a.f.every((x,i)=>$xe(x,b.f[i])));
return a instanceof $Q&&b instanceof $Q&&a.q==b.q&&a.q[1]=="e"&&$hk(a)===$hk(b)};
const $li=(l,x)=>x===null||typeof x!="object"?$lx(l,x):l.findIndex(y=>$xe(y,x));
const $kv=c=>c!==null&&typeof c=="object"?("F" in c?new $F(Number(c.F)):"L" in c?new $Y(Number(c.L),c.U):"I" in c?BigInt(c.I):null):c;

// std.dom: the flat natives the compiler calls (receiver first), as DomApi.cs writes them for the web.
const $tog=(e,n,f)=>{const r=$fl.toggleAttribute(e,n,f);if(n=="checked"&&"checked" in e&&e.checked!==r)e.checked=r;return r};
const $sat=(e,n,v)=>{$fl.setAttribute(e,n,v);if(n=="value"&&"value" in e&&e.value!==v)e.value=v;return null};
const D="std.dom.";
// std.math (FROGLET_SPEC.md 13.8) is the browser's Math, but for round (half away from zero) and pow (C's), as on every
// backend. std.webgl is the browser's own WebGL2: its objects are used as they are, their members through $mem, and the
// table holds what is not a member of one. $gv is a Froglet value as the browser takes it, $gr what the browser gives
// back. onPixels gives the size of an element in pixels of the screen, exact where the browser says it, else its size
// times the density. onContent says that elements came into one or left it. loadBytes gives the bytes behind an address,
// or null when there are none, when the site refuses this page, or past the length it is given, where it stops reading;
// imageOf the image held in bytes, or null. copyPicture takes the bottom left corner of its canvas, where WebGL draws a picture smaller than
// it. A matrix is 16 numbers, column after column, computed in place: `into` may be one of the others; matrixPlace is the
// size, then the turns around x, y and z, then the position.
const $ma=(f,x)=>new $F(f($fu(x)));
const $gv=v=>v instanceof $F?v.f:typeof v=="bigint"?Number(v):Array.isArray(v)?v.map($gv):v instanceof Map?Object.fromEntries([...v].map(([k,x])=>[k,$gv(x)])):v;
const $gr=v=>v===undefined?null:typeof v=="number"&&!Number.isInteger(v)?new $F(v):v;
const $gc=(f,...a)=>{try{f(...a.slice(0,f.length))}catch(x){console.error("froglet: "+$msg($te(x)))}};
const $gf=f=>typeof f=="function"?f:$E("FLET2028","A callback must be a function.");
const $at=v=>v===undefined?v:Number(v);
const $nl=l=>Array.isArray(l)?l.map(x=>typeof x=="number"?x:x instanceof $F?x.f:typeof x=="bigint"||typeof x=="boolean"?Number(x):$E("FLET3002","An array holds numbers.")):l;
const $ga=(t,v)=>{if(typeof v=="number"||typeof v=="bigint"?v<0||v>268435456:!(Array.isArray(v)||ArrayBuffer.isView(v)))$E("FLET3002",`${t.name} takes a length from 0 to 268435456, a List or another array.`);return new t(typeof v=="bigint"?Number(v):$nl(v))};
const $mt=new Float64Array(16);
const $m4=(...l)=>{for(const m of l)if(!(m instanceof Float32Array)||m.length!==16)$E("FLET3002","A matrix is a Float32Array of 16 numbers.")};
// The values min and max choose from.
const $al=(c,n)=>{const l=c instanceof $Q&&(c.q=="Set"||c.q=="Deque")?QF.s(c):Array.isArray(c)?c:$E("FLET3002",`${n} with one argument expects a List, Set or Deque of numbers, but received '${$ty(c)}'.`);for(const x of l)if($fn(x)===undefined)$E("FLET3002",`${n} expects a collection of numbers, but it holds a '${$ty(x)}'.`);return l.length?l:$E("FLET2507",`${n}() requires a non-empty collection.`)};
const $nb=(a,b,n)=>{if($fn(a)===undefined||$fn(b)===undefined)$E("FLET3002",`${n} expects two numbers or one List, Set or Deque of numbers, but received '${$ty(a)}' and '${$ty(b)}'.`)};
// A page has no machine to ask: std.system, std.project and std.unbound say so beforehand (available) and a call fails.
const $no=(m,w)=>$E("FLET3006",`std.${m}: a web page cannot ${w}.`);
// The bytes of a List<UInt8>, for fromUtf8.
const $by=b=>Uint8Array.from(b,(x,i)=>$I(x)&&x>=0&&x<=255?Number(x):$E("FLET2005",`fromUtf8 expects bytes from 0 to 255; element ${i} is not one.`));
const NATIVE={
[D+"document"]:()=>document,[D+"window"]:()=>window,[D+"console"]:()=>console,[D+"history"]:()=>history,[D+"location"]:()=>location,
[D+"setTimeout"]:(f,d)=>$fl.timer(f,d,false),[D+"setInterval"]:(f,d)=>$fl.timer(f,d,true),
[D+"clearTimeout"]:i=>$fl.clear(i),[D+"clearInterval"]:i=>$fl.clear(i),[D+"send"]:(c,p)=>$fl.send(c,p),
[D+"onMessage"]:f=>$fl.onMessage(f),[D+"__nodeKey"]:e=>$fl.key(e),[D+"__bindJson"]:(e,j)=>$fg($nn(e),j),
[D+"$Document.getElementById"]:(d,i)=>$nn(d).getElementById(i),[D+"$Document.querySelector"]:(d,s)=>$nn(d).querySelector(s),
[D+"$Document.querySelectorAll"]:(d,s)=>Array.from($nn(d).querySelectorAll(s)),[D+"$Document.createElement"]:(d,t)=>$fl.create($nn(d),t),
[D+"$Document.createTextNode"]:(d,t)=>$nn(d).createTextNode(t),[D+"$Document.createDocumentFragment"]:d=>$nn(d).createDocumentFragment(),
[D+"$Document.body"]:d=>$nn(d).body,[D+"$Document.documentElement"]:d=>$nn(d).documentElement,[D+"$Document.title"]:d=>$nn(d).title,
[D+"$Document.title="]:(d,v)=>($nn(d).title=v),[D+"$Document.activeElement"]:d=>$fl.active($nn(d)),
[D+"$Element.textContent"]:e=>$nn(e).textContent,[D+"$Element.textContent="]:(e,v)=>$fl.text($nn(e),v),
[D+"$Element.id"]:e=>$nn(e).id,[D+"$Element.id="]:(e,v)=>($nn(e).id=v),[D+"$Element.className"]:e=>$nn(e).className,
[D+"$Element.className="]:(e,v)=>($nn(e).className=v),[D+"$Element.tagName"]:e=>$nn(e).tagName,
[D+"$Element.getAttribute"]:(e,n)=>$nn(e).getAttribute(n),[D+"$Element.setAttribute"]:(e,n,v)=>$sat($nn(e),n,v),
[D+"$Element.removeAttribute"]:(e,n)=>$nn(e).removeAttribute(n),[D+"$Element.hasAttribute"]:(e,n)=>$nn(e).hasAttribute(n),
[D+"$Element.toggleAttribute"]:(e,n,f)=>$tog($nn(e),n,f),[D+"$Element.classList"]:e=>$nn(e).classList,[D+"$Element.style"]:e=>$nn(e).style,
[D+"$Element.append"]:(e,n)=>$fl.append($nn(e),n),[D+"$Element.appendChild"]:(e,n)=>$fl.appendChild($nn(e),n),
[D+"$Element.prepend"]:(e,n)=>$fl.prepend($nn(e),n),[D+"$Element.remove"]:e=>$nn(e).remove(),[D+"$Element.replaceChildren"]:e=>$fl.empty($nn(e)),
[D+"$Element.insertBefore"]:(e,n,c)=>$fl.insertBefore($nn(e),n,c===undefined?null:c),[D+"$Element.replaceWith"]:(e,n)=>$fl.replaceWith($nn(e),n),
[D+"$Element.before"]:(e,n)=>$fl.before($nn(e),n),[D+"$Element.after"]:(e,n)=>$fl.after($nn(e),n),
[D+"$Element.querySelector"]:(e,s)=>$nn(e).querySelector(s),[D+"$Element.querySelectorAll"]:(e,s)=>Array.from($nn(e).querySelectorAll(s)),
[D+"$Element.closest"]:(e,s)=>$fl.closest($nn(e),s),[D+"$Element.matches"]:(e,s)=>$fl.matches($nn(e),s),
[D+"$Element.parentElement"]:e=>$nn(e).parentElement,[D+"$Element.children"]:e=>Array.from($nn(e).children),
[D+"$Element.firstElementChild"]:e=>$nn(e).firstElementChild,[D+"$Element.lastElementChild"]:e=>$nn(e).lastElementChild,
[D+"$Element.nextElementSibling"]:e=>$nn(e).nextElementSibling,[D+"$Element.previousElementSibling"]:e=>$nn(e).previousElementSibling,
[D+"$Element.childElementCount"]:e=>$nn(e).childElementCount,[D+"$Element.cloneNode"]:(e,d)=>$nn(e).cloneNode(d),
[D+"$Element.content"]:e=>$fl.content($nn(e)),[D+"$Element.dataset"]:e=>$nn(e),
[D+"$Element.value"]:e=>$fl.value($nn(e)),[D+"$Element.value="]:(e,v)=>$fl.setValue($nn(e),v),
[D+"$Element.checked"]:e=>$nn(e).checked===true,[D+"$Element.checked="]:(e,v)=>($nn(e).checked=v),
[D+"$Element.disabled"]:e=>$nn(e).hasAttribute("disabled"),[D+"$Element.disabled="]:(e,v)=>$fl.flag($nn(e),"disabled",v),
[D+"$Element.hidden"]:e=>$nn(e).hasAttribute("hidden"),[D+"$Element.hidden="]:(e,v)=>$fl.flag($nn(e),"hidden",v),
[D+"$Element.focus"]:e=>$fl.focus($nn(e)),[D+"$Element.blur"]:e=>$fl.blur($nn(e)),
[D+"$Element.scrollIntoView"]:e=>$nn(e).scrollIntoView({block:"nearest",inline:"nearest"}),
[D+"$Element.scrollTop"]:e=>Math.round($nn(e).scrollTop),[D+"$Element.scrollTop="]:(e,v)=>($nn(e).scrollTop=v),
[D+"$Element.scrollLeft"]:e=>Math.round($nn(e).scrollLeft),[D+"$Element.scrollLeft="]:(e,v)=>($nn(e).scrollLeft=v),
[D+"$Element.clientWidth"]:e=>$nn(e).clientWidth,[D+"$Element.clientHeight"]:e=>$nn(e).clientHeight,
[D+"$Element.offsetLeft"]:e=>Math.round($nn(e).offsetLeft??0),[D+"$Element.offsetTop"]:e=>Math.round($nn(e).offsetTop??0),
[D+"$Element.offsetWidth"]:e=>Math.round($nn(e).offsetWidth??0),[D+"$Element.offsetHeight"]:e=>Math.round($nn(e).offsetHeight??0),
[D+"$Element.getBoundingClientRect"]:e=>$nn(e).getBoundingClientRect(),
[D+"$DOMRect.left"]:r=>Math.round(r.left),[D+"$DOMRect.x"]:r=>Math.round(r.x),[D+"$DOMRect.top"]:r=>Math.round(r.top),
[D+"$DOMRect.y"]:r=>Math.round(r.y),[D+"$DOMRect.width"]:r=>Math.round(r.width),[D+"$DOMRect.height"]:r=>Math.round(r.height),
[D+"$DOMRect.right"]:r=>Math.round(r.right),[D+"$DOMRect.bottom"]:r=>Math.round(r.bottom),
[D+"$DOMTokenList.add"]:(l,t)=>l.add(t),[D+"$DOMTokenList.remove"]:(l,t)=>l.remove(t),
[D+"$DOMTokenList.toggle"]:(l,t,f)=>f===undefined?l.toggle(t):l.toggle(t,f),[D+"$DOMTokenList.contains"]:(l,t)=>l.contains(t),
[D+"$DOMTokenList.replace"]:(l,a,b)=>l.replace(a,b),
[D+"$DOMStringMap.get"]:(e,n)=>$fl.dget(e,n),[D+"$DOMStringMap.set"]:(e,n,v)=>$fl.dset(e,n,v),
[D+"$DOMStringMap.delete"]:(e,n)=>$fl.ddel(e,n),[D+"$DOMStringMap.has"]:(e,n)=>$fl.dhas(e,n),
[D+"$Text.data"]:t=>$nn(t).data,[D+"$Text.data="]:(t,v)=>$fl.tdata($nn(t),v),[D+"$Text.textContent"]:t=>$nn(t).data,
[D+"$Text.textContent="]:(t,v)=>$fl.tdata($nn(t),v),[D+"$Text.remove"]:t=>$nn(t).remove(),[D+"$Text.parentElement"]:t=>$nn(t).parentElement,
[D+"$Node.remove"]:n=>($nn(n).remove&&n.remove(),null),
[D+"$DocumentFragment.textContent"]:f=>$nn(f).textContent,[D+"$DocumentFragment.append"]:(f,n)=>$fl.append($nn(f),n),
[D+"$DocumentFragment.prepend"]:(f,n)=>$fl.prepend($nn(f),n),[D+"$DocumentFragment.replaceChildren"]:f=>$nn(f).replaceChildren(),
[D+"$DocumentFragment.querySelector"]:(f,s)=>$nn(f).querySelector(s),[D+"$DocumentFragment.querySelectorAll"]:(f,s)=>Array.from($nn(f).querySelectorAll(s)),
[D+"$DocumentFragment.children"]:f=>Array.from($nn(f).children),[D+"$DocumentFragment.firstElementChild"]:f=>$nn(f).firstElementChild,
[D+"$DocumentFragment.lastElementChild"]:f=>$nn(f).lastElementChild,[D+"$DocumentFragment.childElementCount"]:f=>$nn(f).childElementCount,
[D+"$DocumentFragment.cloneNode"]:(f,d)=>$nn(f).cloneNode(d),
[D+"$CSSStyleDeclaration.setProperty"]:(s,p,v)=>$fl.setStyle(s,p,v),[D+"$CSSStyleDeclaration.removeProperty"]:(s,p)=>s.removeProperty(p),
[D+"$CSSStyleDeclaration.getPropertyValue"]:(s,p)=>s.getPropertyValue(p),
[D+"$Event.type"]:e=>e.type,[D+"$Event.target"]:e=>$fl.element(e.target),[D+"$Event.currentTarget"]:e=>$fl.element(e.currentTarget),
[D+"$Event.key"]:e=>e.key??"",[D+"$Event.code"]:e=>e.code??"",[D+"$Event.shiftKey"]:e=>e.shiftKey===true,
[D+"$Event.ctrlKey"]:e=>e.ctrlKey===true,[D+"$Event.altKey"]:e=>e.altKey===true,[D+"$Event.metaKey"]:e=>e.metaKey===true,
[D+"$Event.clientX"]:e=>Math.round(e.clientX??0),[D+"$Event.clientY"]:e=>Math.round(e.clientY??0),[D+"$Event.button"]:e=>e.button??0,
[D+"$Event.deltaY"]:e=>Math.round(e.deltaY??0),[D+"$Event.deltaX"]:e=>Math.round(e.deltaX??0),
[D+"$Event.preventDefault"]:e=>e.preventDefault(),[D+"$Event.stopPropagation"]:e=>e.stopPropagation(),
[D+"$Event.data"]:e=>e.data??null,[D+"$Event.detail"]:e=>e.detail??0,[D+"$Event.repeat"]:e=>e.repeat===true,
[D+"$Event.state"]:e=>typeof e.state=="string"?e.state:null,[D+"$Event.oldURL"]:e=>e.oldURL??"",[D+"$Event.newURL"]:e=>e.newURL??"",
[D+"$Window.innerWidth"]:w=>w.innerWidth,[D+"$Window.innerHeight"]:w=>w.innerHeight,
[D+"$History.pushState"]:(h,s,u)=>h.pushState(s,"",u),[D+"$History.replaceState"]:(h,s,u)=>h.replaceState(s,"",u),
[D+"$History.back"]:h=>h.back(),[D+"$History.length"]:h=>h.length,[D+"$History.state"]:h=>typeof h.state=="string"?h.state:null,
[D+"$Location.pathname"]:l=>l.pathname,[D+"$Location.search"]:l=>l.search,[D+"$Location.hash"]:l=>l.hash,
[D+"$Location.hash="]:(l,v)=>(l.hash=v),[D+"$Location.href"]:l=>l.href,
[D+"$Console.log"]:(c,v)=>$fl.log(v),[D+"$Console.error"]:(c,v)=>$fl.error(v),
// std.project, std.system, std.unbound, std.memory and std.platform in a page, as the C# frog's web build has them
// (StandardProjectModule.cs and its like): a window of frog's shows its notice, and a page measures no memory.
// Not a function of the language: a field that starts as an empty Set or the like (PageWriter.flet's classJson).
"froglet.collection":$qz,
"nativeproject.available":()=>false,"nativeproject.ask":()=>$no("project","run frog"),
"nativesystem.available":()=>false,"nativesystem.ask":()=>$no("system","read the machine it runs on"),
"nativeunbound.available":()=>false,"nativeunbound.ask":()=>$no("unbound","run unbound-electron"),
"nativememory.collect":()=>0,"nativememory.collectFor":()=>0,"nativememory.bytes":()=>-1,"nativememory.underPressure":()=>false,
"nativeplatform.name":()=>"web","nativeplatform.form":()=>$pf(),
"std.trace.mark":(n,d)=>$tr.mark(n,d),"std.trace.measure":(n,f)=>$tr.measure(n,f),"std.trace.plot":(n,v)=>$tr.plot(n,v),
"std.trace.frame":n=>$tr.frame(n),"std.trace.report":r=>$tr.report(r),
"std.toUtf8":s=>[...new TextEncoder().encode($sa(s,"toUtf8 expects a String."))],"std.fromUtf8":b=>new TextDecoder("utf-8",{ignoreBOM:true}).decode($by(b)),
"std.json.parse":s=>$fj.parse(s),"std.json.tryParse":s=>$fj.tryParse(s),"std.json.quote":s=>JSON.stringify(s),
"std.json.$Json.get":(j,k)=>$fj.get($nn(j),k),"std.json.$Json.at":(j,i)=>$fj.at($nn(j),i),"std.json.$Json.has":(j,k)=>$fj.has($nn(j),k),
"std.json.$Json.keys":j=>$fj.keys($nn(j)),"std.json.$Json.items":j=>$fj.items($nn(j)),"std.json.$Json.length":j=>$fj.length($nn(j)),
"std.json.$Json.text":j=>$fj.text($nn(j)),"std.json.$Json.int":j=>$fj.int($nn(j)),"std.json.$Json.float":j=>$fj.float($nn(j)),"std.json.$Json.bool":j=>$fj.bool($nn(j)),
"std.json.$Json.isNull":j=>$fj.kind($nn(j))==0,"std.json.$Json.isString":j=>$fj.kind($nn(j))==3,"std.json.$Json.isNumber":j=>$fj.kind($nn(j))==2,
"std.json.$Json.isArray":j=>$fj.kind($nn(j))==4,"std.json.$Json.isObject":j=>$fj.kind($nn(j))==5,
"std.print":(...a)=>{console.log(a.map($Sh).join(" "));return null},"std.str":$Sh,"std.String":$Sh,"std.len":v=>v instanceof $Q&&!/^Pe|^Sl/.test(v.q)?QF.n(v):typeof v=="string"||Array.isArray(v)||v instanceof Map?$L(v):$E("FLET3002",`len expects a String or a collection, but received '${$ty(v)}'.`),"std.typeOf":$ty,"std.sleep":$ws,"std.time.sleep":$ws,
"std.Int":v=>$I(v)?v:$fI(v),"std.Float":v=>new $F($fF(v)),
"std.min":(a,b)=>b===undefined?$al(a,"min").reduce((x,y)=>$mn(x,y)):($nb(a,b,"min"),$mn(a,b)),"std.max":(a,b)=>b===undefined?$al(a,"max").reduce((x,y)=>$mx(x,y)):($nb(a,b,"max"),$mx(a,b)),
"std.clamp":(v,a,b)=>[v,a,b].some(x=>$fn(x)===undefined)?$E("FLET3002",`clamp expects three numbers, but received '${$ty(v)}', '${$ty(a)}' and '${$ty(b)}'.`):v instanceof $F||a instanceof $F||b instanceof $F?new $F($fc($fn(v),$fn(a),$fn(b))):a>b?$E("FLET3002",`clamp requires minimum <= maximum, neither of them NaN, but received ${a} and ${b}.`):$cl(v,a,b),
"std.panic":m=>$E("FLET2010",m),"std.assert":(c,m)=>$as(c,m),"std.range":(a,b,s=1)=>{if(typeof a!="bigint"&&typeof b!="bigint"&&typeof s!="bigint"&&(b-a)/s<=1e6)return $rg(a,b,s);$rs(s);let i=BigInt(a);const z=BigInt(b),p=BigInt(s),n=(z-i+(p>0n?p-1n:p+1n))/p,l=[];if(n>2147483591n)$E("FLET3002","range would make a List longer than the longest List.");for(;p>0n?i<z:i>z;i+=p)l.push($fI(i)<=9007199254740991n&&i>=-9007199254740991n?Number(i):i);return l},"std.now":()=>new $F($nw()),
"std.cpuCount":()=>globalThis.navigator?.hardwareConcurrency||1,
"nativemath.sqrt":x=>$ma(Math.sqrt,x),"nativemath.sin":x=>$ma(Math.sin,x),"nativemath.cos":x=>$ma(Math.cos,x),"nativemath.tan":x=>$ma(Math.tan,x),"nativemath.exp":x=>$ma(Math.exp,x),"nativemath.log":x=>$ma(Math.log,x),"nativemath.log10":x=>$ma(Math.log10,x),"nativemath.abs":x=>$ma(Math.abs,x),"nativemath.floor":x=>$ma(Math.floor,x),"nativemath.ceil":x=>$ma(Math.ceil,x),
"nativemath.round":x=>$ma($rn,x),"nativemath.atan2":(y,x)=>new $F(Math.atan2($fu(y),$fu(x))),
"nativemath.hypot":(x,y)=>new $F(Math.hypot($fu(x),$fu(y))),"nativemath.pow":(x,y)=>new $F($pw($fu(x),$fu(y))),
"nativemath.isNaN":x=>Number.isNaN($fu(x)),"nativemath.isFinite":x=>Number.isFinite($fu(x)),
"std.webgl.Float32Array":v=>$ga(Float32Array,v),"std.webgl.Int32Array":v=>$ga(Int32Array,v),"std.webgl.Uint32Array":v=>$ga(Uint32Array,v),"std.webgl.Uint16Array":v=>$ga(Uint16Array,v),"std.webgl.Uint8Array":v=>$ga(Uint8Array,v),
"std.webgl.webgl2":(c,o)=>$nn(c).getContext?c.getContext("webgl2",$gv(o??null)??undefined):null,
"std.webgl.requestAnimationFrame":f=>{$gf(f);return requestAnimationFrame(t=>$gc(f,new $F(t)))},
"std.webgl.cancelAnimationFrame":n=>(cancelAnimationFrame(n),null),
"std.webgl.onScreen":(e,f)=>{$gf(f);new IntersectionObserver(l=>$gc(f,l[l.length-1].isIntersecting)).observe($nn(e));return null},
"std.webgl.onPixels":(e,f)=>{$gf(f);const o=new ResizeObserver(l=>{const b=l[l.length-1],d=b.devicePixelContentBoxSize?.[0],c=b.contentBoxSize[0],r=globalThis.devicePixelRatio||1;
$gc(f,d?d.inlineSize:Math.round(c.inlineSize*r),d?d.blockSize:Math.round(c.blockSize*r))});
try{o.observe($nn(e),{box:"device-pixel-content-box"})}catch{o.observe(e)}return null},
"std.webgl.onContent":(e,f)=>{$gf(f);new MutationObserver(()=>$gc(f)).observe($nn(e),{childList:true,subtree:true});return null},
"std.webgl.loadBytes":(u,m,f)=>{$gf(f);(async()=>{const r=await fetch(u);if(!r.ok||!r.body)return null;const d=r.body.getReader(),k=[];let n=0;
for(;;){const p=await d.read();if(p.done)break;n+=p.value.length;if(n>Number(m)){d.cancel();return null}k.push(p.value)}
const o=new Uint8Array(n);let i=0;for(const p of k){o.set(p,i);i+=p.length}return o})().catch(()=>null).then(b=>$gc(f,b));return null},
"std.webgl.imageOf":(b,t,f)=>{$gf(f);Promise.resolve().then(()=>createImageBitmap(new Blob([b],{type:t}))).catch(()=>null).then(i=>$gc(f,i));return null},
"std.webgl.lessMotion":()=>matchMedia("(prefers-reduced-motion: reduce)").matches,
"std.webgl.copyPicture":(a,b,w,h)=>{if(b.width!==w)b.width=w;if(b.height!==h)b.height=h;const c=b.getContext("2d");c.globalCompositeOperation="copy";c.drawImage(a,0,a.height-h,w,h,0,0,w,h);return null},
"std.webgl.matrixProduct":(o,a,b)=>{$m4(o,a,b);const t=$mt;for(let c=0;c<16;c+=4)for(let r=0;r<4;r++)t[c+r]=a[r]*b[c]+a[4+r]*b[c+1]+a[8+r]*b[c+2]+a[12+r]*b[c+3];o.set(t);return null},
"std.webgl.matrixInverse":(o,m)=>{$m4(o,m);const t=$mt,p=(a,b,c,d)=>m[a]*m[b]-m[c]*m[d],
a=p(0,5,1,4),b=p(0,6,2,4),c=p(0,7,3,4),d=p(1,6,2,5),e=p(1,7,3,5),f=p(2,7,3,6),g=p(8,13,9,12),h=p(8,14,10,12),i=p(8,15,11,12),j=p(9,14,10,13),k=p(9,15,11,13),l=p(10,15,11,14),q=a*l-b*k+c*j+d*i-e*h+f*g;
if(!q||!Number.isFinite(q))return false;
t[0]=m[5]*l-m[6]*k+m[7]*j;t[1]=m[2]*k-m[1]*l-m[3]*j;t[2]=m[13]*f-m[14]*e+m[15]*d;t[3]=m[10]*e-m[9]*f-m[11]*d;
t[4]=m[6]*i-m[4]*l-m[7]*h;t[5]=m[0]*l-m[2]*i+m[3]*h;t[6]=m[14]*c-m[12]*f-m[15]*b;t[7]=m[8]*f-m[10]*c+m[11]*b;
t[8]=m[4]*k-m[5]*i+m[7]*g;t[9]=m[1]*i-m[0]*k-m[3]*g;t[10]=m[12]*e-m[13]*c+m[15]*a;t[11]=m[9]*c-m[8]*e-m[11]*a;
t[12]=m[5]*h-m[4]*j-m[6]*g;t[13]=m[0]*j-m[1]*h+m[2]*g;t[14]=m[13]*b-m[12]*d-m[14]*a;t[15]=m[8]*d-m[9]*b+m[10]*a;
for(let n=0;n<16;n++)o[n]=t[n]/q;return true},
"std.webgl.matrixPlace":(o,...v)=>{$m4(o);const[x,y,z,a,b,c,u,v2,w]=v.map($fu),A=Math.cos(a),B=Math.sin(a),C=Math.cos(b),D=Math.sin(b),E=Math.cos(c),F=Math.sin(c);
o[0]=C*E*u;o[1]=C*F*u;o[2]=-D*u;o[3]=0;o[4]=(B*D*E-A*F)*v2;o[5]=(B*D*F+A*E)*v2;o[6]=B*C*v2;o[7]=0;
o[8]=(A*D*E+B*F)*w;o[9]=(A*D*F-B*E)*w;o[10]=A*C*w;o[11]=0;o[12]=x;o[13]=y;o[14]=z;o[15]=1;return null},
"std.webgl.matrixReach":(m,...v)=>{$m4(m);const s=v.pop();if(!(s instanceof Float32Array)||s.length<27)throw $E("FLET3002","A sight is a Float32Array of 27 numbers: six sides of four, then the eye.");
const[x,y,z,r]=v.map($fu),X=m[0]*x+m[4]*y+m[8]*z+m[12],Y=m[1]*x+m[5]*y+m[9]*z+m[13],Z=m[2]*x+m[6]*y+m[10]*z+m[14],q=c=>m[c]*m[c]+m[c+1]*m[c+1]+m[c+2]*m[c+2],k=-r*Math.sqrt(Math.max(q(0),q(4),q(8)));
for(let i=0;i<24;i+=4)if(s[i]*X+s[i+1]*Y+s[i+2]*Z+s[i+3]<k)return new $F(-1);return new $F((X-s[24])**2+(Y-s[25])**2+(Z-s[26])**2)}};
// std.dom.$Element.addEventListener and the like: the listener helpers of every type that has them.
for(const t of["Document","Element","Window"]){NATIVE[D+"$"+t+".addEventListener"]=(o,y,f)=>$fl.on($nn(o),y,f);NATIVE[D+"$"+t+".removeEventListener"]=(o,y,f)=>$fl.off($nn(o),y,f)}

// List.resize (StandardFletModule.ListResize): cut to n elements, or `v` added until there are n.
const $lz=(o,n,v)=>{if(!$I(n)||n<0||n>2147483591)$E("FLET3002","resize expects a length from 0 to 2147483591.");
if(n<o.length)return $lt(o,n);if(n>o.length){while(o.length<n)o.push(v);$V(o)}return null};
// The members of the values that are not objects of a class: String, List, Map, Int, Float and Error (the virtual
// machine's native members of these types), found by the value's kind when the page runs. An Error is froglet-lib.js's
// {c, m, e: 1} ($er): its code and message are c and m.
const $cmp=(a,b)=>a instanceof $Y&&b instanceof $Y?a.u!==b.u?$E("FLET2001","Length comparison requires matching units."):a.f<b.f?-1:a.f>b.f?1:0:typeof a=="string"&&typeof b=="string"?(a<b?-1:a>b?1:0):$C("<",a,b)?-1:$C(">",a,b)?1:$C("==",a,b)?0:NaN;
// Upper and lower case letter by letter, as the virtual machine: JavaScript makes two letters of some, and I and S of ı and ſ.
const $vc=(f,g)=>s=>s.replace(/[A-Za-z]+|[^\0-\x7f]/gu,c=>{const u=f(c);return u.length==c.length&&c!="ı"&&c!="ſ"?u:g(c,c.charCodeAt(0))});
const $vu=$vc(c=>c.toUpperCase(),(c,k)=>k>8063&&k<8112?String.fromCharCode(k|8):k==8115||k==8131||k==8179?String.fromCharCode(k+9):c);const $vl=$vc(c=>c.toLowerCase(),c=>c);
const $mem=(o,n,a,prop)=>{
if(typeof o=="string")switch(n){
case"length":return o.length;case"isEmpty":return o.length===0;case"value":return o;
case"utf8Length":return new TextEncoder().encode(o).length;
case"contains":return o.includes($sa(a[0],"contains expects a String argument."));case"startsWith":return o.startsWith(a[0]);
case"endsWith":return o.endsWith(a[0]);case"indexOf":return o.indexOf(a[0]);case"lastIndexOf":return o.lastIndexOf(a[0]);
case"substring":return $ss(o,a[0],a[1]);case"replace":return $sr(o,a[0],a[1]);case"trim":return $st(o);
case"trimStart":return o.replace(/^\s+/,"");case"trimEnd":return o.replace(/\s+$/,"");
case"toUpper":return $vu(o);case"toLower":return $vl(o);case"split":return o.split(a[0]);
// `s * n` reaches here as `s.repeat(n)`, lowered by the compiler; a negative count is FLET3002 on every backend.
case"repeat":return a[0]<0?$E("FLET3002","repeat expects a count of zero or more."):o.repeat(Number(a[0]));
case"padStart":return o.padStart(Number(a[0]),a[1]===undefined?" ":a[1]);
case"padEnd":return o.padEnd(Number(a[0]),a[1]===undefined?" ":a[1]);case"charAt":return o.charAt(a[0]);
case"chars":return Array.from(o);case"toString":return o}
else if(Array.isArray(o))switch(n){
case"length":return o.length;case"isEmpty":return o.length===0;case"last":return $ll(o);
case"first":return o.length?o[0]:$E("FLET2507","first requires a non-empty List.");
case"add":return $la(o,a[0]);case"addAll":for(const x of a[0])o.push(x);$V(o);return null;
case"insert":{const i=a[0];if(typeof i!="number"||i<0||i>o.length)$E("FLET3002","insert index must be within the List bounds.");o.splice(i,0,a[1]);$V(o);return null}
case"removeAt":return $lr(o,a[0]);case"remove":{const i=$li(o,a[0]);if(i<0)return false;o.splice(i,1);$V(o);return true}
case"contains":return $li(o,a[0])>=0;case"indexOf":return $li(o,a[0]);case"clear":return $lk(o);case"pop":return $lp(o);
case"truncate":return $lt(o,a[0]);case"resize":return $lz(o,a[0],a[1]);case"sort":return a.length?$lo(o,a[0]):$lo(o);case"reverse":o.reverse();$V(o);return null;
case"join":return o.map(x=>$sa(x,"join expects a List of Strings.")).join(a.length?$sa(a[0],"join expects a String separator."):"");case"copy":case"toList":return o.slice();
case"map":return o.map(x=>a[0](x));case"filter":case"where":return o.filter(x=>$t(a[0](x)));
case"any":return o.some(x=>$t(a[0](x)));case"all":return o.every(x=>$t(a[0](x)));
case"find":{for(const x of o)if($t(a[0](x)))return x;return null}case"forEach":for(const x of o.slice())a[0](x);return null;
case"count":return a.length?o.filter(x=>$t(a[0](x))).length:o.length;case"sum":return o.reduce((x,y)=>$X("+",x,y),0);
case"sorted":{const c=o.slice();a.length?$lo(c,a[0]):$lo(c);return c}case"reversed":return o.slice().reverse();
case"slice":return $ls(o,a[0]??null,a[1]??null,null)}
else if(o instanceof Map)switch($ko(a[0])?"":n){
case"":return n=="containsKey"||n=="get"||n=="set"||n=="remove"?$mz(o,n,a[0],a.length>1?a[1]:null):$E("FLET3301",`Map.${n} is not in the page written by this frog yet.`);
case"length":return o.size;case"isEmpty":return o.size===0;case"containsKey":return $mh(o,a[0]);
case"get":return a.length>1?$mg(o,a[0],a[1]):$mg(o,a[0]);case"set":return $ms(o,a[0],a[1]);case"remove":return $mr(o,a[0]);
case"clear":return $mk(o);case"keys":return[...o.keys()];case"values":return[...o.values()]}
else if(o instanceof $F||$I(o))switch(n){
case"toFixed":return $tf($fn(o),a[0]);case"abs":return o instanceof $F?new $F(Math.abs(o.f)):o<0?$n(o):o;
case"toString":return $S(o);case"isNaN":return o instanceof $F&&Number.isNaN(o.f)}
else if(o instanceof $R){const i=o.d.f.indexOf(n);if(i>=0&&prop)return o.v[i]}
else if(o instanceof $O){const i=o.c.fn.indexOf(n);if(i>=0&&prop)return o.f[i];const m=o.c.m[n];if(m!==undefined)return m(o,...a)}
else if(o instanceof $Q)return QF.m(o,n,a,prop);
else if(o instanceof $Y&&prop&&(n=="value"||n=="unit"))return n=="value"?new $F(o.f):new $Y(undefined,o.u);
else if(o instanceof $W)switch(n){
case"cancel":{if(o.t&&o.t!==-1){$wq(o);return true}if(o.r||o.t||o.a==1||o.a==2)return false;if(!o.o)o.o=2;for(const k of $wn(o))if(k&&k.a==3)k.a=0;
$wz=$wy;$wy.s(o);return true}
case"then":return $wa(o,typeof a[0]=="function"?a[0]:$E("FLET2028","then needs a function of the runtime that runs it."),null);default:return null}
else if(o===null||o===undefined)$E("FLET3004",`Type 'Null' has no ${prop?"property":"method"} '${n}'.`);
else if(o.e===1&&prop&&(n=="code"||n=="message"))return n=="code"?o.c:o.m;
else if(ArrayBuffer.isView(o))switch(n){
case"length":return o.length;case"part":return o.subarray($at(a[0]),$at(a[1]));
case"get":case"set":{const i=a[0];if(!(i>=0&&i<o.length))$E("FLET2501","The index is outside the array.");
if(n=="set"){o[i]=$gv(a[1]);return null}return o instanceof Float32Array?new $F(o[i]):o[i]}
case"setAll":{const v=$nl(a[0]),s=Number(a[1]??0);if(s<0||s+v.length>o.length)$E("FLET2501",`${v.length} values from ${s} do not fit in an array of ${o.length}.`);o.set(v,s);return null}
case"asInts":return new Int32Array(o.buffer,o.byteOffset,o.length);
case"fill":o.fill($gv(a[0]),$at(a[1]),$at(a[2]));return null}
else if(typeof o=="object"||typeof o=="function"){const v=o[n];if(prop)return $gr(v);if(typeof v=="function")return $gr(v.apply(o,a.map($gv)))}
$E("FLET3004",`Type '${$ty(o)}' has no ${prop?"property":"method"} '${n}'.`)};

// Flattens what markup collects as children (AppendChildren).
const $kids=(l,v,u=[])=>{if(Array.isArray(v)){if(u.includes(v))$E("FLET2027","A cyclic List cannot be flattened as children.");u.push(v);for(const x of v)$kids(l,x,u);u.pop()}else if(v!==null)l.push($sv(v));$V(l)};

export function run(M){
// Where the page runs, as froglet-page.js marks it for CSS ([data-platform=web], [data-form-factor=mobile]).
if(typeof document!="undefined"){const r=document.documentElement;r.setAttribute("data-platform","web");r.setAttribute("data-form-factor",$pf())}
const C=Int32Array.from(M.code);
const map=M.ops.map(n=>{const i=OPS.indexOf(n);if(i<0)throw new Error("froglet: unknown operation "+n);return i});
for(let i=0;i<C.length;i+=3)C[i]=map[C[i]];
const K=M.consts.map($kv);
const G=[];for(let i=0;i<M.globals;i++)G.push({v:null});
const RD=M.records.map(r=>({n:r[0],f:r[1],fl:r[2],k:r[3]}));
const ED=M.enums.map(e=>({n:e[0],k:e[1]}));
RESULT=ED.find(e=>e.n=="Result")||RESULT;
const FN=M.funcs.map(f=>{const cell=new Uint8Array(Math.max(f[3],1));for(const s of f[4])cell[s]=1;
return{n:f[0],e:f[1],p:f[2],l:f[3],cap:f[4],caps:f[5],pt:f[6],rt:f[7],pn:f[8],cell}});
// The types of the arguments and the results, each as the test of a value and whether an Int becomes a Float there.
const TY=M.types.map(t=>({t,ok:t=="Int"||t=="Int64"?$I:t=="String"?v=>typeof v=="string":t=="Bool"?v=>typeof v=="boolean":v=>$is(v,t),f:t.startsWith("Float")}));
const CD=M.classes.map(c=>({n:c[0],a:c[1],fn:c[2].map(x=>x[0]),fd:c[2],m:Object.create(null),s:c[4]}));
// The fields of `r`, an object of class `b`, and the values of `r`, a record `b`: another one's are refused, as the
// virtual machine does, not read at the wrong place.
const $of=(r,b)=>{if(!(r instanceof $O))$E("FLET2401","Field access requires a Froglet object.");const c=r.c,w=CD[b];
if(c!==w&&c.k!==b){if(w&&!c.a.includes(w.n))$E("FLET2401",`Invalid field access for class '${c.n}'.`);c.k=b}return r.f};
// A value stored in a field: held to its type where the module says it (PageWriter.flet's classJson).
const $fs=(r,a,b,v)=>{const f=$of(r,b),d=r.c.fd[a],t=TY[d[3]];
if(t){if(!t.ok(v))$E("FLET2403",`Field '${d[0]}' expects '${$dn(t.t)}', but received '${$ty(v)}'.`);if(t.f)v=$fa(v,"Float")}return f[a]=v};
const $rv=(r,b)=>r instanceof $R&&(r.d===RD[b]||!RD[b])?r:$E("FLET2005",`Expected record '${RD[b]?RD[b].n:"?"}'.`);
TYPES=new Set([...CD.flatMap(c=>[c.n,...c.a]),...ED.map(e=>e.n)]);
CD.forEach((c,i)=>{const ms=M.classes[i][3];for(const k in ms){const id=ms[k];c.m[k]=(r,...a)=>exec(id,[r,...a],null)}
c.f=()=>c.fd.map(d=>d[2]==1?[]:d[2]==2?new Map:d[2]>2?NATIVE["froglet.collection"](d[2]-3):$kv(d[1]))});
const NT=[];for(const id in M.natives){const n=M.natives[id];NT[id]=NATIVE[n]||((...a)=>$E("FLET3301",`${n} is not in the page written by this frog yet.`))}
const FV=[];
const mk=(fid,cs)=>{const F=FN[fid];if(!cs.length&&FV[fid])return FV[fid];const f=F.p==1?x=>exec(fid,[x],cs):(...a)=>exec(fid,a,cs);
if(F.p>1)Object.defineProperty(f,"length",{value:F.p});if(!cs.length)FV[fid]=f;return f};
const exec=(fid,args,cs)=>frame(FN[fid],args,cs);
const frame=(F,args,cs)=>{
const L=new Array(F.l);for(let i=0;i<F.l;i++)L[i]=i<args.length?args[i]===undefined?null:args[i]:null;
for(let i=0;i<F.pt.length;i++)if(F.pt[i]>=0){const t=TY[F.pt[i]];if(!t.ok(L[i]))$E("FLET2005",`${F.pn?`Parameter '${F.pn[i]}'`:`Argument ${i+1} of '${F.n}'`} expects '${$dn(t.t)}', but received '${$ty(L[i])}'.`);if(t.f)L[i]=$fa(L[i],"Float")}
const cell=F.cell;for(const s of F.cap)L[s]={v:L[s]};
const S=[];let ip=F.e,H=null,CE=null;
for(;;){try{for(;;){const o=C[ip*3],a=C[ip*3+1],b=C[ip*3+2];ip++;
switch(o){
case 0:S.push(K[a]);break;
case 1:S.push(G[a].v);break;
case 2:G[a].v=S.pop();break;
case 3:S.push(cell[a]?L[a].v:L[a]);break;
case 4:if(cell[a])L[a].v=S.pop();else L[a]=S.pop();break;
case 5:S.push(cell[a]?{g:()=>L[a].v,s:x=>L[a].v=x}:{g:()=>L[a],s:x=>L[a]=x});break;
case 6:S.push({g:()=>G[a].v,s:x=>G[a].v=x});break;
case 7:{const r=S.pop(),x=$or(r,a);x.s=v=>$fs(r,a,b,v);S.push(x);break}
case 8:{const r=S.pop(),n=K[a];S.push({g:()=>r[n],s:x=>r[n]=x});break}
case 9:{const i=S.pop(),c=S.pop();S.push(c instanceof $Q?{g:()=>QF.g(c,i),s:x=>QF.w(c,i,x)}:c instanceof Map&&$ko(i)?{g:()=>$my(c,i),s:x=>$mz(c,"set",i,x)}:$xr(c,i));break}
case 10:S.push(S.pop().g());break;
case 11:{const v=S.pop();S.pop().s(v);S.push(v);break}
case 12:{const v=S.pop();S.pop().s(v);break}
case 13:{const t=K[a],v=S[S.length-1];if(!$is(v,t)&&!(v===null&&t=="Any"))$E("FLET2005",`Expected a value of type '${$dn(t)}', found '${$ty(v)}'${v instanceof $R?" (record type identity does not match)":""}.`);S[S.length-1]=$fa(v,t);break}
case 14:S.push($is(S.pop(),K[a]));break;
case 15:S.push($sv(S.pop()));break;
case 16:S.push(S[S.length-1]);break;
case 17:{const y=S.pop(),x=S.pop();S.push($xa("+",x,y));break}
case 18:{const y=S.pop(),x=S.pop();S.push($xa("-",x,y));break}
case 19:{const y=S.pop(),x=S.pop();S.push($xa("*",x,y));break}
case 20:{const y=S.pop(),x=S.pop();S.push($xa("/",x,y));break}
case 21:{const y=S.pop(),x=S.pop();S.push($xa("%",x,y));break}
case 22:{const v=S.pop();S.push(v instanceof $Y?new $Y(-v.f,v.u):$N0(v));break}
case 23:S.push(!$tb(S.pop()));break;
case 24:{const y=S.pop(),x=S.pop();S.push($xe(x,y));break}
case 25:{const y=S.pop(),x=S.pop();S.push(!$xe(x,y));break}
case 26:{const y=S.pop(),x=S.pop();S.push($cmp(x,y)<0);break}
case 27:{const y=S.pop(),x=S.pop();S.push($cmp(x,y)<=0);break}
case 28:{const y=S.pop(),x=S.pop();S.push($cmp(x,y)>0);break}
case 29:{const y=S.pop(),x=S.pop();S.push($cmp(x,y)>=0);break}
case 30:S.push($tb(S.pop()));break;
case 31:ip=a;break;
case 32:if(!$tb(S.pop()))ip=a;break;
case 33:{const v=S.splice(S.length-b,b);S.push(exec(a,v,null));break}
case 34:{const v=S.splice(S.length-b,b),r=S.pop();S.push($mem(r,K[a],v,false));break}
case 35:{const v=S.splice(S.length-b,b),r=NT[a](...v);S.push(r===undefined?null:r);break}
case 36:S.push(new $O(CD[a]));break;
case 37:{const m=S.pop(),c=a==2?S.pop():"FLET4000";S.push($er(c,m));break}
case 38:S.push($of(S.pop(),b)[a]);break;
case 39:case 40:{const v=S.pop();S.push($fs(S.pop(),a,b,v));break}
case 41:S.push(S.splice(S.length-a,a));break;
case 42:{const v=S.splice(S.length-2*a,2*a),m=new Map;for(let i=0;i<v.length;i+=2)m.set($kc(v[i]),v[i+1]);S.push(m);break}
case 43:{const i=S.pop(),c=S.pop();S.push(c instanceof $Q?QF.g(c,i):c instanceof Map?$my(c,i):typeof c=="string"?(()=>{const j=$ix(c.length,i);return j<0?$E("FLET2501","String index must be an Int within bounds."):c[j]})():$gi(c,i));break}
case 44:{const v=S.pop(),i=S.pop(),c=S.pop();S.push(c instanceof $Q?QF.w(c,i,v):c instanceof Map&&$ko(i)?$mz(c,"set",i,v):$si(c,i,v));break}
case 45:{const s=S.pop(),e=S.pop(),f=S.pop(),l=S.pop();S.push($ls(l,f,e,s));break}
case 46:{const c=S.pop();S.push(c instanceof $Q?c.v:$iv(c));break}
case 47:{const v=S.pop(),c=S.pop();S.push(c instanceof $Q?c.v!==v?$ic(c,v):QF.n(c):$ic(c,v));break}
case 48:{const v=S.pop(),i=S.pop(),c=S.pop();S.push(c instanceof $Q?c.v!==v?$ic(c,v):QF.s(c)[i]:$ii(c,i,v));break}
case 49:$rs(S[S.length-1]);break;
case 50:(H||(H=[])).push({ip:a,t:K[b],sp:S.length});break;
case 51:H.pop();break;
case 52:CE.pop();break;
case 53:{if(a==1)throw new $Thr(CE.pop());const v=S.pop();throw new $Thr(v&&(v.e===1||v instanceof $O)?v:$er("FLET4000",$S(v)))}
case 54:S.push($mem(S.pop(),K[a],[],true));break;
case 55:{const v=S.splice(S.length-b,b),r=S.pop();S.push($mem(r,K[a],v,false));break}
case 56:{H=null;const v=S.pop();if(F.rt<0)return v;const t=TY[F.rt];if(!t.ok(v))$E("FLET2006",`Function '${F.n}' expects return type '${$dn(t.t)}', but returned '${$ty(v)}'.`);return t.f?$fa(v,"Float"):v}
case 57:S.pop();break;
case 58:return null;
case 59:{const v=S.pop(),l=S.pop();$kids(l,v);break}
case 60:{const T=FN[a],c=T.caps.map(([k,s])=>k==0?L[s]:k==1?cs[s]:G[s]);S.push(mk(a,c));break}
case 61:S.push(cs[a].v);break;
case 62:cs[a].v=S.pop();break;
case 63:{const c=cs[a];S.push({g:()=>c.v,s:x=>c.v=x});break}
case 64:{const v=S.splice(S.length-b,b),f=S.pop();S.push($cv(f,b)(...v));break}
case 65:L[a]={v:L[a].v};break;
case 66:G[a]={v:G[a].v};break;
case 67:{const d=ED[a],n=M.enums[a][2][b];S.push(n?new $N(d,b,S.splice(S.length-n,n)):$ne(d,b));break}
case 68:{const v=S.pop();S.push(v instanceof $N&&v.d===ED[a]&&v.k===b);break}
case 69:S.push($np(S.pop(),a));break;
case 70:{const d=RD[a],v=S.splice(S.length-b,b);for(const i of d.fl)v[i]=$fa(v[i],"Float");S.push(new $R(d,v));break}
case 71:{const r=$rv(S.pop(),a);S.push(new $R(r.d,r.v.slice()));break}
case 72:S.push($sv($rv(S.pop(),b).v[a]));break;
case 73:{const v=S.pop(),r=$rv(S.pop(),b);S.push($ru(r,a,r.d.fl.includes(a)?$fa(v,"Float"):v));break}
case 80:{const t=K[a],v=S[S.length-1];if(!$is(v,t)){const n=$ty(v);$E("FLET2012",v===null?`Cannot cast null to '${$dn(t)}'.`:`Cannot cast ${"AEIOU".includes(n[0])?"an":"a"} '${n}' to '${$dn(t)}'.`)}break}
case 75:{const c=$qz(a-17);if(b==1){const s=S.pop();if(s instanceof $Q&&s.q==c.q){S.push(s);break}if(a==20)c.l=Array.isArray(s)?s.slice():s instanceof $Q&&(s.q=="Set"||s.q=="Deque")?$qs(s).slice():$E("FLET2503",`A PersistentList cannot be built from a value of type '${$tq(s)}'.`);else if(s instanceof Map)for(const[k,x]of s)c.k.set($hk(k),[k,x]);else $E("FLET2503",`A PersistentMap cannot be built from a value of type '${$tq(s)}'.`)}S.push(c);break}
case 76:S.push(new $W);break;
case 77:{const r=S.pop(),f=S.pop();if(!(f instanceof $W))$E("FLET9040","COMPLETE_FUTURE expects a Future.");if(f.a==4)break;if(f.r)$E("FLET2031","This Future is already complete; its completer can complete it only once.");if(!(r instanceof $N)||r.d.n!="Result"||r.v.length!=1)$E("FLET2033",`A Future is completed with a Result, but received ${$tq(r)}.`);$wc(f,r);break}
case 78:{const v=S.pop();if(a>1){const f=S[S.length-1];if(!f.r&&(typeof v=="function"||a==2&&Array.isArray(v)))f.c=v;break}if(a==1&&!$is(v,"Error"))$E("FLET2033",`Future.failed needs an Error, but received ${$tq(v)}.`);const f=new $W;f.r=$wd(a!=1,v);if(a==1)$wu(f);S.push(f);break}
case 79:{const g=S.pop(),f=S.pop(),k=a?S.pop():null;if(typeof g!="function")$E("FLET2028","The continuation is not a function belonging to this runtime.");$wa(f,g,k);break}
case 81:{const v=S.pop(),i=S.pop(),c=S.pop();S.push(c instanceof $Q&&(c.q=="SortedMap"||c.q=="PersistentMap")?c.v!==v?$ic(c,v):c.q=="SortedMap"?c.x[i]:$pe(c)[i][1]:c instanceof Map?$iw(c,i,v):$E("FLET2503",`Type '${$ty(c)}' has no values to iterate: for (key, value in …) takes a Map, SortedMap or PersistentMap.`));break}
default:$E("FLET3301",`The operation ${OPS[o]} is not in the page written by this frog yet.`)}}}
catch(x){if(!H||!H.length)throw x;const v=$te(x);let h=null;
while(H.length){const c=H.pop();if(c.t=="Any"||c.t=="Any?"||(c.t=="Error"?v.e===1||v instanceof $O&&$is(v,"Error"):$is(v,c.t))){h=c;break}}
if(!h)throw x;S.length=h.sp;S.push(v);(CE||(CE=[])).push(v);ip=h.ip}}};
// The top-level code, then the screen in the page's body (FletPage.SynthesizeStart: a start the file declares runs
// instead).
// The handlers of runtime.error are told of the error that ends the program, until one fails itself.
const fail=x=>{const e=$te(x);try{for(const h of M.errors||[])exec(h,[e],[])}catch{}console.error("froglet: "+(e instanceof $O&&$is(e,"Error")?$S($mem(e,"code",[],true))+": "+$S($mem(e,"message",[],true)):$msg(e)));throw x};
try{frame({e:M.top,l:M.topLocals,p:0,cap:[],caps:[],pt:[],rt:-1,cell:new Uint8Array(Math.max(M.topLocals,1))},[],[])}catch(x){fail(x)}
try{if(M.start>=0)exec(M.start,[],[]);else if(M.app>=0)$fl.append(document.body,exec(M.app,[],[]))}catch(x){fail(x)}
return{call:(name,...a)=>{const i=FN.findIndex(f=>f.n==name);return i<0?undefined:exec(i,a,[])}}}
