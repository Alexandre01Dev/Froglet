// froglet.mjs : le F (la grenouille), son oeil, et le L : un ruban, ses boucles, sa fleche.
import * as g from './geo.mjs';
const {add,sub,mul,uni,perp,mix,deg,pt,arc,conge,hobby,largeur,bord,decale,croise,extrait,envers,droite,arrondis,bout,tan0,tan1,dist,cr,dot}=g;
const A=v=>Math.atan2(v[1],v[0])*180/Math.PI, rang=(a,b)=>a.i-b.i||a.t-b.t;

// ================================================================ LE F
// une encoche ronde dans une droite a->b, autour du cercle (o,r)
function encoche(a,b,o,r){const u=uni(sub(b,a)),h=dot(sub(o,a),u),q=add(a,mul(u,h)),e=dist(q,o),k=Math.sqrt(r*r-e*e),p=add(a,mul(u,h-k)),s=add(a,mul(u,h+k));
  const a0=A(sub(p,o)),a1=A(sub(s,o));let w=a1-a0;while(w>0)w-=360;const c=arc(o,r,a0,a0+w),R=arrondis([{s:[droite(a,p)],r:4},{s:c,r:4},{s:[droite(s,b)]},{s:[droite(b,a)]}]);return R.slice(0,-1)}
export const TETE={oeil:62,oeilX:262,oeilY:142,pup:54,pupX:17,pupY:1,lum:8.8,dos:60,cou:15,aisselle:38,pied:27,ventre:158,rcb:0};
// bras : {h:{p,d}, b:{p,d}, bout:[segments de h vers b]}   d = direction de la marche (de l'epaule vers le bout)
export function leF(bras,o={}){const p={...TETE,...o};
  const haut=deg(-1.5),nez={c:[549,134],r:22},pNez=arc(nez.c,nez.r,-91.5,A([58,68])),n1=pNez[pNez.length-1][3],wl=uni([-68,58]);
  const Lp=[206,318],uL=uni([-126,44]);                                            // la levre revient, comme un P
  const Mq=p.epaule||[207,353],wM=uni(p.dirE||[79,20]);
  const cm=conge(Lp,uL,Mq,wM,p.cou);                                               // creux entre tete et bras : vrai arc
  const levre=[[n1,[492,210],add(cm.a,mul(uL,-(dist(cm.a,n1)*.335))),cm.a]];
  const lT=dist(cm.b,bras.h.p),dessus=[[cm.b,add(cm.b,mul(wM,lT*(p.kb||.34))),sub(bras.h.p,mul(bras.h.d,lT*(p.kh||.34))),bras.h.p],...(bras.suiteH||[])];
  const uA=uni(p.dirA||[-66,-14]),Ap=p.dessousP||[196,430],wA=uni([-7,118]),Aq=[p.ventre,455];
  const ca=conge(Ap,uA,Aq,wA,p.aisselle),lB=dist(bras.b.p,ca.a);
  const dessous=[...(bras.suiteB||[]),[bras.b.p,sub(bras.b.p,mul(bras.b.d,lB*(p.kh||.34))),sub(ca.a,mul(uA,lB*(p.kb||.34))),ca.a]];
  const fc=p.piedC||[102,791],a0=99.5,a1=262,pPied=arc(fc,p.pied,a0-90,a1-90),f1=pPied[pPied.length-1][3];
  const l1=dist(ca.b,pPied[0][0]),ventre=[[ca.b,add(ca.b,mul(wA,l1*.36)),sub(pPied[0][0],mul(deg(a0),l1*.34)),pPied[0][0]]];
  const dD=uni([20,-76]),co=conge([112,186],dD,pNez[0][0],haut,p.dos),L0=dist(f1,co.a);
  const dos=[[f1,add(f1,mul(deg(a1),L0*.352)),sub(co.a,mul(dD,L0*.318)),co.a]];
  const dessusTete=p.encoche?encoche(co.b,pNez[0][0],[p.oeilX,p.oeilY],p.oeil+p.encoche):[droite(co.b,pNez[0][0])];
  const avant=[...dos,...co.arc,...dessusTete,...pNez,...levre,...cm.arc,...dessus],apres=[...dessous,...ca.arc,...ventre,...pPied];
  const c=arrondis([{s:avant,r:p.rcb},{s:bras.bout,r:p.rcb},{s:apres}]);
  return{c,zNez:[droite(add(pNez[0][0],mul(haut,-90)),pNez[0][0]),...pNez,...levre],haut,co,pNez}}
