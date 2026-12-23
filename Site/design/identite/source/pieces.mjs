// pieces.mjs : formes simples, la tasse, le petit F de 16 px
import * as g from './geo.mjs';
const {ecrit,arc,deg,add,mul,sub,perp,droite,arrondis,rot,dist,hobby,bord,largeur,bout,tan1,tan0,envers}=g;
export const place=(c,{x=0,y=0,s=1,a=0,o=[0,0]}={})=>c.map(t=>t.map(p=>{const q=rot([(p[0]-o[0])*s,(p[1]-o[1])*s],a);return[q[0]+x,q[1]+y]}));
export const rond=(x,y,r)=>arc([x,y],r,0,360);
export const ellipse=(x,y,a,b)=>arc([0,0],1,0,360).map(t=>t.map(p=>[x+p[0]*a,y+p[1]*b]));
export const rect=(x,y,w,h,r)=>arrondis([{s:[droite([x,y],[x+w,y])],r},{s:[droite([x+w,y],[x+w,y+h])],r},{s:[droite([x+w,y+h],[x,y+h])],r},{s:[droite([x,y+h],[x,y])],r}]);
// un trait de pinceau ferme : noeuds [{p,d,w}]
export function trait(N,plein=1){const axe=hobby(N),S=g.pas(axe,40),tot=S[S.length-1].s,ab=N.map((n,k)=>k===0?0:(()=>{let s=0;for(const a of S)if(a.i===k-1)s=a.s;return s/tot})()),ks=[];N.forEach((n,k)=>{if(n.w)ks.push([ab[k],n.w])});
  const w=largeur(ks),e=bord(axe,w,1,{noeuds:ab}),i=bord(axe,w,-1,{noeuds:ab});return[...e,...bout(e[e.length-1][3],i[i.length-1][3],tan1(axe[axe.length-1]),plein,1),...envers(i),...bout(i[0][0],e[0][0],mul(tan0(axe[0]),-1),plein,1)]}
export const COULT={mug:'#FF6F61',ombre:'#E2574A',choco:'#6B3F2A',vap:'#A9D3C9',mousse:'#FFF8EA'};
// la tasse, centree sur (0,0) = milieu du corps ; l'anse est a gauche
export function tasse(P={},vapeur=true,C=COULT){const pl=c=>place(c,P);
  const corps=arrondis([{s:[droite([-52,-46],[52,-46])],r:0},{s:[droite([52,-46],[50,50])],r:34},{s:[droite([50,50],[-50,50])],r:34},{s:[droite([-50,50],[-52,-46])],r:0}]);
  const anse=[rond(-60,-2,31),rond(-60,-2,16.5)];
  const out=[{n:'anse',d:anse.map(pl),f:C.mug,eo:1},{n:'corps',d:[pl(corps)],f:C.mug},{n:'bord',d:[pl(ellipse(0,-46,52,13))],f:C.ombre},{n:'chocolat',d:[pl(ellipse(0,-45,43,8.5))],f:C.choco},
    {n:'guimauves',d:[pl(place(rect(-11,-8.5,22,17,5.5),{x:-10,y:-51,a:-10})),pl(place(rect(-9.5,-7,19,14,5),{x:13,y:-49,a:11}))],f:C.mousse}];
  if(vapeur)out.push({n:'vapeur',d:[pl(trait([{p:[-17,-80],d:-115,w:8.5},{p:[-19,-106],d:-68,w:9.5},{p:[-20,-134],d:-112,w:7}])),pl(trait([{p:[17,-78],d:-115,w:8.5},{p:[16,-108],d:-68,w:9.5},{p:[14,-140],d:-112,w:7}]))],f:C.vap});
  return out}

// ================================================================ LE PETIT F : redessine pour 48, 32, 24 et 16 px. Plus trapu, oeil plus gros, bras plus epais, sans reflet.
// grille de 16 : 1 unite = 1 pixel. Les bords droits tombent sur la grille.
export function petitF({rond=0}={}){
  // corps : jambe 3 px, barre du haut, bras 2.6 px ; dessine a la main sur la grille
  const c=arrondis([
    {s:[droite([2,15.4],[2,3])],r:2.1},{s:[droite([2,3],[14.6,3])],r:1.05},{s:[[[14.6,3],[12.4,5.6],[9,7.4],[5.2,8.6]]],r:.75},
    {s:[droite([5.2,8.6],[10.6,9.7])],r:1.15},{s:[droite([10.6,9.7],[10.4,12])],r:1.15},{s:[droite([10.4,12],[5.2,11.6])],r:1.1},{s:[droite([5.2,11.6],[5,15.4])],r:1.45},{s:[droite([5,15.4],[2,15.4])],r:1.45}]);
  return{c,iris:[6.25,3.5,2.6],pup:[6,2.5,2,.3+.69*rond]}}
