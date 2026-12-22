// lettres.mjs : R O G E T, dessinees droites (pied a y=0, haut a y=-H) puis penchees comme le L.
// L'ADN du F : le montant s'effile vers un pied rond, le bras finit comme le nez, le coin du haut est courbe.
import * as g from './geo.mjs';
const {add,sub,mul,uni,perp,mix,deg,pt,arc,morceau,envers,droite,arrondis,dist,tan0,tan1,croise,extrait}=g;
export const cb=(a,da,b,db,k=.36,k2)=>{const L=dist(a,b);return[a,add(a,mul(deg(da),L*k)),sub(b,mul(deg(db),L*(k2||k))),b]};
export const H=316;
// ellipse, sens horaire a l'ecran : droite, bas, gauche, haut
export function ell(cx,cy,a,b,k=.5523,pen=0){const P=(x,y)=>[cx+x+pen*y,cy+y],K=k;return[
  [P(a,0),P(a,b*K),P(a*K,b),P(0,b)],[P(0,b),P(-a*K,b),P(-a,b*K),P(-a,0)],[P(-a,0),P(-a,-b*K),P(-a*K,-b),P(0,-b)],[P(0,-b),P(a*K,-b),P(a,-b*K),P(a,0)]]}
// bout de bras : petit nez. haut : bord superieur (direction dh), bas : bord inferieur qui revient (direction db)
const nez=(x,y,r,dh,db)=>arc([x-r,y+r],r,dh-90,db-90+0);
export const R_=(o={})=>{const h=H,e=70,p=59,ch=[[67,-262],[126,-262]];
  const pied=arc([34.5,-28],29,4,176), g1=[cb(pied[pied.length-1][3],-94,[0,-h],-89)];
  // fut a gauche, coin courbe, panse, jambe
  const panse=[droite([0,-h],[112,-h-2]),[[112,-h-2],[178,-h-2],[214,-h+38],[214,-h+94]],[[214,-h+94],[214,-h+146],[186,-h+184],[140,-h+196]]];
  const jp=arc([196,-29],30.5,-36,128+8), jd=[cb([140,-h+196],40,jp[0][0],57,.30)], jg=[cb(jp[jp.length-1][3],-129,[66,-112],-138,.32)];
  const fd=[cb([66,-112],93,pied[0][0],95)];
  const c=arrondis([{s:g1,r:36},{s:panse,r:9},{s:[...jd,...jp,...jg],r:7},{s:[...fd,...pied]}]);
  const k=[droite([68,-h+53],[112,-h+52]),[[112,-h+52],[138,-h+52],[151,-h+70],[151,-h+94]],[[151,-h+94],[151,-h+122],[134,-h+141],[100,-h+144]],droite([100,-h+144],[67,-h+145]),droite([67,-h+145],[68,-h+53])];
  return{c:[c,arrondis([{s:k.slice(0,4),r:7},{s:k.slice(4),r:7}])],l:226}};
export const O_=()=>({c:[ell(124,-H/2,124,H/2+7,.56),ell(126,-H/2,57,H/2-50,.56,-.06)],l:248});
export const G_=()=>{const E=ell(124,-H/2,124,H/2+7,.56),I=ell(127,-H/2,58,H/2-50,.56,-.05);
  // bout du haut : arc entre le bord exterieur et le bord interieur
  const e0=morceau(E[3],0,.60),i0=morceau(I[3],0,.55),a=e0[3],b=i0[3],m=mix(a,b,.5),r=dist(a,b)/2,cap=(()=>{const u=uni(add(tan1(e0),tan1(i0))),k=.56,s=uni(sub(b,a)),q=add(m,mul(u,r));return[[a,add(a,mul(u,r*k)),sub(q,mul(s,r*k)),q],[q,add(q,mul(s,r*k)),add(b,mul(u,r*k)),b]]})();
  // cote droit : remonte jusqu'a la barre
  const y1=-176,y2=-121,xd=246, droit=[[E[0][3],add(E[0][3],[66,0]),[xd+1,-52],[xd+1,-128]],droite([xd+1,-128],[xd,y1])];
  const bl=arc([150,(y1+y2)/2],(y2-y1)/2,-91.5,-271.5), dessus=[droite([xd,y1],bl[0][0])], dessous=[droite(bl[bl.length-1][3],[186,y2])];
  const int=[[[186,y2],[180,-76],[156,-50],I[0][3]]];
  const c=arrondis([{s:[...envers([e0]),...envers([E[2]]),...envers([E[1]]),...droit],r:26},{s:[...dessus,...bl,...dessous],r:8},{s:[...int,I[1],I[2],i0,...envers(cap)]}]);
  return{c:[c],l:252}};
const bras=(y,L,e,x0,f=1)=>{ // bras de E : y = bord haut au montant, L = bout, e = epaisseur au montant
  const r=20.5*f,t=nez(L,y-3.2,r,-1.5,180-7.5);return{h:t[0][0],s:t,b:[x0,y+e]}};
export const E_=()=>{const h=H,x0=67,A1=bras(-h,184,58,x0),A2=bras(-188,164,54,x0),A3=bras(-57,192,57,x0);
  const g1=[cb([4,0],-91,[0,-h],-89)];
  const c=arrondis([{s:g1,r:34},{s:[droite([0,-h],A1.h),...A1.s,droite(A1.s[A1.s.length-1][3],A1.b)],r:9},{s:[droite(A1.b,[x0,-188])],r:9},
    {s:[droite([x0,-188],A2.h),...A2.s,droite(A2.s[A2.s.length-1][3],A2.b)],r:9},{s:[droite(A2.b,[x0,-57])],r:9},{s:[droite([x0,-57],A3.h),...A3.s,droite(A3.s[A3.s.length-1][3],[4,1])],r:34}]);
  return{c:[c],l:190}};
export const T_=()=>{const h=H,r=21.5,t=nez(214,-h-3.5,r,-1.5,180-5),gl=arc([24,-h+26],26,90,267),x=74,y=-h+56,pied=arc([108,-28],29,4,176);
  const c=arrondis([{s:[...gl,droite(gl[gl.length-1][3],t[0][0]),...t,droite(t[t.length-1][3],[x+69,y-3])],r:10},{s:[cb([x+69,y-3],92,pied[0][0],95),...pied,cb(pied[pied.length-1][3],-94,[x,y],-91)],r:10},{s:[droite([x,y],gl[0][0])]}]);
  return{c:[c],l:216}};
