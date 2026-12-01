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
const $tn=v=>v===null?"Null":typeof v=="boolean"?"Bool":typeof v=="string"?"String":typeof v=="number"||typeof v=="bigint"?"Int":Array.isArray(v)?"List":v instanceof Map?"Map":v.d?v.d.n:"Any";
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
