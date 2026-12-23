// marque.mjs : LA MARQUE. La boucle du L repasse devant la barre, fait un tour autour du bras, et son bout pend.
import * as g from './geo.mjs'; import {leF,ruban,leL,barreDroite,PTE,epaissir} from './froglet.mjs';
const {ecrit,decale,add,sub,mul,uni,perp,deg,arc,arrondis,extrait,envers,croise,tan0,tan1,droite,bout,cadre,pt}=g;
const BD=barreDroite([430,566],111.5,8,790,{h:62,h2:104});
export const AXE=[{p:[297,372],d:86,w:43},{p:[308,452],w:43},{p:[398,522],w:44},{p:[560,474],d:-37,w:45,seg:[[728,347],[806,8]],puis:[[.62,47]]},{p:[704,8],d:180,w:62,seg:BD.haut},{p:BD.X(214),d:111.5,w:72},{p:BD.X(576),d:111.5,w:72,seg:BD.bas},
  {p:[264,790],d:180,w:50},{p:[194,734],d:-90,w:43},{p:[272,682],d:3,w:43},{p:[404,730],d:36,w:49,libre:1},{p:[560,794],d:0,w:64},{p:[846,694],d:-33,w:42}];
export const Z={bande:[5,6.02],barreB:[5.95,6.98],retour:[9,11]};
export const BRAS=[{p:[196,391],d:14,w:78},{p:[300,415],w:62},{p:[394,436],d:12,w:56}];
export const QUEUE=[{p:[262,392],d:97,w:41},{p:[249,480],w:40},{p:[262,572],d:70,w:37}];
export function marque(o={}){const j=o.jeu||13,R=ruban(epaissir(o.axe||AXE,o.epais)),B=ruban(o.bras||BRAS),n=a=>{const i=Math.floor(a);return R.ab[i]+(a-i)*((R.ab[i+1]??1)-R.ab[i])};
  const z=(b,a,c)=>R.zone(b,n(a),n(c)).map(x=>x.c),long=(S,a,b)=>[droite(sub(S[0][0],mul(tan0(S[0]),a)),S[0][0]),...S,droite(S[S.length-1][3],add(S[S.length-1][3],mul(tan1(S[S.length-1]),b)))];
  // --- le bras, coupe par la corde qui passe devant : epaule d'un cote, main de l'autre
  const cG=long(decale(z('e',0,2),j),60,0),cD=long(decale(z('i',0,2),-j),60,0),tot=[0,1];              // corde descendante : bord gauche = ext, bord droit = int
  const hG=B.C('i',tot,cG)[0],bG=B.C('e',tot,cG)[0],hD=B.C('i',tot,cD)[0],bD=B.C('e',tot,cD)[0],at=x=>({i:x.i,t:x.t});
  const T=(b,x)=>uni(g.d1((b==='e'?B.ext:B.int)[x.i],x.t)),seg=(L,a,b)=>a.j+a.u<b.j+b.u?extrait(L,a.j,a.u,b.j,b.u):envers(extrait(L,b.j,b.u,a.j,a.u));
  const F=leF({h:{p:hG.p,d:T('i',hG)},b:{p:bG.p,d:T('e',bG)},bout:seg(cG,hG,bG)},{rcb:3,...o});
  const fE=B.ext[B.ext.length-1][3],fI=B.int[B.int.length-1][3],u=tan1(B.axe[B.axe.length-1]);
  const main=arrondis([{s:[...B.b('i',at(hD),B.fin('i')),...bout(fI,fE,u,1,1),...envers(B.b('e',at(bD),B.fin('e')))],r:3},{s:seg(cD,bD,hD),r:3}]);
  // --- le bout qui pend, coupe par le dessous du bras
  const Qr=ruban(o.queue||QUEUE),sous=decale(B.ext,j),qE=Qr.C('e',[0,1],sous)[0],qI=Qr.C('i',[0,1],sous)[0],uq=tan1(Qr.axe[Qr.axe.length-1]);
  const queue=arrondis([{s:[...Qr.b('e',at(qE),Qr.fin('e')),...bout(Qr.ext[Qr.ext.length-1][3],Qr.int[Qr.int.length-1][3],uq,1,1),...envers(Qr.b('i',at(qI),Qr.fin('i')))],r:3},{s:seg(sous,qI,qE),r:3}]);
  // --- le L : la corde passe devant sa propre barre
  const L=leL(R,Z,{boucleHaut:false,avance:158,pte:PTE,rc:3,...o,entailles:[F.zNez],bande:{dessus:decale(z('i',1.6,3.5),-j),dessous:decale(z('e',1.6,3.5),j)}});
  const tout=[...F.c,...main,...queue,...L.pieces.flat(),...(L.tete||[])];
  return{F,main,queue,L,R,B,cadre:cadre(tout)}}