export function oeil(o={}){const p={...TETE,...o},k=p.oeil/62,E=[p.oeilX,p.oeilY],s=p.pup*k,P=add(E,[(p.pupX+(p.regard||0))*k,p.pupY*k]);
  return{iris:{c:E,r:p.oeil},pup:{x:P[0]-s/2,y:P[1]-s/2,s,rx:Math.min(s/2,((p.rx||9)+(p.pup/2-(p.rx||9))*(p.rond||0))*k),c:P},lum:{c:add(P,[13*k,-13*k]),r:p.lum*k}}}

// ================================================================ LE RUBAN (la ligne)
// noeuds : [{p,d,w,t}] ; w = largeur du pinceau a ce point
export function ruban(noeuds,{pas=[]}={}){const segs=[],fr=[],ks=[];
  // une spline par troncon entre deux directions donnees ; on garde l'abscisse de chaque noeud
  const axe=hobby(noeuds);noeuds.forEach((n,k)=>{if(n.seg)axe[k]=[n.p,n.seg[0],n.seg[1],noeuds[k+1].p]});const S=g.pas(axe,48),tot=S[S.length-1].s;let i=-1;const ab=noeuds.map((n,k)=>k===0?0:(()=>{let s=0;for(const a of S)if(a.i===k-1)s=a.s;return s/tot})());
  noeuds.forEach((n,k)=>{if(n.w!==undefined)ks.push([ab[k],n.w]);if(n.puis)for(const [q,v] of n.puis)ks.push([ab[k]+(ab[k+1]-ab[k])*q,v])});
  const w=largeur(ks),nd=ab.filter((_,k)=>!noeuds[k].libre).concat(pas).sort((a,b)=>a-b);
  const ext=bord(axe,w,1,{noeuds:nd}),int=bord(axe,w,-1,{noeuds:nd});
  const aE=ext.ab,aI=int.ab,R={axe,ab,w,ext,int,tot};
  R.zone=(B,f0,f1)=>{const b=B==='e'?ext:int,a=B==='e'?aE:aI;return b.map((c,i)=>({c,i})).filter(({i})=>a[i][1]>f0+1e-6&&a[i][0]<f1-1e-6)};
  R.X=(BA,fa,BB,fb)=>{const a=R.zone(BA,...fa),b=R.zone(BB,...fb);return croise(a.map(x=>x.c),b.map(x=>x.c)).map(x=>({i:a[x.i].i,t:x.t,j:b[x.j].i,u:x.u,p:x.p})).sort(rang)};
  R.C=(BA,fa,L)=>{const a=R.zone(BA,...fa);return croise(a.map(x=>x.c),L).map(x=>({i:a[x.i].i,t:x.t,j:x.j,u:x.u,p:x.p})).sort(rang)};
  R.b=(B,a,b)=>extrait(B==='e'?ext:int,a.i,a.t,b.i,b.t);
  R.fin=B=>({i:(B==='e'?ext:int).length-1,t:1});R.deb={i:0,t:0};
  return R}

// un pinceau plus fin ou plus gras ; les `des` premiers noeuds (le bras) ne changent pas
export const epaissir=(N,k=1,des=0)=>k===1?N:N.map((n,i)=>i<des?n:{...n,w:n.w*k,...(n.puis?{puis:n.puis.map(([a,b])=>[a,b*k])}:{})});

