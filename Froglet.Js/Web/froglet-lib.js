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
// Float: a JavaScript number where the typed lowering proves the value a Float (locals, arithmetic, arguments of a
// typed callee), a $F box wherever a value's type is only known at run time (lists, maps, record fields, cells, Any,
// natives' arguments), so that 3 (an Int) and 3.0 (a Float) stay apart as on the virtual machine.
//# F
class $F{constructor(f){this.f=f}}
//# tn F
const $tn=v=>v===null?"Null":typeof v=="boolean"?"Bool":typeof v=="string"?"String":typeof v=="number"||typeof v=="bigint"?"Int":typeof v=="function"?"Function":v instanceof $F?"Float":Array.isArray(v)?"List":v instanceof Map?"Map":v.c!==undefined&&v.c.a!==undefined?v.c.n:v.d?v.d.n:typeof Node!="undefined"&&v instanceof Node?"Element":v.j!==undefined?"Json":"Any";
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
// The Float helpers. fn: a dynamic number as a double (undefined for anything else); fb and fu box and unbox; fF is
// Float(x); fi an Int as a double; fd and fr the VM's / and % on doubles (a zero divisor fails, -0 too); fq the VM's
// equality when a Float is involved (numbers compare as doubles, NaN equals NaN as double.Equals has it); fs writes a
// double as .NET's "G" does (shortest round-trip digits, E+XX past 17 integer digits or below 1E-04, -0); fI is
// Int(x) (truncation, FLET2009 for NaN, the infinities and out of range); fc is clamp on doubles; tf is toFixed.
//# fn F
const $fn=v=>v instanceof $F?v.f:typeof v=="number"?v:typeof v=="bigint"?Number(v):undefined;
//# fb F
const $fb=f=>new $F(f);
//# fu fn E tn
const $fu=v=>{const x=$fn(v);return x===undefined?$E("FLET2005",`Expected a value of type 'Float', found '${$tn(v)}'.`):x};
//# fF fn E tn
const $fF=v=>{const x=$fn(v);return x===undefined?$E("FLET3002",`Float expects a number, but received '${$tn(v)}'.`):x};
//# fi
const $fi=v=>typeof v=="bigint"?Number(v):v;
//# fd E
const $fd=(a,b)=>b==0?$E("FLET2002","Division by zero."):a/b;
//# fr E
const $fr=(a,b)=>b==0?$E("FLET2002","Division by zero."):a%b;
//# fq fn
const $fq=(a,b)=>{const x=$fn(a),y=$fn(b);return x!==undefined&&y!==undefined&&(x==y||Number.isNaN(x)&&Number.isNaN(y))};
//# fs
const $fs=f=>{if(Number.isNaN(f))return"NaN";if(f===Infinity)return"Infinity";if(f===-Infinity)return"-Infinity";if(f===0)return 1/f<0?"-0":"0";const g=f<0?"-":"",a=Math.abs(f);
// Two doubles .NET writes with one digit fewer than the shortest round trip (its own rounding), kept as it writes them.
if(a===2**-25)return g+"2.980232238769531E-08";if(a===2**-958)return g+"4.104536801298376E-289";
const x=a.toExponential(),p=x.indexOf("e"),d=x.slice(0,p).replace(".",""),e=+x.slice(p+1),s=e+1;
return g+(s>17||s<-3?d[0]+(d.length>1?"."+d.slice(1):"")+"E"+(e<0?"-":"+")+String(Math.abs(e)).padStart(2,"0"):s<=0?"0."+"0".repeat(-s)+d:s>=d.length?d+"0".repeat(s-d.length):d.slice(0,s)+"."+d.slice(s))};
//# fI fn fs B E tn
const $fI=v=>{if(typeof v=="bigint")return v;const x=$fn(v);if(x===undefined)$E("FLET3002",`Int expects a number, but received '${$tn(v)}'.`);if(!(x>=-9223372036854775808&&x<9223372036854775808))$E("FLET2009",Number.isNaN(x)||x===Infinity||x===-Infinity?`Cannot convert ${$fs(x)} to Int.`:`Cannot convert ${$fs(x)} to Int: it is outside the Int range -9223372036854775808..9223372036854775807.`);const t=Math.trunc(x);return Number.isSafeInteger(t)?t+0:$B(BigInt(t))};
//# fc fs E
const $fc=(v,a,b)=>Number.isNaN(a)||Number.isNaN(b)||a>b?$E("FLET3002",`clamp requires minimum <= maximum, neither of them NaN, but received ${$fs(a)} and ${$fs(b)}.`):Math.min(Math.max(v,a),b);
// std.math where the browser's Math is not C's: rn rounds a half away from zero (Math.round rounds -2.5 to -2) and keeps
// -0 (round(-0.4) is -0); pw is pow with C's pow(1, y) = 1 and pow(-1, +-Infinity) = 1 (Math.pow gives NaN).
//# rn
const $rn=x=>x<0?-Math.round(-x):Math.round(x);
//# pw
const $pw=(x,y)=>x===1||x===-1&&(y===Infinity||y===-Infinity)?1:Math.pow(x,y);
//# tf E
const $tf=(x,d)=>{if(typeof d!="number"||d<0||d>20)$E("FLET3002","toFixed expects a number of digits from 0 to 20.");if(Number.isNaN(x))return"NaN";if(x===Infinity)return"Infinity";if(x===-Infinity)return"-Infinity";if(Math.abs(x)<1e21)return x.toFixed(d);return BigInt(x).toString()+(d?"."+"0".repeat(d):"")};
//# X I a s m d r E tn F fn fd fr
const $X=(o,a,b)=>{if(o=="+"&&typeof a=="string"&&typeof b=="string")return a+b;if(a instanceof $F||b instanceof $F){const x=$fn(a),y=$fn(b);if(x===undefined||y===undefined)$E("FLET2001",`Operator '${o}' requires numeric operands, found ${$tn(a)} and ${$tn(b)}.`);return new $F(o=="+"?x+y:o=="-"?x-y:o=="*"?x*y:o=="/"?$fd(x,y):$fr(x,y))}if(!$I(a)||!$I(b))$E("FLET2001",`Operator '${o}' requires numeric operands, found ${$tn(a)} and ${$tn(b)}.`);return o=="+"?$a(a,b):o=="-"?$s(a,b):o=="*"?$m(a,b):o=="/"?$d(a,b):$r(a,b)};
//# C I E tn F fn
const $C=(o,a,b)=>{if(a instanceof $F||b instanceof $F){const x=$fn(a),y=$fn(b);if(x!==undefined&&y!==undefined)return o=="<"?x<y:o=="<="?x<=y:o==">"?x>y:x>=y}if(!$I(a)||!$I(b))$E("FLET2001",`Operator '${o}' requires numeric operands, found ${$tn(a)} and ${$tn(b)}.`);return o=="<"?a<b:o=="<="?a<=b:o==">"?a>b:a>=b};
//# N0 I n E tn F
const $N0=a=>$I(a)?$n(a):a instanceof $F?new $F(-a.f):$E("FLET2001",`Unary '-' requires a number, found ${$tn(a)}.`);
//# t F
const $t=v=>v!==null&&v!==false&&v!==0&&v!==""&&!(Array.isArray(v)?!v.length:v instanceof Map?!v.size:v instanceof $F&&v.f===0);
//# q F fq
const $q=(a,b)=>{if(a===b)return true;if(a instanceof $F||b instanceof $F)return $fq(a,b);if(a===null||b===null||typeof a!="object"||typeof b!="object"||!a.d||a.d!==b.d||a.k!==b.k)return false;for(let i=0;i<a.v.length;i++)if(!$q(a.v[i],b.v[i]))return false;return true};
//# S F fs
const $S=v=>v===null?"null":typeof v=="string"?v:typeof v!="object"?String(v):v instanceof $F?$fs(v.f):Array.isArray(v)?"["+v.map($S).join(", ")+"]":v instanceof Map?"{"+[...v].map(([k,x])=>$S(k)+": "+$S(x)).join(", ")+"}":v.c!==undefined&&v.c.a!==undefined?v.c.n+"#"+v.i:v.k===undefined?v.d.n+"("+v.v.map($S).join(", ")+")":v.v.length?v.d.k[v.k]+"("+v.v.map($S).join(", ")+")":v.d.k[v.k];
//# P S
const $P=(...a)=>{console.log(a.map($S).join(" "));return null};
//# L tn E
const $L=v=>typeof v=="string"?v.length:Array.isArray(v)?v.length:v instanceof Map?v.size:$E("FLET2001",`len expects a String or a collection, found ${$tn(v)}.`);
//# ck E tn
const $ck=(v,p,c,n)=>p(v)?v:$E(c,`Expected a value of type '${n}', found '${$tn(v)}'.`);
//# V
const $V=c=>{c.v=(c.v|0)+1};
//# K E
const $K=k=>k!==null&&typeof k=="object"?$E("FLETJS005","A Float, a record, an enum value or a collection as a Map key is not in the web build yet."):k;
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
// List.truncate (FletList.Truncate): drops what is past length; a longer length changes nothing, a negative one is
// FLET3002.
//# lt V E
const $lt=(c,n)=>{if(typeof n!="number"||n<0||!Number.isInteger(n))$E("FLET3002","truncate expects a length from 0 to 2147483591.");if(n<c.length){c.length=n;$V(c)}return null};
//# lp V E
const $lp=c=>c.length?($V(c),c.pop()):$E("FLET2507","pop() requires a non-empty List.");
// List.sort (FletListSort): numbers or Strings in their natural order (FletKeyOrder: numbers exactly, Strings by UTF-16
// code unit, which is what < does on JS strings; a NaN or a mix is FLET2508), or by a comparator fun(a, b): Int. The
// virtual machine's bottom-up merge sort, call for call, on a copy written back once; FLET2504 if the comparator
// changes the List, FLET3002 if it answers anything but an Int.
//# lo V E tn F cv
const $lo=(c,f)=>{const n=c.length,F=v=>v instanceof $F?v.f:v,fam=v=>typeof v=="string"?2:typeof v=="number"||typeof v=="bigint"?1:v instanceof $F&&v.f===v.f?1:0;let cmp;
if(f===undefined){for(const v of c)if(!fam(v)||fam(v)!==fam(c[0]))$E("FLET2508",`sort() orders numbers or Strings, one kind per List, and cannot order '${$tn(v)}' here; give sort a comparator.`);cmp=(a,b)=>{a=F(a);b=F(b);return a<b?-1:a>b?1:0}}
else{if(typeof f!="function")$E("FLET2028",`sort expects a function fun(a, b): Int as its comparator, but received '${$tn(f)}'.`);$cv(f,2);const v0=c.v;cmp=(a,b)=>{const r=f(a,b);if(c.v!==v0)$E("FLET2504","The List changed while sort was ordering it.");if(typeof r!="number"&&typeof r!="bigint")$E("FLET3002",`A sort comparator returns an Int, but this one returned '${$tn(r)}'.`);return r<0?-1:r>0?1:0}}
let s=c.slice(),t=new Array(n);for(let w=1;w<n;w*=2){for(let lo=0;lo<n;lo+=2*w){const m=Math.min(lo+w,n),hi=Math.min(lo+2*w,n);let i=lo,j=m,k=lo;while(i<m&&j<hi)t[k++]=cmp(s[i],s[j])<=0?s[i++]:s[j++];while(i<m)t[k++]=s[i++];while(j<hi)t[k++]=s[j++]}[s,t]=[t,s]}
for(let i=0;i<n;i++)c[i]=s[i];$V(c);return null};
//# ll E
const $ll=c=>c.length?c[c.length-1]:$E("FLET2507","last requires a non-empty List.");
// now(): the seconds of a monotonic clock (performance.now) since its first reading, as FletClock.System counts them.
//# nw
const $nw=(()=>{let o;return()=>{const t=globalThis.performance?performance.now():Date.now();if(o===undefined)o=t;return(t-o)/1000}})();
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
// .NET's char.IsWhiteSpace, the virtual machine's trim: \t-\r, space, \x85, \xa0, \u1680, \u2000-\u200a, \u2028,
// \u2029, \u202f, \u205f, \u3000. An index scan from both ends: linear, where a regex ending in [...]+$ is quadratic.
const $st=s=>{const w=c=>c>8&&c<14||c==32||c==133||c==160||c==5760||c>8191&&c<8203||c==8232||c==8233||c==8239||c==8287||c==12288;let a=0,b=s.length;while(a<b&&w(s.charCodeAt(a)))a++;while(b>a&&w(s.charCodeAt(b-1)))b--;return s.slice(a,b)};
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
//# iw ii tn E
const $iw=(c,i,v)=>c instanceof Map?c.get($ii(c,i,v)):$E("FLET2503",`Type '${$tn(c)}' has no values to iterate: for (key, value in …) takes a Map.`);
//# rs E
const $rs=s=>s==0?$E("FLET2505","A range step cannot be zero."):s;
//# rg rs
const $rg=(a,b,s=1)=>{$rs(s);const l=[];if(s>0)for(let i=a;i<b;i+=s)l.push(i);else for(let i=a;i>b;i+=s)l.push(i);return l};
//# R
class $R{constructor(d,v){this.d=d;this.v=v}}
// A class instance: c its class's definition (n its name, a the names it is assignable to, f() its fields' defaults,
// m its methods by name), f its fields, i its identity. It is compared by identity, as the virtual machine compares it.
//# O
class $O{constructor(c){this.c=c;this.f=c.f();this.i=$O.n=($O.n||0)+1}}
// A struct is a value: copied where the virtual machine's CopyValue copies it, its struct fields with it, under a new
// identity; any other value is itself.
//# sv O
const $sv=x=>{if(!(x instanceof $O)||!x.c.s)return x;const o=Object.create($O.prototype);o.c=x.c;o.f=x.f.map($sv);o.i=$O.n=($O.n||0)+1;return o};
// A method call through the receiver's class (the method is overridden below the receiver's static type).
// A list slice l[a:b:s] (a, b, s null when left out), as the virtual machine's SliceList.
//# ls E tn
const $ls=(l,a,b,s)=>{if(!Array.isArray(l))$E("FLET2503",`Type '${$tn(l)}' does not support slicing.`);for(const x of[a,b,s])if(x!==null&&typeof x!="number"&&typeof x!="bigint")$E("FLET2501","List slice bounds must be Int values.");s=s===null?1:Number(s);if(s===0)$E("FLET2506","A List slice step cannot be zero.");const n=l.length,f=s>0,N=(v,lo,hi,d)=>{if(v===null)return d;v=Number(v);if(v<0)v+=n;return Math.min(Math.max(v,lo),hi)},a0=f?N(a,0,n,0):N(a,-1,n-1,n-1),b0=f?N(b,0,n,n):N(b,-1,n-1,-1),r=[];if(f)for(let i=a0;i<b0;i+=s)r.push(l[i]);else for(let i=a0;i>b0;i+=s)r.push(l[i]);return r};
//# or
const $or=(o,i)=>({g:()=>o.f[i],s:x=>o.f[i]=x});
//# mc E tn
const $mc=(r,n,...a)=>{if(r===null||typeof r!="object"||r.c===undefined)$E("FLET2404","Method calls on Froglet objects require an object receiver.");const m=r.c.m[n];if(m===undefined)$E("FLET2404",`Class '${r.c.n}' has no method '${n}'.`);return m(r,...a)};
//# ru R
const $ru=(r,i,x)=>{const v=r.v.slice();v[i]=x;return new $R(r.d,v)};
//# N
class $N{constructor(d,k,v){this.d=d;this.k=k;this.v=v}}
//# ne N
const $ne=(d,k)=>(d.c||(d.c=[]))[k]||(d.c[k]=new $N(d,k,[]));
//# np E
const $np=(x,i)=>x instanceof Object&&x.k!==undefined&&i<x.v.length?x.v[i]:$E("FLET2001","Enum payload access does not match the selected variant.");
//# mn I E tn F fn
const $mn=(a,b)=>a instanceof $F||b instanceof $F?($fn(a)===undefined||$fn(b)===undefined?$E("FLET2001",`min expects numbers, found ${$tn(a)} and ${$tn(b)}.`):new $F(Math.min($fn(a),$fn(b)))):$I(a)&&$I(b)?(b<a?b:a):$E("FLET2001",`min expects numbers, found ${$tn(a)} and ${$tn(b)}.`);
//# mx I E tn F fn
const $mx=(a,b)=>a instanceof $F||b instanceof $F?($fn(a)===undefined||$fn(b)===undefined?$E("FLET2001",`max expects numbers, found ${$tn(a)} and ${$tn(b)}.`):new $F(Math.max($fn(a),$fn(b)))):$I(a)&&$I(b)?(b>a?b:a):$E("FLET2001",`max expects numbers, found ${$tn(a)} and ${$tn(b)}.`);
//# cl E
const $cl=(v,a,b)=>a>b?$E("FLET3002","clamp bounds are out of order."):v<a?a:v>b?b:v;
// An Error value (CreateError) and its uncaught throw: the call fails with its code and message.
//# er
const $er=(c,m)=>({c,m,e:1});
//# th E
const $th=v=>v!==null&&typeof v=="object"&&v.e===1?$E(v.c,v.m):$E("FLET2005","Only an Error can be thrown.");
//# as E
const $as=(c,m)=>c===true?null:$E("FLET2011",m===undefined?"Assertion failed":m);
//# pf
const $pf=()=>typeof matchMedia=="function"&&matchMedia("(hover: none) and (pointer: coarse)").matches?Math.min(screen.width,screen.height)>=600?"tablet":"mobile":"desktop";
// std.trace: marks and measures in the browser's performance timeline (performance.mark, performance.measure); a plot is
// a mark whose detail is the value, a frame a mark named "frame" (or its own name). Tracing
// never throws: without performance, or with one that refuses, a call does nothing. A page has no black box: report
// answers false. A measure's end is in a finally, so it is reached however the block leaves.
//# tr cv
const $tr=(()=>{
const P=()=>{try{const p=globalThis.performance;return p&&typeof p.mark=="function"?p:null}catch(x){return null}};
return{
mark(n,d){const p=P();if(p)try{p.mark(n,{detail:d===undefined?"":d})}catch(x){}return null},
measure(n,f){const b=$cv(f,0),p=P();let t=0;if(p)try{t=typeof p.now=="function"?p.now():0;p.mark(n)}catch(x){}
try{b()}finally{if(p&&typeof p.measure=="function")try{p.measure(n,{start:t,end:typeof p.now=="function"?p.now():t})}catch(x){}}return null},
plot(n,v){const p=P();if(p)try{p.mark(n,{detail:v instanceof $F?v.f:typeof v=="bigint"?Number(v):v})}catch(x){}return null},
frame(n){const p=P();if(p)try{p.mark(n===undefined||n===""?"frame":n)}catch(x){}return null},
report(r){return false}}})();
// A function value called with n arguments (CallValue): the VM's FLET2028 and FLET2029.
//# cv E
const $cv=(f,n)=>typeof f!="function"?$E("FLET2028","The called value is not a function belonging to this runtime."):f.length!==n?$E("FLET2029",`Function expects ${f.length} argument(s), but received ${n}.`):f;
// A std.dom or std.json receiver that may be null (getElementById found nothing): FLET3304 where JavaScript would
// throw a TypeError, as a native build fails.
//# nn E
const $nn=v=>v===null||v===undefined?$E("FLET3304","The receiver of a page call is null (an element that was not found?)."):v;
// std.dom's helpers where the browser's own call needs the checks a native host makes (Docs/froglet/dom.md): no
// event handler attributes, no srcdoc, no script URLs, no data: URL other than a raster image, no script, frame or
// plug-in elements created or moved in, no children for script, style or frame elements, attribute names of 256
// characters at most, the root never emptied (textContent, replaceChildren: its head and body stay); listeners and timers that
// report a failure on the console instead of stopping the page; timers bounded. __froglet is the page runtime's way in.
// A text, an attribute or a style written as it already is touches nothing: a list rendered again whose items are
// the same leaves the browser no style to recalculate (a badly written page stays fast).
//# fl E S
const $fl=(()=>{
const W=new WeakMap,T=new Set,MT=4096,F=[],K=new WeakMap;let KN=0;
const BT=/^(script|iframe|frame|frameset|object|embed|applet|portal|fencedframe|base|meta|link|noscript|style|title|set|animate|animatemotion|animatetransform|discard|handler|listener)$/i,BS="script,iframe,frame,frameset,object,embed,applet,portal,fencedframe,base,meta,link,noscript,style,title,set,animate,animatemotion,animatetransform,discard,handler,listener";
const BP=/^(script|style|iframe|frame|frameset|object|embed|applet|noscript|title)$/i;
const NAME=/^[A-Za-z_:][-A-Za-z0-9_:.]{0,255}$/,URLA=/^(href|src|srcset|imagesrcset|action|formaction|poster|data|background|cite|ping|codebase|manifest|longdesc|lowsrc|dynsrc|archive|classid|icon|profile|usemap)$/i,CP=/^(--[-A-Za-z0-9_]+|-?[A-Za-z][-A-Za-z0-9]*)$/;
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
const dn=n=>{if(typeof n!="string"||/-[a-z]/.test(n))refuse(`'${n}' is not a dataset name (a hyphen before a lower-case letter).`);return "data-"+n.replace(/[A-Z]/g,c=>"-"+c.toLowerCase())};
const own=e=>{if(e.ownerDocument&&e===e.ownerDocument.documentElement)refuse("The document's own elements stay where they are.");return e};
const fl={
on(t,y,f){t.addEventListener(y,wrap(f));return null},
off(t,y,f){const w=typeof f=="function"&&W.get(f);if(w)t.removeEventListener(y,w);return null},
timer(f,d,r){if(typeof f!="function")$E("FLET2028","A timer's callback must be a function.");if(T.size>=MT)$E("FLET3306",`More than ${MT} timers at once.`);let id;const go=()=>{if(!r)T.delete(id);run(f,[])};id=r?setInterval(go,ms(d)):setTimeout(go,ms(d));T.add(id);return id},
clear(id){if(T.delete(Number(id))){clearTimeout(Number(id));clearInterval(Number(id))}return null},
send(c,p){const h=globalThis.froglet;if(h&&typeof h.send=="function")h.send(String(c),String(p));return null},
onMessage(f){if(typeof f!="function")$E("FLET2028","A message listener must be a function.");F.push(f);return null},
message(c,p){for(const f of F.slice())run(f,[c,p]);return null},
create(d,t){if(typeof t!="string"||!/^[A-Za-z][A-Za-z0-9-]*$/.test(t))refuse(`'${t}' is not an element name.`);if(BT.test(t))refuse(`A ${t.toLowerCase()} element cannot be created.`);return d.createElement(t)},
text(e,v){own(e);if(BP.test(e.nodeName))refuse(`The text of a ${e.nodeName.toLowerCase()} element cannot be set.`);const c=e.childNodes;if(!(c&&c.length===1&&c[0].nodeType===3&&c[0].data===v))e.textContent=v;return v},
empty(e){own(e).replaceChildren();return null},
setAttribute(e,n,v){attr(n,v);if(!e.getAttribute||e.getAttribute(n)!==v)e.setAttribute(n,v);return null},
toggleAttribute(e,n,f){attr(n,"");return f===undefined?e.toggleAttribute(n):e.toggleAttribute(n,f)},
append(p,n){parent(p).append(typeof n=="string"?n:node(n));return null},
appendChild(p,n){parent(p).appendChild(node(n));return n},
prepend(p,n){parent(p).prepend(typeof n=="string"?n:node(n));return null},
tdata(t,v){const p=t.parentNode;if(p&&BP.test(p.nodeName))refuse(`The text of a ${p.nodeName.toLowerCase()} element cannot be set.`);t.data=v;return v},
dget(e,n){return e.getAttribute(dn(n))},
dset(e,n,v){const a=dn(n);attr(a,v);e.setAttribute(a,v);return null},
ddel(e,n){e.removeAttribute(dn(n));return null},
dhas(e,n){return e.hasAttribute(dn(n))},
key(e){if(!(e instanceof Node))$E("FLET2005","Expected a value of type 'Element'.");let k=K.get(e);if(k===undefined){k=String(++KN);K.set(e,k)}return k},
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
setStyle(s,p,v){if(typeof p!="string"||!CP.test(p)||p.length>256)refuse(`'${p}' is not a CSS property.`);css(String(v));if(!s.getPropertyValue||s.getPropertyValue(p)!==String(v)||s.getPropertyPriority(p)!=="")s.setProperty(p,v);return null},
log(v){console.log(v instanceof Node||v instanceof Event?v:$S(v));return null},
error(v){console.error(v instanceof Node||v instanceof Event?v:$S(v));return null}
};
return fl})();
// std.json: a value read from JSON text. Objects are Maps (the text's order, a repeated name keeps its first place and
// its last value), numbers keep their text, strings are JS strings (an unpaired \u surrogate becomes U+FFFD).
// dom.bind: an element and its descendants filled from a value (its JSON text): data-text, data-show, data-attr-*,
// data-class-*, each naming a member or a dotted path; not under a descendant that carries data-key (a dom.list item).
//# fg fl fj J E
const $fg=(()=>{
const look=(v,p)=>{for(const k of p.split(".")){if(!(v instanceof Map)||!v.has(k))return null;v=v.get(k)}return v};
const show=v=>v===null?"":typeof v=="string"?v:typeof v=="boolean"?String(v):v instanceof $Jn?v.t:$J.w(v);
const on=v=>v!==null&&v!==false;
const one=(e,v)=>{for(const n of e.getAttributeNames().sort()){const p=e.getAttribute(n);if(p===null)continue;
if(n==="data-text"){const s=show(look(v,p));if(e.textContent!==s)$fl.text(e,s)}
else if(n==="data-show"){const h=!on(look(v,p));if(e.hasAttribute("hidden")!==h)e.toggleAttribute("hidden",h)}
else if(n.startsWith("data-attr-")&&n.length>10){const a=n.slice(10),x=look(v,p);if(!on(x)){if(e.hasAttribute(a))e.removeAttribute(a)}else{const s=x===true?"":show(x);if(e.getAttribute(a)!==s)$fl.setAttribute(e,a,s)}}
else if(n.startsWith("data-class-")&&n.length>11){const c=n.slice(11),w=on(look(v,p));if(e.classList.contains(c)!==w)e.classList.toggle(c,w)}}};
const walk=(e,v)=>{one(e,v);for(const c of [...e.children])if(!c.hasAttribute("data-key"))walk(c,v)};
return(e,s)=>{let v;try{v=$fj.parse(s).j}catch(x){$E("FLET3305","dom.bind was given a value that is not JSON.")}walk(e,v);return null}})();
//# J
class $J{constructor(v){this.j=v}toString(){return $J.w(this.j)}static w(v){return v===null?"null":typeof v=="boolean"?String(v):typeof v=="string"?JSON.stringify(v):v instanceof $Jn?v.t:Array.isArray(v)?"["+v.map($J.w).join(",")+"]":"{"+[...v].map(([k,x])=>JSON.stringify(k)+":"+$J.w(x)).join(",")+"}"}}
class $Jn{constructor(t){this.t=t}}
//# fj J E B F
const $fj=(()=>{
const MB=33554432,MD=256,MV=1000000;
const bad=(m,i)=>$E("FLET3303",`Not JSON: ${m} at ${i}.`);
const parse=s=>{
if(typeof s!="string")$E("FLET2005","parse expects a String.");
if(s.length>MB/3&&new TextEncoder().encode(s).length>MB)$E("FLET3303",`The JSON text is longer than ${MB} bytes.`);
let i=0,n=0;const ws=()=>{for(;;){const c=s.charCodeAt(i);if(c===32||c===9||c===10||c===13)i++;else return}};
const str=()=>{i++;let o="";for(;;){if(i>=s.length)bad("an unterminated string",i);const c=s.charCodeAt(i);if(c===34){i++;return o}if(c<32)bad("a control character in a string",i);if(c!==92){const j=i;while(i<s.length){const d=s.charCodeAt(i);if(d===34||d===92||d<32)break;i++}o+=s.slice(j,i);continue}const e=s[i+1];i+=2;switch(e){case'"':o+='"';break;case"\\":o+="\\";break;case"/":o+="/";break;case"b":o+="\b";break;case"f":o+="\f";break;case"n":o+="\n";break;case"r":o+="\r";break;case"t":o+="\t";break;case"u":{const h=s.slice(i,i+4);if(!/^[0-9a-fA-F]{4}$/.test(h))bad("a bad \\u escape",i);i+=4;let u=Number.parseInt(h,16);if(u>=0xd800&&u<=0xdbff){const l=s.slice(i,i+6);if(/^\\u[dD][c-fC-F][0-9a-fA-F]{2}$/.test(l)){i+=6;o+=String.fromCharCode(u,Number.parseInt(l.slice(2),16));break}u=0xfffd}else if(u>=0xdc00&&u<=0xdfff)u=0xfffd;o+=String.fromCharCode(u);break}default:bad("a bad escape",i-1)}}};
const val=d=>{if(d>MD)$E("FLET3303",`The JSON text is nested deeper than ${MD} levels.`);if(++n>MV)$E("FLET3303",`The JSON text holds more than ${MV} values.`);ws();const c=s[i];
if(c==="{"){i++;const m=new Map;ws();if(s[i]==="}"){i++;return m}for(;;){ws();if(s[i]!=='"')bad("a name expected",i);const k=str();ws();if(s[i]!==":")bad("':' expected",i);i++;m.set(k,val(d+1));ws();if(s[i]===","){i++;continue}if(s[i]==="}"){i++;return m}bad("',' or '}' expected",i)}}
if(c==="["){i++;const a=[];ws();if(s[i]==="]"){i++;return a}for(;;){a.push(val(d+1));ws();if(s[i]===","){i++;continue}if(s[i]==="]"){i++;return a}bad("',' or ']' expected",i)}}
if(c==='"')return str();
if(s.startsWith("true",i)){i+=4;return true}if(s.startsWith("false",i)){i+=5;return false}if(s.startsWith("null",i)){i+=4;return null}
const r=/-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][-+]?[0-9]+)?/y;r.lastIndex=i;const x=r.exec(s);if(!x||!x[0].length||x[0]==="-")bad("a value expected",i);i=r.lastIndex;return new $Jn(x[0])};
const v=val(1);ws();if(i!==s.length)bad("text after the value",i);return new $J(v)};
const obj=v=>v instanceof Map,J=v=>new $J(v);
const int=t=>{if(/^-?[0-9]+$/.test(t)){const b=BigInt(t);return b< -9223372036854775808n||b>9223372036854775807n?0:$B(b)}const f=Math.trunc(Number(t));return Number.isFinite(f)&&Math.abs(f)<9223372036854775808?(Number.isSafeInteger(f)?f+0:$B(BigInt(f))):0};
return{parse,tryParse:s=>{try{return parse(s)}catch(x){if(x&&x.code==="FLET3303")return null;throw x}},
get(j,k){return obj(j.j)&&j.j.has(k)?J(j.j.get(k)):null},
at(j,x){x=Number(x);return Array.isArray(j.j)&&x>=0&&x<j.j.length?J(j.j[x]):null},
has(j,k){return obj(j.j)&&j.j.has(k)},
keys(j){return obj(j.j)?[...j.j.keys()]:[]},
items(j){return Array.isArray(j.j)?j.j.map(J):[]},
length(j){const v=j.j;return Array.isArray(v)?v.length:obj(v)?v.size:typeof v=="string"?v.length:0},
text(j){const v=j.j;return typeof v=="string"?v:v===null?"null":typeof v=="boolean"?String(v):v instanceof $Jn?v.t:""},
int(j){return j.j instanceof $Jn?int(j.j.t):0},
float(j){return new $F(j.j instanceof $Jn?Number(j.j.t):0)},
bool(j){return j.j===true},
kind(j){const v=j.j;return v===null?0:typeof v=="boolean"?1:v instanceof $Jn?2:typeof v=="string"?3:Array.isArray(v)?4:5}}})();
