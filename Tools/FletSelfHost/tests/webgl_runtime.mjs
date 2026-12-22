// node webgl_runtime.mjs: std.webgl's matrices and typed arrays in the page runtime, against plain arithmetic. Prints what
// tests/dew/webgl_runtime.want holds (tests/dew.sh).
import fs from 'node:fs'; import vm from 'node:vm'; import { fileURLToPath } from 'node:url';
const R=fileURLToPath(new URL('../../../',import.meta.url)); let t=fs.readFileSync(R+'Froglet.Js/Web/froglet-lib.js','utf8')+fs.readFileSync(R+'Tools/FrogCliSelfHost/web/froglet-vm.js','utf8');
t=t.replace(/^export /gm,'').replace(/^import .*$/gm,'')+'\n;globalThis.T={NATIVE,$mem,$F};';
globalThis.document={documentElement:{setAttribute(){},getAttribute(){return null}},addEventListener(){}};globalThis.window=globalThis;globalThis.addEventListener=()=>{};globalThis.matchMedia=()=>({matches:false,addEventListener(){}});
vm.runInThisContext(t); const {NATIVE:N,$mem,$F}=globalThis.T, f=v=>new $F(v), near=(a,b)=>a.every((v,i)=>Math.abs(v-b[i])<1e-5);
const mul=(a,b)=>{const o=Array(16).fill(0);for(let c=0;c<4;c++)for(let r=0;r<4;r++)for(let k=0;k<4;k++)o[c*4+r]+=a[k*4+r]*b[c*4+k];return o};
const rx=a=>[1,0,0,0,0,Math.cos(a),Math.sin(a),0,0,-Math.sin(a),Math.cos(a),0,0,0,0,1],ry=a=>[Math.cos(a),0,-Math.sin(a),0,0,1,0,0,Math.sin(a),0,Math.cos(a),0,0,0,0,1],rz=a=>[Math.cos(a),Math.sin(a),0,0,-Math.sin(a),Math.cos(a),0,0,0,0,1,0,0,0,0,1];
const o=new Float32Array(16),i=new Float32Array(16),p=new Float32Array(16); N['std.webgl.matrixPlace'](o,...[1,2,3,.4,.5,.6,2,3,.5].map(f));
const want=mul([1,0,0,0,0,1,0,0,0,0,1,0,1,2,3,1],mul(rz(.6),mul(ry(.5),mul(rx(.4),[2,0,0,0,0,3,0,0,0,0,.5,0,0,0,0,1]))));
console.log('place',near([...o],want)); console.log('inverse',N['std.webgl.matrixInverse'](i,o)); N['std.webgl.matrixProduct'](p,o,i); console.log('product with it',near([...p],[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]));
const persp=new Float32Array([1.2,0,0,0,0,1.5,0,0,0,0,-1.01,-1,0,0,-.2,0]); N['std.webgl.matrixInverse'](i,persp); N['std.webgl.matrixProduct'](i,persp,i); console.log('in place, a perspective',near([...i],[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]));
const sight=new Float32Array([1,0,0,9,-1,0,0,9,0,1,0,9,0,-1,0,9,0,0,1,9,0,0,-1,9,0,0,5]),reach=(at,r,m=o)=>N['std.webgl.matrixReach'](m,...[...at,r].map(f),sight).f;
N['std.webgl.matrixPlace'](o,...[1,2,3,0,0,0,2,3,.5].map(f)); console.log('reach',reach([0,0,0],0),reach([1,1,2],0),reach([5,0,0],0),reach([5,0,0],1),reach([0,3,0],.5),reach([0,3,0],1));
console.log('no inverse',N['std.webgl.matrixInverse'](i,new Float32Array(16)));
const a=N['std.webgl.Float32Array'](4); $mem(a,'set',[1,f(2.5)]); $mem(a,'setAll',[[1,f(.5)],2]); console.log([...a],$mem(a,'get',[1]) instanceof $F,$mem(a,'length',[],true)); const n=$mem(a,'asInts',[]); $mem(n,'set',[0,7]); console.log(new Int32Array(a.buffer)[0],$mem($mem(a,'part',[1,3]),'length',[],true));
for(const g of[()=>$mem(a,'get',[4]),()=>$mem(a,'set',[-1,0]),()=>$mem(a,'setAll',[[1,2],3]),()=>N['std.webgl.Float32Array'](-1),()=>N['std.webgl.matrixProduct'](a,a,a),()=>$mem(a,'setAll',[[1],2n**60n]),()=>N['std.webgl.Float32Array'](2n**60n),()=>N['std.webgl.Float32Array']('4'),()=>$mem(a,'setAll',[['4']])])try{g();console.log('no error')}catch(e){console.log(e.message)}
const wait=(name,...a)=>new Promise(done=>N['std.webgl.'+name](...a,v=>done(v)));
let seen=null; globalThis.MutationObserver=class{constructor(f){this.f=f}observe(e,o){seen=[e,o.childList,o.subtree];this.f()}}; let heard=0; N['std.webgl.onContent'](7,()=>{heard++}); console.log('content',heard,...seen);
const parts=[[1,2],[3,4,5]]; let read=0; globalThis.fetch=async u=>({ok:u!='/none',body:{getReader(){let i=0;return{read:async()=>i<parts.length?(read++,{done:false,value:new Uint8Array(parts[i++])}):{done:true},cancel(){}}}}});
console.log('bytes',[...await wait('loadBytes','/a',5)],await wait('loadBytes','/none',5)); read=0; console.log('too long',await wait('loadBytes','/a',1),read); globalThis.fetch=async()=>{throw Error('refused')}; console.log('refused',await wait('loadBytes','/a',5));
globalThis.createImageBitmap=async b=>{if(b.type!='image/png')throw Error('no image');return b.size}; console.log('image',await wait('imageOf',new Uint8Array(3),'image/png'),await wait('imageOf',new Uint8Array(3),'text/html'));
console.log('utf-8',N['std.toUtf8']('é😀').join(' '),N['std.fromUtf8']([0xef,0xbb,0xbf,0xc3,0xa9,0xff,65])=='\uFEFFé\uFFFDA');