// ================================================================ LA FLECHE
// arc de cercle de b a d, de centre e, qui passe du cote m
export const tour=(e,b,d,m)=>{const r=dist(e,b),a0=A(sub(b,e)),am=A(m);let a1=A(sub(d,e));const N=x=>((x%360)+360)%360,s=N(am-a0)<N(a1-a0)?N(a1-a0):N(a1-a0)-360;return arc(e,r,a0,a0+s)};
// la grande pointe (la marque) et la petite, plus trapue (le mot)
export const PTE={rt:12,h:{at:27,ae:46,ab:62,ar:62,k:-196,h:-142,r:16.5},b:{at:31,ae:54,ab:74,ar:66,k:-172,h:126,r:16}};
export const PTEM={rt:17,h:{at:30,ae:46,ab:60,ar:62,k:-184,h:-142,r:23},b:{at:33,ae:52,ab:68,ar:66,k:-164,h:130,r:22}};
export function pointe(P,u,s=1,o=PTE){const p={...PTE,...o},v=perp(u),rad=Math.PI/180;
  const Q=(k,h)=>add(P,add(mul(u,k*s),mul(v,h*s))),D=(a,sg)=>uni(add(mul(u,-Math.cos(a*rad)),mul(v,sg*Math.sin(a*rad)))),N=(a,sg)=>uni(add(mul(u,Math.sin(a*rad)),mul(v,sg*Math.cos(a*rad))));
  const nez=conge(Q(0,0),mul(D(p.h.at,-1),-1),Q(0,0),D(p.b.at,1),p.rt*s);
  const cote=(c,sg)=>{const e=Q(c.k,c.h),a=sg<0?nez.a:nez.b,b=add(e,mul(N(c.ae,sg),c.r*s)),d=sub(e,mul(N(c.ab,sg),c.r*s)),L=dist(a,b);
    return{c,sg,e,a,b,d,att:[[a,add(a,mul(D(c.at,sg),L*.38)),sub(b,mul(D(c.ae,sg),L*.34)),b]],cap:tour(e,b,d,uni(add(D(c.ae,sg),D(c.ab,sg))))}};
  return{P,u,nez,h:cote(p.h,-1),b:cote(p.b,1),D,s}}
export function pieces(F,rB,rH,r=9){const {h,b,D}=F,LB=dist(b.d,rB),LH=dist(h.d,rH);
  return[{s:[[rB,add(rB,mul(D(b.c.ar,1),LB*.34)),add(b.d,mul(D(b.c.ab,1),-LB*.34)),b.d]]},{s:envers(b.cap)},{s:envers(b.att)},{s:envers(F.nez.arc)},{s:h.att},{s:h.cap},
    {s:[[h.d,sub(h.d,mul(D(h.c.ab,-1),LH*.34)),add(rH,mul(D(h.c.ar,-1),LH*.34)),rH]],r}]}

