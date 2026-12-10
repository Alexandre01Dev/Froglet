// froglet-page.js: runs a page's Froglet logic built by frog build --target web, as LilyFrame's host runs the same
// logic built by frog build --lib (lilyframe-host/src/froglet.rs). The page names the logic with
//   <script type="module" src="froglet-page.js" data-froglet="logic.js"></script>
// (data-froglet is read against the page's address, as any address in the page) and optionally data-channel="console|none|post|fetch:<url>|ws:<url>" (where send effects go, console by default)
// and data-origin="<origin>" (the window a post channel talks to; the page's own origin by default) and data-fetch-token="<header>"
// (a fetch channel sends the #token= of the page's address in that header, to the page's own origin only). The build keeps
// the code of the channel the page names only (a channel the build did not keep falls back to the console).
//
// A logic that uses std.dom (Docs/froglet/dom.md) is a script beside the page, as JavaScript is: its start() finds
// elements and adds its listeners itself, and the runtime only starts it, hands it the host's messages
// (froglet.message, to its onMessage listener) and carries its send(channel, payload) (froglet.send) to the channel.
// Such a logic exports __froglet; what follows about events and effects is for logic that returns effects instead
// (the build keeps that part only when a page's logic has no std.dom).
//
// Events: the element nearest the event's target (itself first, at most 4,096 steps up) with data-on-<type> gets it;
// the logic's handle(type, action, id) is called with that attribute's value and that element's id (or ""). A click is
// a press and a release of button 0, sent to the nearest element holding both, as LilyFrame's host makes it; a click
// with no pointer behind it (the keyboard's Enter or Space on a button, assistive technologies) is one too.
//
// Effects: the logic returns lines of tab-separated fields (\\, \t and \n escaped). They are checked as the native
// host checks them and applied in order, or refused whole when one breaks the format or a bound: at most 1 MiB, 10,000
// effects, 1,024 timers; attribute names of letters, digits and - _ : ., never on* nor srcdoc; no javascript:,
// vbscript: or non-raster data: address in a URL attribute. A missing element is a console warning and is skipped.
//
// The site builder keeps only the parts the logic uses: what lies between "//#if <part>" and "//#end" is dropped when
// the logic never names the effect (an effect it never names is then refused as unknown: the page fails closed).
// Lines starting with "//" and leading spaces are dropped from the built file.
const D=document,C=console,
S=D.querySelector("script[data-froglet]"),
A=n=>S&&S.getAttribute("data-"+n),
on=(t,f)=>D.addEventListener(t,f,!0);
// Where the page runs, as std.platform's name() and form() answer it, for CSS ([data-platform=web],
// [data-form-factor=mobile]): the target, and the device's form read once (a pointer media query: coarse and unable to
// hover is a phone, or a tablet when the screen's shorter side is at least 600 CSS pixels; the screen, not the
// viewport, which is 980 px wide on a phone when the page has no viewport meta).
{const r=D.documentElement;r.setAttribute("data-platform","web");r.setAttribute("data-form-factor",matchMedia("(hover: none) and (pointer: coarse)").matches?Math.min(screen.width,screen.height)>=600?"tablet":"mobile":"desktop")}
let L;
// The page's handle on the runtime: froglet.message(channel, payload) calls the logic's message (a std.dom logic's
// onMessage listener); froglet.send(channel, payload) is a std.dom logic's way out.
const W=globalThis.froglet={channel:null,message:(c,p)=>L&&(L.__froglet?V(L.__froglet.message,""+c,""+p):V(L.message,""+c,""+p))},
// A call into the logic: an effects logic's effects applied, or the error on the console (the page goes on).
V=(f,...a)=>{if(!f)return;let t;try{t=f(...a)}catch(e){return C.error("froglet: "+(e&&e.message||e))}
//#if effects
if(!L.__froglet)try{K(t==null?"":""+t)}catch(e){C.error("froglet: the logic's effects were refused, none applied: "+e)}
//#end
};
//#if effects
// Structure effects (html, insert, remove, move: LilyFrame's branch lily/scalpel-v2) are not part of this runtime.
// A host page may register effects of its own before the logic starts: froglet.effects[name] = {n: field count,
// check(fields) (throws a message to refuse the batch), apply(fields)}. Unregistered names are refused. The registry and
// the table of known effects have no prototype, so that "constructor" or "__proto__" names nothing. froglet.parse(text)
// checks a batch as the runtime does (its effects, or the refusal thrown), for hosts and tests.
const X=W.effects=Object.create(null),
H=new Set,
E=m=>{throw m},
// A field unescaped: \\ \t \n only.
U=f=>f.replace(/\\([\s\S]?)/g,(_,c)=>c=="\\"?"\\":c=="t"?"\t":c=="n"?"\n":E(c?"an unknown escape \\"+c:"a field ending in a lone backslash")),
Q=s=>[...s].slice(0,64).join(""),
// An Int field as Rust's i64 parse reads it.
I=s=>{if(!/^[+-]?\d+$/.test(s))E(`'${Q(s)}' is no integer`);const b=BigInt(s);if(b<-(2n**63n)||b>=2n**63n)E(`'${Q(s)}' is no integer`);return b>=-9007199254740991n&&b<=9007199254740991n?Number(b):b},
N=n=>{if(!/^[A-Za-z][-\w:.]{0,255}$/.test(n))E(`'${Q(n)}' is no attribute's name`);if(/^on/i.test(n))E(`the logic may not set the handler attribute '${n}'`);if(/^srcdoc$/i.test(n))E(`the logic may not set '${n}' (a document with its own scripts)`)},
// Rust's char::is_whitespace, for the scheme check (JavaScript's trim also takes U+FEFF).
T=s=>s.replace(/^[\t-\r \x85\xa0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]+/,""),
// A URL attribute's value as the URL parser reads its scheme.
Y=(n,v)=>{if(!/^(href|src|action|formaction|data|poster|background|cite|codebase|longdesc|lowsrc|dynsrc|ping|manifest|icon|archive|classid|profile|usemap)$/i.test(n.split(":").pop()))return;const u=Q(v.replace(/^[\0- ]+/,"").replace(/[\t\n\r]/g,"")).replace(/[A-Z]/g,c=>c.toLowerCase()),i=u.indexOf(":");if(i<0)return;const s=u.slice(0,i),r=T(u.slice(i+1));if(s=="javascript"||s=="vbscript"||s=="data"&&(!r.startsWith("image/")||r.startsWith("image/svg")))E(`the logic may not give '${n}' a ${s}: address`)},
// The effects of one call, all checked, or the reason none is taken.
P=t=>{const y=t.length>349525&&new TextEncoder().encode(t).length;if(y>1048576)E(`${y} bytes of effects (at most 1048576)`);const o=[];let n=0;for(const z of t.split("\n")){n++;const l=z.endsWith("\r")?z.slice(0,-1):z;if(!l)continue;if(o.length==1e4)E("more than 10000 effects");const f=l.split("\t"),k=f[0],h=X[k],w={__proto__:null,text:3,attr:4,rmattr:3,log:2,
//#if timer
timer:4,cancel:2,
//#end
//#if send
send:3,
//#end
}[k]||h&&h.n;try{if(typeof w!="number")E(`no effect '${[...k].slice(0,40).join("")}'`);if(f.length!=w)E(`${f.length} fields, not ${w}`);let e;if(k=="text"||k=="log"
//#if send
||k=="send"
//#end
)e=[k,...f.slice(1).map(U)];else if(k=="attr"||k=="rmattr"){const m=U(f[2]);N(m);const v=k=="attr"?U(f[3]):null;v!=null&&Y(m,v);e=[k,U(f[1]),m,v]}
//#if timer
else if(k=="timer"){if(f[3]!="0"&&f[3]!="1")E(`'${Q(f[3])}' is neither 0 nor 1`);const d=I(f[2]);e=[k,I(f[1]),d<0?0:d>2147483647?2147483647:Number(d),f[3]=="1"]}else if(k=="cancel")e=[k,I(f[1])]
//#end
else{e=[k,f.slice(1).map(U)];h.check&&h.check(e[1])}o.push(e)}catch(x){E(`effect ${n} (${k}): ${x}`)}}return o},
//#if timer
// Timers by id: [handle, due, every or 0].
M=new Map,
G=(i,d,r)=>{const o=M.get(i);o&&clearTimeout(o[0]);const t=performance.now()+d,v=[0,t,r?Math.max(d,4):0];v[0]=setTimeout(()=>B(i,v),d);M.set(i,v)},
B=(i,v)=>{if(M.get(i)!==v)return;if(v[2]){const n=performance.now();v[1]=v[1]+v[2]>n?v[1]+v[2]:n+v[2];v[0]=setTimeout(()=>B(i,v),v[1]-n)}else M.delete(i);V(L.timer,i)},
//#end
// A batch applied: the timer bound checked over it first (a set of ids), then each effect in order.
K=t=>{const o=P(t);
//#if timer
const s=new Set(M.keys());for(const e of o)e[0]=="timer"?s.add(e[1]):e[0]=="cancel"&&s.delete(e[1]);if(s.size>1024)E(`${s.size} timers (at most 1024)`);
//#end
for(const e of o){const k=e[0];if(k=="log"){C.log(e[1]);continue}
//#if timer
if(k=="timer"){G(e[1],e[2],e[3]);continue}if(k=="cancel"){const v=M.get(e[1]);v&&clearTimeout(v[0]);M.delete(e[1]);continue}
//#end
//#if send
if(k=="send"){W.send(e[1],e[2]);continue}
//#end
if(X[k]&&k!="text"&&k!="attr"&&k!="rmattr"){X[k].apply(e[1]);continue}const l=D.getElementById(e[1]);if(!l){C.warn(`froglet: no element with the id '${e[1]}'`);continue}if(k=="text")l.textContent=e[2];else if(e[3]==null)l.removeAttribute(e[2]);else{l.setAttribute(e[2],e[3]);/^data-on-/.test(e[2])&&Z(e[2].slice(8))}}},
// The element nearest n (itself first) naming a handler for type k, and the call.
J=(n,k)=>{for(let i=0;n&&i<=4096;i++,n=n.parentElement){const a=n.getAttribute&&n.getAttribute("data-on-"+k);if(a!=null)return V(L.handle,k,a,n.id)}},
Z=k=>{if(H.has(k)||/^(click|pointerdown|pointerup)$/.test(k))return;H.add(k);on(k,e=>J(e.target,k))};
let p=null;
on("pointerdown",e=>{p=e.target;J(p,"pointerdown")});
on("pointerup",e=>{const t=e.target,q=p;p=null;J(t,"pointerup");if(e.button==0&&q)for(let n=t;n;n=n.parentNode)if(n.contains(q)){J(n,"click");break}});
on("pointercancel",()=>p=null);
on("click",e=>e.detail||J(e.target,"click"));
for(const e of D.querySelectorAll("*"))for(const a of e.getAttributeNames())a.startsWith("data-on-")&&Z(a.slice(8));
W.parse=t=>P(""+t);
//#end
//#if send
// Where send effects and a std.dom logic's send go: a function the page set (froglet.channel), else the route the
// script names for that channel (data-route-<channel>="<transport>", the channel's name in lower case: an embedded
// page may talk to its host by post on one channel and to a server by fetch on another), else its data-channel.
// Each transport is made once, however many channels share it; what any of them receives goes to the logic. Routes
// are the part "route", kept when a page names one.
const Rf=c=>{const g=(a,b)=>W.message(a,b);
//#if fetch ws
const j=x=>{try{x=JSON.parse(x)}catch{return}for(const[a,b]of Array.isArray(x)?x:[[x.channel,x.payload]])g(a,b)};
//#end
if(c=="none")return()=>{};
//#if post frame
// post: to the page around this page's iframe (or its opener), {froglet:"send"}; what it posts back, {froglet:"message"},
// goes to the logic. frame:<id>: the other way, to the page of this page's iframe of that id, whose post sends come
// back, only from that iframe's window. Both to and from the origin data-origin names, else this page's. LilyFrame's
// FrogLight carries the same natively.
if(c=="post"||c.startsWith("frame:")){const o=A("origin")||location.origin,f=c!="post",w=()=>f?D.getElementById(c.slice(6))?.contentWindow:parent!=window?parent:opener;addEventListener("message",e=>{const d=e.data;e.origin==o&&d?.froglet==(f?"send":"message")&&(!f||e.source&&e.source==w())&&g(d.channel,d.payload)});return(a,b)=>w()?.postMessage({froglet:f?"message":"send",channel:a,payload:b},o)}
//#end
//#if fetch
// data-fetch-token="<header>": the token of the page's address (#token=…) goes in that header, to the page's own origin only.
if(c.startsWith("fetch:")){const u=c.slice(6),h={"content-type":"application/json"},n=A("fetch-token"),t=n&&/^[A-Za-z][A-Za-z0-9-]{0,63}$/.test(n)&&new URL(u,D.baseURI||location.href).origin==location.origin&&new URLSearchParams(location.hash.slice(1)).get("token");t&&(h[n]=t);return(a,b)=>fetch(u,{method:"POST",headers:h,body:JSON.stringify({channel:a,payload:b})}).then(r=>r.text()).then(j,e=>C.error("froglet: "+e))}
//#end
//#if ws
if(/^wss?:/.test(c)){const s=new WebSocket(c),q=[];s.onopen=()=>{for(const m of q.splice(0))s.send(m)};s.onmessage=e=>j(e.data);return(a,b)=>{const m=JSON.stringify({channel:a,payload:b});s.readyState==1?s.send(m):q.push(m)}}
//#end
return(a,b)=>C.log(`froglet: message ${a} ${b.replace(/\n/g,"\\n")}`)},
O=Rf(A("channel")||"console");
W.send=(a,b)=>(W.channel||O)(""+a,""+b);
//#if route
{const k={__proto__:null},r={__proto__:null};k[A("channel")||"console"]=O;for(const a of S?S.getAttributeNames():[]){const m=/^data-route-(.+)/.exec(a),c=m&&S.getAttribute(a);if(c)r[m[1]]=k[c]||=Rf(c)}W.send=(a,b)=>(W.channel||r[(""+a).toLowerCase()]||O)(""+a,""+b)}
//#end
//#end
//#if files
// Files the person chooses (an <input type="file" data-froglet-files>) or drops (on an element with
// data-froglet-drop, or inside one) are read as text and handed to the logic, which reaches no file itself: a "file"
// message for each (its payload is JSON: {"name", "text"}), then "files" with how many were read. At most 64 files of
// at most 32 MiB each; one over that, or that cannot be read, is a "file-refused" message with its name. Nothing is
// sent anywhere: the texts go to the page's own logic. Kept only for a page whose templates name one of the two
// attributes.
{const R=async l=>{let n=0;for(const f of[...l].slice(0,64)){if(f.size>33554432){W.message("file-refused",f.name);continue}try{W.message("file",JSON.stringify({name:f.name,text:await f.text()}));n++}catch{W.message("file-refused",f.name)}}W.message("files",""+n)},
G=(e,a)=>e.target&&e.target.closest&&e.target.closest("["+a+"]");
on("change",e=>{const i=G(e,"data-froglet-files");i&&i.files&&R(i.files).then(()=>i.value="")});
on("dragover",e=>G(e,"data-froglet-drop")&&e.preventDefault());
on("drop",e=>{if(G(e,"data-froglet-drop")){e.preventDefault();e.dataTransfer&&R(e.dataTransfer.files)}})}
//#end
try{L=await import(new URL(A("froglet")||"logic.js",D.baseURI||(S?S.src:location.href)))}catch(e){C.error("froglet: the logic's top-level code failed: "+(e&&e.message||e))}
L&&(L.start?V(L.start):C.error("froglet: the logic exports no start"));
export default W;
