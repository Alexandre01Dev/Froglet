// fabrique.mjs : refait tous les fichiers du dossier pro/ a partir des dessins.
//   node source/fabrique.mjs          (depuis pro/ ; aucune installation, macOS pour les images .png)
import fs from 'fs'; import path from 'path'; import {fileURLToPath} from 'url';
import {fichier} from './export.mjs'; import {pourPetit,JOUR_SOMBRE,COUL,COULM,AIDE,AIDEM,elsMarque,elsMot,elsBras,elsF,elsPetitF,page,cadreEls} from './elements.mjs'; import {POSES} from './marionnette.mjs';
const PRO=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
function logos(dir){const plat=dir+'/couleurs-fixes';fs.mkdirSync(plat,{recursive:true});const out=[];
  const sortir=(nom,o)=>{fs.writeFileSync(`${dir}/${nom}.svg`,fichier(o));fs.writeFileSync(`${plat}/${nom}.svg`,fichier(o,true));out.push(nom)};
  const S={jeu:JOUR_SOMBRE},B={jeu:JOUR_SOMBRE,encoche:JOUR_SOMBRE},M=elsMarque(),MS=elsMarque(false,S),U=elsMarque(true),UB=elsMarque(true,B),W=elsMot(),WU=elsMot(true),WB=elsMot(true,false,B),WC=elsMot(false,true),F=elsF();
  const pm=page(M.cadre,44),pw=page(W.cadre,40),pf=page(F.cadre,56,80,true);
  const base={aide:AIDE};
  for(const [suf,c] of [['',COUL.clair],['-sombre',COUL.sombre]]){
    sortir('marque'+suf,{...base,titre:'Froglet',note:'La marque FL. La grenouille (le F) tient le L par la corde de sa boucle.',cls:'froglet-marque'+suf,coul:c,els:(suf?MS:M).els,...pm});
    sortir('mot'+suf,{...base,titre:'Froglet',note:'Le mot FROGLET.',cls:'froglet-mot'+suf,coul:c,els:W.els,...pw});
    sortir('mot-chocolat'+suf,{...base,titre:'Froglet',note:'Le mot FROGLET, avec le chocolat chaud.',cls:'froglet-mot-chocolat'+suf,coul:c,els:WC.els,...pw});
    sortir('f'+suf,{...base,titre:'Froglet',note:'Le F seul : la grenouille debout.',cls:'froglet-f'+suf,coul:c,els:F.els,...pf})}
  for(const [suf,c] of [['-noir',{encre:'#111111',fond:'#FFFFFF'}],['-blanc',{encre:'#FFFFFF',fond:'#1E5138'}]]){
    sortir('marque'+suf,{...base,titre:'Froglet',note:'La marque en une seule couleur.',cls:'froglet-marque'+suf,coul:c,els:(suf==='-blanc'?UB:U).els,...pm});
    sortir('mot'+suf,{...base,titre:'Froglet',note:'Le mot en une seule couleur.',cls:'froglet-mot'+suf,coul:c,els:(suf==='-blanc'?WB:WU).els,...pw})}
  const BR=elsBras(),BS=elsBras(false,S),BU=elsBras(true),BB=elsBras(true,B),pb=page(BR.cadre,40);
  for(const [suf,c] of [['',COUL.clair],['-sombre',COUL.sombre]]){
    sortir('mot-bras'+suf,{...base,titre:'Froglet',note:"Le mot FROGLET, le bras allongé : une seule ligne, de l'épaule à la flèche.",cls:'froglet-mot-bras'+suf,coul:c,els:(suf?BS:BR).els,...pb});
    sortir('mot-bras-vert'+suf,{...base,titre:'Froglet',note:'Le bras et le L du même vert : une seule ligne, une seule couleur.',cls:'froglet-mot-bras-vert'+suf,coul:{...c,L:c.grenouille},els:(suf?BS:BR).els,...pb})}
  for(const [suf,c] of [['-noir',{encre:'#111111',fond:'#FFFFFF'}],['-blanc',{encre:'#FFFFFF',fond:'#1E5138'}]])sortir('mot-bras'+suf,{...base,titre:'Froglet',note:'Le bras allongé, en une seule couleur.',cls:'froglet-mot-bras'+suf,coul:c,els:(suf==='-blanc'?BB:BU).els,...pb});
  const PF=elsPetitF();for(const [suf,c] of [['',COUL.clair],['-sombre',COUL.sombre]])sortir('f-petit'+suf,{...base,titre:'Froglet',note:"Le F redessiné pour 48, 32, 24 et 16 px (favicon, icône de fichier) : plus trapu, œil plus gros, sans reflet. 10 unités = 1 pixel à 16 px.",cls:'froglet-f-petit'+suf,coul:suf?c:{...c,grenouille:pourPetit(c.grenouille)},vb:[0,0,160,160],dx:0,dy:0,els:PF.els});
  return out}