// ================================================================ LE L
// Un seul bloc : la boucle du haut repart de la barre, la boucle du bas la recroise. Les jours ne sont que la ou la grenouille touche le L.
// z : zones en numeros de noeuds. entailles : contours du F a contourner. bande : le bras qui passe DEVANT la barre {dessus,dessous}
export function leL(R,z,o={}){const p={jeu:13,rc:3,rr:8,ru:9,rj:46,ro:7,s:1,avance:118,boucleBas:true,boucleHaut:true,...o};
  const n=x=>{const i=Math.floor(x);return R.ab[i]+(x-i)*((R.ab[i+1]??1)-R.ab[i])},Zn=a=>a.map(n);
  const u=tan1(R.axe[R.axe.length-1]),fin=R.axe[R.axe.length-1][3],F=pointe(add(fin,mul(u,p.avance*p.s)),p.dirF!==undefined?deg(p.dirF):u,p.s,p.pte);
  const fl=pieces(F,R.ext[R.ext.length-1][3],R.int[R.int.length-1][3],p.rr*p.s),at=(x,k)=>k?{i:x.j,t:x.u}:{i:x.i,t:x.t},trous=[];
  const ferme=(s,r)=>{const m=Math.max(1,s.length>>1);return arrondis([{s:s.slice(m),r},{s:s.slice(0,m)}])};
  let dep=R.deb,ret=R.deb,cap=null;
  if(p.boucleHaut){const E=R.X('e',Zn(z.monte),'i',Zn(z.barre))[0],I=R.X('i',Zn(z.monte),'i',Zn(z.barre))[0];dep=at(E,0);ret=at(E,1);trous.push(ferme(R.b('i',at(I,0),at(I,1)),p.ro))}
  else if(p.depart){dep=p.depart.e;ret=p.depart.i;cap=p.depart.s}
  else cap=bout(R.int[0][0],R.ext[0][0],mul(tan0(R.axe[0]),-1),1.1,1);
  let suiteE,suiteI,milieu,tete=null;
  const par=(B,s)=>{const ab=B.ab;for(let i=0;i<ab.length;i++)if(s<=ab[i][1])return{i,t:(s-ab[i][0])/(ab[i][1]-ab[i][0])};return{i:ab.length-1,t:1}},P0=(B,x)=>pt(B[x.i],x.t);
  let finE2=R.fin('e'),finI2=R.fin('i'),flm=fl;
  if(p.separe){const sA=1-p.separe/R.tot,sB=sA-8/R.tot,aE=par(R.ext,sA),aI=par(R.int,sA),bE=par(R.ext,sB),bI=par(R.int,sB);
    tete=arrondis([{s:R.b('e',bE,R.fin('e')),r:p.rr*p.s},...fl,{s:envers(R.b('i',bI,R.fin('i')))},{s:[droite(P0(R.int,bI),P0(R.ext,bE))]}]);
    finE2=aE;finI2=aI;flm=[{s:[droite(P0(R.ext,aE),P0(R.int,aI))]}]}
  const rFin=p.separe?0:p.rr*p.s;
  if(p.boucleBas){const B=Zn(z.barreB),r=Zn(z.retour),UL=R.X('e',B,'i',r)[0],UR=R.X('i',B,'i',r)[0],DR=R.X('i',B,'e',r)[0],DL=R.X('e',B,'e',r)[0];
    trous.push(ferme(R.b('e',at(DL,0),at(DL,1)),p.ro));suiteE=at(UL,0);suiteI=at(UR,0);
    milieu=[{s:envers(R.b('i',at(DR,0),at(UL,1))),r:p.ru},{s:R.b('e',at(DR,1),finE2),r:rFin},...flm,{s:envers(R.b('i',at(UR,1),finI2)),r:p.ru}]}
  else{suiteE=finE2;suiteI=finI2;milieu=flm}
  const gauche=(a,b,rf)=>{let cur=a;const out=[];const T=(p.entailles||[]).map(N=>{const M=decale(N,-p.jeu),x=croise(R.ext,M).sort(rang).filter(q=>q.i+q.t>a.i+a.t&&q.i+q.t<b.i+b.t);if(x.length<2)return null;const c=x[0],d=x[x.length-1];return{a:c,b:d,n:c.j+c.u<d.j+d.u?extrait(M,c.j,c.u,d.j,d.u):envers(extrait(M,d.j,d.u,c.j,c.u))}}).filter(Boolean).sort((x,y)=>rang(x.a,y.a));
    for(const e of T){out.push({s:R.b('e',cur,at(e.a,0)),r:p.rc},{s:e.n,r:p.rc});cur=at(e.b,0)}out.push({s:R.b('e',cur,b),r:rf});return out};
  const seg=(L,a,b)=>a.j+a.u<b.j+b.u?extrait(L,a.j,a.u,b.j,b.u):envers(extrait(L,b.j,b.u,a.j,a.u));
  const finE=p.boucleBas?p.ru:rFin;
  if(!p.bande){const G=[...gauche(dep,suiteE,finE),...milieu,{s:envers(R.b('i',ret,suiteI)),r:p.depart?3:cap?0:p.rj}];if(cap)G.push({s:cap,r:p.depart?3:0});return{pieces:[arrondis(G)],trous,F,R,tete}}
  const Bz=Zn(z.bande),dE=R.C('e',Bz,p.bande.dessus)[0],dI=R.C('i',Bz,p.bande.dessus)[0],bE=R.C('e',Bz,p.bande.dessous).pop(),bI=R.C('i',Bz,p.bande.dessous).pop();
  const P1=[...gauche(dep,at(dE,0),p.rc),{s:seg(p.bande.dessus,dE,dI),r:p.rc},{s:envers(R.b('i',ret,at(dI,0))),r:cap?0:p.rj}];if(cap)P1.push({s:cap});
  const P2=[{s:R.b('e',at(bE,0),suiteE),r:finE},...milieu,{s:envers(R.b('i',at(bI,0),suiteI)),r:p.rc},{s:seg(p.bande.dessous,bI,bE),r:p.rc}];
  return{pieces:[arrondis(P1),arrondis(P2)],trous,F,R,tete}}

// ================================================================ LA BARRE : droite, la courbure nait de zero et s'enroule dans la boucle
// (o,d) : un point et la direction de la barre ; yh : hauteur du sommet de la boucle ; yb : bas de la petite boucle
export function barreDroite(o,d,yh,yb,{h=55,h2=100}={}){const u=deg(d),X=y=>[o[0]+(y-o[1])/u[1]*u[0],y];return{X,haut:[X(yh),X(yh+h)],bas:[X(yb-h2),X(yb)]}}
