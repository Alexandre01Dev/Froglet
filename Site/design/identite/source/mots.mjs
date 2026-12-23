// mots.mjs : le mot FROGLET, bras simple puis bras allonge. F et sa tete, ROG et ET en petites capitales, le L manuscrit et sa fleche sur la ligne.
import * as g from './geo.mjs'; import * as Q from './lettres.mjs'; import {leF,ruban,leL,barreDroite,PTEM,epaissir} from './froglet.mjs';
const {arc,deg,add,sub,mul,perp,cadre,decale,extrait,envers,tan0}=g;
export const PIED=818,S=.19,penche=(c,x,k=1)=>c.map(s=>s.map(p=>[x+(p[0]-S*p[1])*k,PIED+p[1]*k]));
export const brasRond=(m={c:[414,441],r:24.5,d:12})=>{const d=deg(m.d);return{h:{p:add(m.c,mul(perp(d),-m.r)),d:deg(m.dh||m.d+3)},b:{p:add(m.c,mul(perp(d),m.r)),d:deg(m.db||m.d-5)},bout:arc(m.c,m.r,m.d-90,m.d+90)}};
export function axeMot(lx,o={}){const q=(x,y)=>[lx+x-S*y,PIED+y],b=o.base||210;
  const B=barreDroite(q(0,-190),100.8,PIED-712,PIED-23,{h:58,h2:72});
  const T=q(51,-712),D0=q(10,-372),C0=q(0,-84),Rr=q(b,-41);
  return[{p:D0,d:-51,w:29,seg:[add(D0,mul(deg(-51),192)),add(T,[90,0])],puis:[[.62,41]]},{p:T,d:180,w:57,seg:B.haut},{p:B.X(PIED-530),d:100.8,w:66},{p:B.X(PIED-176),d:100.8,w:65,seg:B.bas},
    {p:q(-76,-23),d:180,w:46},{p:q(-162,-71),d:-90,w:39},{p:q(-98,-120),d:3,w:39},{p:C0,d:39,w:44,libre:1,seg:[add(C0,mul(deg(39),108)),sub(Rr,mul(deg(-13),112))],puis:[[.48,54]]},{p:Rr,d:-13,w:37}]}
export const ZM={monte:[0,.6],barre:[1.6,3],barreB:[2.9,3.95],retour:[6,7.6]};
export function mot(o={}){const p={xR:198,oL:196,gE:24,s:.50,...o};
  const F=leF(brasRond(o.main),o),R=Q.R_(),O=Q.O_(),G=Q.G_(),E=Q.E_(),T=Q.T_();
  let x=p.xR;const L=[];const pose=(l,av)=>{L.push(...l.c.map(c=>penche(c,x)));x+=l.l+av};
  pose(R,p.kRO??18);pose(O,p.kOG??19);pose(G,0);const lx=x+p.oL;
  const A=ruban(epaissir(axeMot(lx,p),o.epais)),Lt=leL(A,ZM,{s:p.s,avance:150,pte:PTEM,rj:120,ru:8,ro:6,...o}),tip=Lt.F.nez.arc[0][0][0];
  x=Math.max(tip,Lt.F.P[0]-4)+p.gE;pose(E,p.kET??15);pose(T,0);
  const tout=[...F.c,...Lt.pieces.flat(),...(Lt.tete||[]),...L.flat()];
  return{F,A,Lt,L,cadre:cadre(tout)}}

// ================================================================ LE BRAS ALLONGE : une seule ligne, l'epaule, le bras au-dessus de ROG, la boucle, la barre, la fleche
export function motBras(o={}){const p={xR:198,oL:196,gE:24,s:.5,base:210,jeu:13,yb:434,...o},j=p.jeu;
  const R=Q.R_(),O=Q.O_(),G=Q.G_(),E=Q.E_(),T=Q.T_();let x=p.xR;const L=[];const pose=(l,av)=>{L.push(...l.c.map(c=>penche(c,x)));x+=l.l+av};
  pose(R,18);pose(O,19);pose(G,0);const lx=x+p.oL,q=(a,b)=>[lx+a-S*b,PIED+b],B=barreDroite(q(0,-190),100.8,PIED-712,PIED-23,{h:58,h2:72});
  const X=B.X(p.yb+4),Tp=q(51,-712),C0=q(0,-84),Rr=q(p.base,-41);
  // la ligne entiere
  const N=[{p:[196,391],d:15,w:78},{p:[372,423],w:57},{p:[(372+X[0])/2+30,p.yb+1],w:47},{p:X,d:-3,w:44,seg:[add(X,mul(deg(-3),118)),add(Tp,[104,0])],puis:[[.55,45]]},{p:Tp,d:180,w:57,seg:B.haut},{p:B.X(PIED-530),d:100.8,w:66},{p:B.X(PIED-176),d:100.8,w:65,seg:B.bas},
    {p:q(-76,-23),d:180,w:46},{p:q(-162,-71),d:-90,w:39},{p:q(-98,-120),d:3,w:39},{p:C0,d:39,w:44,libre:1,seg:[add(C0,mul(deg(39),108)),sub(Rr,mul(deg(-13),112))],puis:[[.48,54]]},{p:Rr,d:-13,w:37}];
  const A=ruban(epaissir(N,o.epais,2)),n=a=>{const i=Math.floor(a);return A.ab[i]+(a-i)*((A.ab[i+1]??1)-A.ab[i])},z=(b,a,c)=>A.zone(b,n(a),n(c)).map(x=>x.c);
  // la barre passe devant : le bras s'arrete a son bord gauche, la boucle repart a son bord droit
  const bG=decale(z('e',5,6),j),bD=decale(z('i',5,6),-j),Zb=[n(1.2),n(3.9)],gI=A.C('i',Zb,bG)[0],gE=A.C('e',Zb,bG)[0],dI=A.C('i',Zb,bD)[0],dE=A.C('e',Zb,bD)[0];
  const seg=(M,a,b)=>a.j+a.u<b.j+b.u?extrait(M,a.j,a.u,b.j,b.u):envers(extrait(M,b.j,b.u,a.j,a.u)),at=x=>({i:x.i,t:x.t});
  const kI=A.int.ab.findIndex(a=>a[0]>=n(1)-1e-6),kE=A.ext.ab.findIndex(a=>a[0]>=n(1)-1e-6);
  const bras={h:{p:A.int[kI][0],d:tan0(A.int[kI])},b:{p:A.ext[kE][0],d:tan0(A.ext[kE])},suiteH:extrait(A.int,kI,0,gI.i,gI.t),suiteB:envers(extrait(A.ext,kE,0,gE.i,gE.t)),bout:seg(bG,gI,gE)};
  const F=leF(bras,{rcb:3,...o}),Lt=leL(A,{barreB:[5.9,6.95],retour:[9,10.6]},{s:p.s,avance:150,pte:PTEM,ru:8,ro:6,...o,boucleHaut:false,depart:{e:at(dE),i:at(dI),s:seg(bD,dI,dE)}});
  x=Math.max(Lt.F.nez.arc[0][0][0],Lt.F.P[0]-4)+p.gE;pose(E,15);pose(T,0);
  const tout=[...F.c,...Lt.pieces.flat(),...(Lt.tete||[]),...L.flat()];
  return{F,A,Lt,L,cadre:cadre(tout)}}