export function pose(P,i,pal='clair',anime=false,fixe=false){const els=P.f(),b=cadreEls(els),m=40,vb=[0,0,Math.ceil(b[2]-b[0]+2*m),Math.ceil(b[3]-b[1]+2*m)];
  return{nom:String(i+1).padStart(2,'0')+'-'+P.id,vb,txt:fichier({titre:'Froglet : '+P.nom.toLowerCase(),note:`La mascotte de Froglet : ${P.nom.toLowerCase()}. Chaque membre est un groupe qui tourne autour de son articulation (transform-origin).`,cls:'froglet-'+P.id.toLowerCase(),aide:AIDEM,coul:COULM[pal],els,vb,dx:Math.round(m-b[0]),dy:Math.round(m-b[1]),css:P.css,anime},fixe)}}
// ---------- les pages : un seul fichier chacune, sans reseau
const nu=t=>t.replace(/>\s*<title>.*?<\/title>\s*(<!--.*?-->)?/s,'>').replace(/\s*<!--.*?-->/gs,'').replace(/ role="img" aria-label="[^"]*"/,' aria-hidden="true"').replace(/ id="[^"]*"/g,'').replace(/\n\s*/g,' ');
async function paquet(noms){let s='const MODULES = {}\n';for(const n of noms){const f=path.join(PRO,'source',n+'.mjs'),ex=Object.keys(await import(f));
  const t=fs.readFileSync(f,'utf8').replace(/import \* as (\w+) from '\.\/(\w+)\.mjs';?/g,'const $1=MODULES.$2;').replace(/import \{([^}]+)\} from '\.\/(\w+)\.mjs';?/g,'const {$1}=MODULES.$2;').replace(/^export (const|let|function)/gm,'$1');s+=`MODULES.${n} = (() => {\n${t.trim()}\nreturn { ${ex.join(', ')} } })()\n`}return s.replace(/<\//g,'<\\/')}
async function pages(){const L={marque:'marque',mot:'mot','mot-chocolat':'mot-chocolat','mot-bras':'mot-bras',f:'f'},V={};
  for(const k in L)V[k]=nu(fs.readFileSync(`${PRO}/logo/couleurs-fixes/${L[k]}.svg`,'utf8'));POSES.forEach((P,i)=>{V[P.id]=nu(pose(P,i,'clair',false,true).txt)});
  const js=x=>JSON.stringify(x).replace(/</g,'\\u003c');
  const ed=fs.readFileSync(PRO+'/source/editeur.html','utf8').replace('/*MODULES*/',()=>MOD).replace('/*VIGNETTES*/',()=>js(V));fs.writeFileSync(PRO+'/editeur.html',ed);
  const D=POSES.map((P,i)=>{const o=pose(P,i);return{nom:P.nom,fichier:o.nom,svg:o.txt}});
  const ma=fs.readFileSync(PRO+'/source/mascotte.html','utf8').replace('/*POSES*/',()=>js(D)).replace('/*COULEURS*/',()=>js(COULM));fs.writeFileSync(PRO+'/mascotte.html',ma);return[ed.length,ma.length]}
let MOD='';
if(process.argv[1]===fileURLToPath(import.meta.url)){
  const n=logos(PRO+'/logo');fs.mkdirSync(PRO+'/mascotte',{recursive:true});POSES.forEach((P,i)=>{const o=pose(P,i);fs.writeFileSync(`${PRO}/mascotte/${o.nom}.svg`,o.txt)});
  MOD=await paquet(['geo','froglet','lettres','marque','mots','pieces','export','elements','marionnette']);const [a,b]=await pages();
  console.log(n.length+' fichiers dans logo/, '+POSES.length+' dans mascotte/, editeur.html '+(a/1024).toFixed(0)+' Ko, mascotte.html '+(b/1024).toFixed(0)+' Ko')}
