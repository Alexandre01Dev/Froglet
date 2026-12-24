// planches.mjs : refait 2-choix.png, 3-bras.png et mascotte.png a partir des fichiers de logo/ et mascotte/ (macOS : utilise sips)
import fs from 'fs'; import os from 'os'; import path from 'path'; import zlib from 'zlib'; import {execFileSync} from 'child_process'; import {fileURLToPath} from 'url';
import {POSES} from './marionnette.mjs'; import {pose} from './fabrique.mjs';
const PRO=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..'),TMP=fs.mkdtempSync(path.join(os.tmpdir(),'froglet-')),BG='#F8FBF3',NUIT='#16382A',ENCRE='#1E5138',GRIS='#5F7467',FILET='#DFE6D8';
const nu=t=>t.replace(/^<svg[^>]*>/,'').replace(/<\/svg>\s*$/,'').replace(/<title>.*?<\/title>/,''),memo={};
const lit=n=>memo[n]??=(()=>{const s=fs.readFileSync(`${PRO}/logo/couleurs-fixes/${n}.svg`,'utf8');return{vb:s.match(/viewBox="([^"]+)"/)[1].split(' ').map(Number),t:nu(s)}})();
const svg=(vb,t,x,y,w,h)=>`<svg x="${x.toFixed(1)}" y="${y.toFixed(1)}" width="${w.toFixed(1)}" height="${h.toFixed(1)}" viewBox="${vb.join(' ')}">${t}</svg>`;
const L=(n,x,y,w)=>{const o=lit(n);return svg(o.vb,o.t,x,y,w,w*o.vb[3]/o.vb[2])},haut=(n,w)=>w*lit(n).vb[3]/lit(n).vb[2];              // largeur imposee
const pied=(vb,t,x,y,w,h)=>{const k=Math.min(w/vb[2],h/vb[3]);return svg(vb,t,x+(w-vb[2]*k)/2,y+h-vb[3]*k,vb[2]*k,vb[3]*k)};                   // pose au bas d'une boite
const P=(i,x,y,w,h,pal='clair')=>{const o=pose(POSES[i],i,pal,false,true);return pied(o.vb,nu(o.txt),x,y,w,h)};
const R=(x,y,w,h,f)=>`<rect x="${x}" y="${y}" width="${w}" height="${h}" fill="${f}"/>`,t=(x,y,s,c=ENCRE,z=19)=>`<text x="${x}" y="${y}" font-family="Avenir Next" font-weight="600" font-size="${z}" fill="${c}">${s}</text>`;
const image=(s,w,h,f)=>{const a=path.join(TMP,'p.svg');fs.writeFileSync(a,`<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}">${s}</svg>`);execFileSync('sips',['-s','format','png',a,'--out',f],{stdio:'ignore'})};
// lit un petit PNG et le redessine en gros pixels
function pixels(f){const b=fs.readFileSync(f);let i=8,w,h,ct;const id=[];while(i<b.length){const n=b.readUInt32BE(i),k=b.toString('latin1',i+4,i+8),d=b.subarray(i+8,i+8+n);if(k==='IHDR'){w=d.readUInt32BE(0);h=d.readUInt32BE(4);ct=d[9]}if(k==='IDAT')id.push(d);i+=12+n}
  const r=zlib.inflateSync(Buffer.concat(id)),k=ct===6?4:3,s=w*k,o=Buffer.alloc(h*s);for(let y=0;y<h;y++){const ft=r[y*(s+1)];for(let x=0;x<s;x++){const v=r[y*(s+1)+1+x],a=x>=k?o[y*s+x-k]:0,u=y?o[(y-1)*s+x]:0,c=y&&x>=k?o[(y-1)*s+x-k]:0,q=a+u-c,A=Math.abs(q-a),B=Math.abs(q-u),D=Math.abs(q-c);o[y*s+x]=(v+[0,a,u,(a+u)>>1,A<=B&&A<=D?a:B<=D?u:c][ft])&255}}return{w,h,k,o}}
const gros=(n,fond,x0,y0,z)=>{const f=path.join(TMP,'q.png');image(R(0,0,16,16,fond)+svg([0,0,160,160],lit(n).t,0,0,16,16),16,16,f);const I=pixels(f);let s='';for(let y=0;y<I.h;y++)for(let x=0;x<I.w;x++){const q=(y*I.w+x)*I.k;s+=R(x0+x*z,y0+y*z,z+.4,z+.4,`rgb(${I.o[q]},${I.o[q+1]},${I.o[q+2]})`)}return s};
// ---------- 2-choix.png
{let s=R(0,0,1600,2140,BG)+L('marque',38,34,880)+t(32,44,'La marque')+R(960,0,640,440,NUIT)+L('marque-sombre',1056,8,452)+t(984,44,'Sur fond sombre','#F1F8E9')+R(960,440,320,410,'#FFF')+L('marque-noir',978,506,284)+t(984,476,'Une couleur','#111')+R(1280,440,320,410,ENCRE)+L('marque-blanc',1298,506,284)+t(1304,476,'Renversée','#fff')
  +R(0,850,1600,2,FILET)+L('mot',66,862,1470)+t(32,892,'Le mot')+R(0,1510,1600,2,FILET)+L('mot-chocolat',40,1548,720)+t(32,1548,'Avec son chocolat chaud')+R(800,1510,800,370,NUIT)+L('mot-chocolat-sombre',840,1548,720)+t(832,1548,'Le même, la nuit','#F1F8E9')
  +R(0,1880,1600,2,FILET)+t(32,1922,'En petit : la marque jusqu’à 48 px, ensuite le F seul, redessiné');const B=2090;
  [128,96,64,48].reduce((x,w)=>{s+=L('marque',x,B-haut('marque',w),w)+t(x+6,2116,`${w} px`,GRIS,14);return x+w+26},30);[48,32,24,16].reduce((x,w)=>{s+=L('f-petit',x,B-w,w)+t(x,2116,`${w}`,GRIS,14);return x+w+30},530);
  s+=gros('f-petit',BG,780,B-104,6.5)+t(780,2116,'16 px, agrandi',GRIS,14)+R(930,B-120,120,120,NUIT)+gros('f-petit-sombre',NUIT,938,B-112,6.5)+L('mot',1110,B-haut('mot',250),250)+L('mot-noir',1400,B-haut('mot-noir',160),160)+t(1116,2116,'250 et 160 px de large',GRIS,14);image(s,1600,2140,PRO+'/2-choix.png')}
// ---------- 3-bras.png
{const s=R(0,0,1600,1880,BG)+L('mot-bras',70,40,1460)+t(32,40,'Le bras allongé, en deux couleurs')+R(0,700,1600,2,FILET)+L('mot-bras-vert',70,740,1460)+t(32,740,'Le même, d’un seul vert')+R(0,1400,1600,300,NUIT)+L('mot-bras-sombre',90,1420,620)+L('mot-bras-vert-sombre',890,1420,620)
  +R(0,1700,500,180,'#fff')+L('mot-bras-noir',70,1712,360)+R(500,1700,500,180,ENCRE)+L('mot-bras-blanc',570,1712,360)+L('mot-bras',1040,1770,200)+L('mot-bras',1270,1791,150)+L('mot-bras',1450,1813,100)+t(1040,1738,'200, 150 et 100 px de large',GRIS,14);image(s,1600,1880,PRO+'/3-bras.png')}
// ---------- mascotte.png
{let s=R(0,0,1600,2080,BG)+P(3,40,30,560,500)+L('mot',590,210,520)+R(1130,0,470,560,NUIT)+P(9,1160,40,410,490,'sombre')+R(0,560,1600,2,FILET);[0,1,2,4,5,6,7,8,9,11,12].forEach((i,k)=>{const x=(k%4)*400,y=580+Math.floor(k/4)*440;s+=P(i,x+30,y+40,340,340)+t(x+30,y+26,POSES[i].nom,ENCRE,18)});
  s+=t(1230,1486,'En petit : 64 et 48 px',ENCRE,18);[3,4,6,8].forEach((i,k)=>{s+=P(i,1230+k*84,1510,64,64)});[0,9,11,12].forEach((i,k)=>{s+=P(i,1230+k*70,1600,48,48)});s+=P(10,1230,1660,300,150)+R(0,1900,1600,180,NUIT);[0,3,4,5,6,7,8,11,12].forEach((i,k)=>{s+=P(i,30+k*174,1920,150,140,'sombre')});image(s,1600,2080,PRO+'/mascotte.png')}
fs.rmSync(TMP,{recursive:true,force:true});console.log('2-choix.png, 3-bras.png, mascotte.png');
