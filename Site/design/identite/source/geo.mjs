// geo.mjs : la petite boite a outils de trace.
// Tout est courbe de Bezier cubique : un segment = [p0, p1, p2, p3], un point = [x, y].
// Pas de masque, pas de decoupe : on calcule les vrais contours.

export const add=(a,b)=>[a[0]+b[0],a[1]+b[1]], sub=(a,b)=>[a[0]-b[0],a[1]-b[1]], mul=(a,k)=>[a[0]*k,a[1]*k];
export const dot=(a,b)=>a[0]*b[0]+a[1]*b[1], cr=(a,b)=>a[0]*b[1]-a[1]*b[0], len=a=>Math.hypot(a[0],a[1]);
export const uni=a=>{const l=len(a)||1;return[a[0]/l,a[1]/l]}, perp=a=>[-a[1],a[0]], mix=(a,b,t)=>[a[0]+(b[0]-a[0])*t,a[1]+(b[1]-a[1])*t];
export const deg=d=>[Math.cos(d*Math.PI/180),Math.sin(d*Math.PI/180)], dist=(a,b)=>len(sub(a,b));
export const rot=(p,d,o=[0,0])=>{const [c,s]=deg(d),q=sub(p,o);return[o[0]+q[0]*c-q[1]*s,o[1]+q[0]*s+q[1]*c]};

// --- courbes
export const pt=(c,t)=>{const u=1-t,a=u*u*u,b=3*u*u*t,d=3*u*t*t,e=t*t*t;return[a*c[0][0]+b*c[1][0]+d*c[2][0]+e*c[3][0],a*c[0][1]+b*c[1][1]+d*c[2][1]+e*c[3][1]]};
export const d1=(c,t)=>{const u=1-t,a=3*u*u,b=6*u*t,d=3*t*t;return[a*(c[1][0]-c[0][0])+b*(c[2][0]-c[1][0])+d*(c[3][0]-c[2][0]),a*(c[1][1]-c[0][1])+b*(c[2][1]-c[1][1])+d*(c[3][1]-c[2][1])]};
export const d2=(c,t)=>[0,1].map(i=>6*((1-t)*(c[2][i]-2*c[1][i]+c[0][i])+t*(c[3][i]-2*c[2][i]+c[1][i])));
export const tan0=c=>uni(dist(c[0],c[1])>1e-6?sub(c[1],c[0]):dist(c[0],c[2])>1e-6?sub(c[2],c[0]):sub(c[3],c[0]));
export const tan1=c=>uni(dist(c[3],c[2])>1e-6?sub(c[3],c[2]):dist(c[3],c[1])>1e-6?sub(c[3],c[1]):sub(c[3],c[0]));
export const droite=(a,b)=>[a,mix(a,b,1/3),mix(a,b,2/3),b];
export const envers=s=>s.map(c=>[c[3],c[2],c[1],c[0]]).reverse();
export const coupe=(c,t)=>{const a=mix(c[0],c[1],t),b=mix(c[1],c[2],t),d=mix(c[2],c[3],t),e=mix(a,b,t),f=mix(b,d,t),g=mix(e,f,t);return[[c[0],a,e,g],[g,f,d,c[3]]]};
export const morceau=(c,a,b)=>{const r=a>0?coupe(c,a)[1]:c;return b<1?coupe(r,(b-a)/(1-a))[0]:r};

// --- vrai arc de cercle, en segments de 90 degres au plus
export function arc(o,r,a0,a1){const n=Math.max(1,Math.ceil(Math.abs(a1-a0)/90-1e-9)),s=(a1-a0)/n,k=4/3*Math.tan(s*Math.PI/720)*r,out=[];
  for(let i=0;i<n;i++){const u=deg(a0+i*s),w=deg(a0+(i+1)*s),p=add(o,mul(u,r)),q=add(o,mul(w,r));out.push([p,add(p,mul(perp(u),k)),sub(q,mul(perp(w),k)),q])}return out}

// --- arc tangent a deux droites donnees (point + direction), rayon r : renvoie les deux points de contact et l'arc
export function conge(p,u,q,w,r){ // on arrive en p dans la direction u, on repart en q dans la direction w
  const den=cr(u,w),s=cr(sub(q,p),w)/den,x=add(p,mul(u,s)),turn=Math.atan2(den,dot(u,w)),d=r*Math.tan(Math.abs(turn)/2);
  const a=sub(x,mul(u,d)),b=add(x,mul(w,d)),k=4/3*Math.tan(Math.abs(turn)/4)*r,m=Math.abs(turn)>Math.PI/2+.05;
  if(!m)return{a,b,arc:[[a,add(a,mul(u,k)),sub(b,mul(w,k)),b]]};
  const o=add(a,mul(perp(u),r*Math.sign(turn))),g0=Math.atan2(a[1]-o[1],a[0]-o[0])*180/Math.PI;
  return{a,b,o,arc:arc(o,r,g0,g0+turn*180/Math.PI)}}

// --- spline de Hobby (celle de METAFONT) : passe par les points, courbure douce ; dir facultative a chaque point
export function hobby(pts){ // pts : {p:[x,y], d:angle en degres (facultatif), t:tension (facultatif)}
  const out=[];let i=0;const D=k=>pts[k].d===undefined?null:deg(pts[k].d);
  while(i<pts.length-1){let j=i+1;while(j<pts.length-1&&D(j)===null)j++;out.push(...morceauHobby(pts.slice(i,j+1)));i=j}return out}
function morceauHobby(q){const n=q.length-1,z=q.map(a=>a.p),ang=v=>Math.atan2(v[1],v[0]),nor=a=>{while(a>Math.PI)a-=2*Math.PI;while(a<=-Math.PI)a+=2*Math.PI;return a};
  const L=[],A=[];for(let k=0;k<n;k++){L.push(dist(z[k],z[k+1]));A.push(ang(sub(z[k+1],z[k])))}
  const psi=Array(n+1).fill(0);for(let k=1;k<n;k++)psi[k]=nor(A[k]-A[k-1]);
  const M=Array.from({length:n+1},()=>Array(n+2).fill(0));
  if(q[0].d!==undefined){M[0][0]=1;M[0][n+1]=nor(ang(deg(q[0].d))-A[0])}else{M[0][0]=1;M[0][1]=1;M[0][n+1]=-psi[1]}
  for(let k=1;k<n;k++){M[k][k-1]=1/L[k-1];M[k][k]=2/L[k-1]+2/L[k];M[k][k+1]=1/L[k];M[k][n+1]=-2*psi[k]/L[k-1]-psi[k+1]/L[k]}
  if(q[n].d!==undefined){M[n][n]=1;M[n][n+1]=nor(ang(deg(q[n].d))-A[n-1])}else{M[n][n]=1;M[n][n-1]=1;M[n][n+1]=0}
  for(let c=0;c<=n;c++){let p=c;for(let r=c;r<=n;r++)if(Math.abs(M[r][c])>Math.abs(M[p][c]))p=r;[M[c],M[p]]=[M[p],M[c]];
    for(let r=0;r<=n;r++)if(r!==c){const f=M[r][c]/M[c][c];for(let h=c;h<=n+1;h++)M[r][h]-=f*M[c][h]}}
  const th=M.map((r,k)=>r[n+1]/r[k]),out=[],s=Math.sin,co=Math.cos,s5=Math.sqrt(5);
  const rho=(a,b)=>(2+Math.SQRT2*(s(a)-s(b)/16)*(s(b)-s(a)/16)*(co(a)-co(b)))/(1+(s5-1)/2*co(a)+(3-s5)/2*co(b));
  for(let k=0;k<n;k++){const a=th[k],b=-psi[k+1]-th[k+1],l=L[k],t0=q[k].t||1,t1=q[k].t||1;
    out.push([z[k],add(z[k],mul([co(A[k]+a),s(A[k]+a)],l*rho(a,b)/3/t0)),sub(z[k+1],mul([co(A[k]-b),s(A[k]-b)],l*rho(b,a)/3/t1)),z[k+1]])}
  return out}

// --- ajuste une cubique sur des points, tangentes imposees aux deux bouts (Schneider)
export function ajuste(Q,T0,T1){const n=Q.length-1,[x0,y0]=Q[0],[x3,y3]=Q[n],[ax,ay]=T0,[bx,by]=T1,u=new Float64Array(n+1);for(let i=1;i<=n;i++)u[i]=u[i-1]+Math.hypot(Q[i][0]-Q[i-1][0],Q[i][1]-Q[i-1][1]);const L=u[n]||1;for(let i=0;i<=n;i++)u[i]/=L;
  const tt=ax*bx+ay*by;let c,err,avant=1e9;
  for(let it=0;it<14;it++){let c00=0,c01=0,c11=0,r0=0,r1=0;
    for(let i=0;i<=n;i++){const t=u[i],w=1-t,b0=w*w*w,b1=3*t*w*w,b2=3*t*t*w,b3=t*t*t,rx=Q[i][0]-(x0*(b0+b1)+x3*(b2+b3)),ry=Q[i][1]-(y0*(b0+b1)+y3*(b2+b3));
      c00+=b1*b1;c01-=b1*b2*tt;c11+=b2*b2;r0+=b1*(ax*rx+ay*ry);r1-=b2*(bx*rx+by*ry)}
    const de=c00*c11-c01*c01;let a=(r0*c11-r1*c01)/de,b=(c00*r1-c01*r0)/de;if(!(a>L*.02))a=L/3;if(!(b>L*.02))b=L/3;
    const x1=x0+ax*a,y1=y0+ay*a,x2=x3-bx*b,y2=y3-by*b;c=[[x0,y0],[x1,y1],[x2,y2],[x3,y3]];err=0;let bouge=0;
    for(let i=1;i<n;i++){const t=u[i],w=1-t,b0=w*w*w,b1=3*t*w*w,b2=3*t*t*w,b3=t*t*t,ex=b0*x0+b1*x1+b2*x2+b3*x3-Q[i][0],ey=b0*y0+b1*y1+b2*y2+b3*y3-Q[i][1],
        gx=3*(w*w*(x1-x0)+2*w*t*(x2-x1)+t*t*(x3-x2)),gy=3*(w*w*(y1-y0)+2*w*t*(y2-y1)+t*t*(y3-y2)),hx=6*(w*(x2-2*x1+x0)+t*(x3-2*x2+x1)),hy=6*(w*(y2-2*y1+y0)+t*(y3-2*y2+y1)),e=Math.hypot(ex,ey),f=gx*gx+gy*gy+ex*hx+ey*hy;
      if(e>err)err=e;if(Math.abs(f)>1e-9){const v=Math.min(1,Math.max(0,t-(ex*gx+ey*gy)/f));bouge=Math.max(bouge,Math.abs(v-t));u[i]=v}}
    if(bouge<2e-4||Math.abs(avant-err)<1e-4)break;avant=err}
  return{c,err}}

// --- echantillonne une suite de segments : point, tangente, abscisse
export function pas(segs,n=48){const o=[];let s=0,last=null;segs.forEach((c,i)=>{for(let k=i?1:0;k<=n;k++){const p=pt(c,k/n);if(last)s+=dist(p,last);last=p;o.push({p,t:k===0?tan0(c):k===n?tan1(c):uni(d1(c,k/n)),s,i,u:k/n})}});return o}

// --- largeur douce le long du trait : cles [abscisse 0..1, largeur], interpolation monotone (pas de vague)
export function largeur(cles){const n=cles.length,x=cles.map(k=>k[0]),y=cles.map(k=>k[1]),h=[],d=[],m=[];for(let i=0;i<n-1;i++){h.push(x[i+1]-x[i]);d.push((y[i+1]-y[i])/h[i])}
  m[0]=d[0];m[n-1]=d[n-2];for(let i=1;i<n-1;i++)m[i]=d[i-1]*d[i]<=0?0:3*(h[i-1]+h[i])/((2*h[i]+h[i-1])/d[i-1]+(h[i]+2*h[i-1])/d[i]);
  return s=>{let i=0;while(i<n-2&&s>x[i+1])i++;const t=Math.min(1,Math.max(0,(s-x[i])/h[i])),t2=t*t,t3=t2*t;return y[i]*(2*t3-3*t2+1)+h[i]*m[i]*(t3-2*t2+t)+y[i+1]*(-2*t3+3*t2)+h[i]*m[i+1]*(t3-t2)}}

// --- bord d'un trait : decalage de la ligne centrale, refait avec le moins de cubiques possible
export function bord(axe,larg,cote,{noeuds=null,tol=.7,n=72}={}){const S=pas(axe,n),tot=S[S.length-1].s,Q=S.map(a=>add(a.p,mul(perp(a.t),cote*larg(a.s/tot)/2)));
  const T=Q.map((_,i)=>uni(sub(Q[Math.min(Q.length-1,i+1)],Q[Math.max(0,i-1)])));
  T[0]=uni(sub(mul(sub(Q[1],Q[0]),4),sub(Q[2],Q[0])));const z=Q.length-1;T[z]=uni(sub(mul(sub(Q[z],Q[z-1]),4),sub(Q[z],Q[z-2])));
  const br=noeuds?noeuds.map(f=>{let b=0;S.forEach((a,i)=>{if(Math.abs(a.s/tot-f)<Math.abs(S[b].s/tot-f))b=i});return b}):S.map((a,i)=>a.u===1||i===0?i:-1).filter(i=>i>=0),out=[];
  const fit=(a,b)=>{const {c,err}=ajuste(Q.slice(a,b+1),T[a],T[b]);if(err>tol&&b-a>12){const m=(a+b)>>1;fit(a,m);fit(m,b)}else{out.push(c);ab.push([S[a].s/tot,S[b].s/tot])}},ab=[];
  for(let i=0;i<br.length-1;i++)fit(br[i],br[i+1]);out.ab=ab;return out}

// --- decale un contour (liste de segments lisses) d'une distance d, du cote gauche de la marche si d<0
export function decale(segs,d,o={}){return bord(segs,()=>2*Math.abs(d),Math.sign(d),{tol:.25,...o})}

// --- croisements de deux suites de segments : {i,t,j,u,p}
const boite=c=>[Math.min(c[0][0],c[1][0],c[2][0],c[3][0]),Math.min(c[0][1],c[1][1],c[2][1],c[3][1]),Math.max(c[0][0],c[1][0],c[2][0],c[3][0]),Math.max(c[0][1],c[1][1],c[2][1],c[3][1])];
export function croise(A,B,n=40){const f=X=>X.map(c=>{const o=[];for(let k=0;k<=n;k++)o.push(pt(c,k/n));return o}),a=f(A),b=f(B),ba=A.map(boite),bb=B.map(boite),out=[];
  for(let i=0;i<A.length;i++)for(let k=0;k<n;k++){const p=a[i][k],p2=a[i][k+1],x0=Math.min(p[0],p2[0]),x1=Math.max(p[0],p2[0]),y0=Math.min(p[1],p2[1]),y1=Math.max(p[1],p2[1]);
    for(let j=0;j<B.length;j++){const q4=bb[j];if(x1<q4[0]||x0>q4[2]||y1<q4[1]||y0>q4[3])continue;for(let m=0;m<n;m++){const r=[p2[0]-p[0],p2[1]-p[1]],q=b[j][m],q2=b[j][m+1],s=[q2[0]-q[0],q2[1]-q[1]],de=r[0]*s[1]-r[1]*s[0];if(Math.abs(de)<1e-9)continue;
      const dx=q[0]-p[0],dy=q[1]-p[1],t=(dx*s[1]-dy*s[0])/de,u=(dx*r[1]-dy*r[0])/de;
      if(t>=0&&t<1&&u>=0&&u<1){let ta=(k+t)/n,tb=(m+u)/n;const ca=A[i],cb=B[j];
        for(let it=0;it<8;it++){const e=sub(pt(ca,ta),pt(cb,tb)),g=d1(ca,ta),h=d1(cb,tb),D=cr(g,h);if(Math.abs(D)<1e-9)break;ta-=cr(e,h)/D;tb-=cr(e,g)/D}
        out.push({i,t:ta,j,u:tb,p:pt(ca,ta)})}}}}return out}
// partie d'une suite de segments entre (i,t) et (j,u)
export function extrait(S,i,t,j,u){if(i===j)return[morceau(S[i],t,u)];const o=[];if(t<1-1e-6)o.push(morceau(S[i],t,1));for(let k=i+1;k<j;k++)o.push(S[k]);if(u>1e-6)o.push(morceau(S[j],0,u));return o}

// --- arrondit l'angle entre deux courbes : vrai cercle de rayon r, tangent aux deux (son centre est a r de chacune)
export function coin(SA,SB,r){ // SA finit ou SB commence ; renvoie [SA raccourci, arc, SB raccourci]
  const u=tan1(SA[SA.length-1]),w=tan0(SB[0]),turn=Math.atan2(cr(u,w),dot(u,w));if(Math.abs(turn)<.03||!r)return[SA,[],SB];
  const sg=Math.sign(turn),N=36,nb=3,A=[],B=[];
  const lieu=(c,t)=>{const q=pt(c,t),v=t<=0?tan0(c):t>=1?tan1(c):uni(d1(c,t));return add(q,mul(perp(v),sg*r))};
  for(let i=Math.max(0,SA.length-nb);i<SA.length;i++)for(let k=0;k<=N;k++)A.push({i,t:k/N,p:lieu(SA[i],k/N)});
  for(let j=0;j<Math.min(nb,SB.length);j++)for(let k=0;k<=N;k++)B.push({j,t:k/N,p:lieu(SB[j],k/N)});
  let best=null;for(let x=A.length-2;x>=0;x--){if(A[x].i!==A[x+1].i)continue;for(let y=0;y<B.length-1;y++){if(B[y].j!==B[y+1].j)continue;
      const p=A[x].p,m=sub(A[x+1].p,p),q=B[y].p,n=sub(B[y+1].p,q),de=cr(m,n);if(Math.abs(de)<1e-9)continue;const a=cr(sub(q,p),n)/de,c=cr(sub(q,p),m)/de;
      if(a>=0&&a<=1&&c>=0&&c<=1){best={i:A[x].i,t:A[x].t+a/N,j:B[y].j,u:B[y].t+c/N};break}}if(best)break}
  if(!best)return r>1?coin(SA,SB,r*.8):[SA,[],SB];
  let {i,t,j,u:v}=best;const h=1e-4;for(let k=0;k<6;k++){const e=sub(lieu(SA[i],t),lieu(SB[j],v)),da=mul(sub(lieu(SA[i],Math.min(1,t+h)),lieu(SA[i],Math.max(0,t-h))),1/(2*h)),db=mul(sub(lieu(SB[j],Math.min(1,v+h)),lieu(SB[j],Math.max(0,v-h))),1/(2*h)),D=cr(da,db);if(Math.abs(D)<1e-9)break;const nt=t-cr(e,db)/D,nv=v-cr(e,da)/D;if(!(nt>=0&&nt<=1&&nv>=0&&nv<=1))break;t=nt;v=nv}
  const o=lieu(SA[i],t),A2=[...SA.slice(0,i),morceau(SA[i],0,Math.max(1e-4,t))],B2=[morceau(SB[j],Math.min(1-1e-4,v),1),...SB.slice(j+1)],p=A2[A2.length-1][3],q=B2[0][0];
  const g0=Math.atan2(p[1]-o[1],p[0]-o[0])*180/Math.PI;let g1=Math.atan2(q[1]-o[1],q[0]-o[0])*180/Math.PI;if(sg>0)while(g1<g0)g1+=360;else while(g1>g0)g1-=360;
  const c=arc(o,r,g0,g1);c[0][0]=p;c[c.length-1][3]=q;return[A2,c,B2]}
// ferme un contour dont chaque sommet a un rayon : pieces=[{s:[segments], r:rayon du coin a la FIN de la piece}]
export function arrondis(pieces){const n=pieces.length,P=pieces.map(p=>p.s.slice()),J=Array.from({length:n},()=>[]);
  for(let i=0;i<n;i++){const r=pieces[i].r;if(!r)continue;const j=(i+1)%n;if(j===i)continue;const [A,c,B]=coin(P[i],P[j],r);P[i]=A;P[j]=B;J[i]=c}
  return P.flatMap((p,i)=>[...p,...J[i]])}

// --- bout de trait arrondi entre deux points, dans la direction u ; plein>1 : bout plus plat
export function bout(a,b,u,plein=1,saillie=1){const r=dist(a,b)/2,m=add(mix(a,b,.5),mul(u,r*saillie)),s=uni(sub(b,a)),k=.5523*plein;
  return[[a,add(a,mul(u,r*saillie*k)),sub(m,mul(s,r*k)),m],[m,add(m,mul(s,r*k)),add(b,mul(u,r*saillie*k)),b]]}

// --- ecriture
const R=(x,n)=>{const f=10**n,y=Math.round(x*f)/f;return Object.is(y,-0)?0:y};
export function ecrit(segs,{n=1,ferme=true,dx=0,dy=0}={}){const f=p=>`${R(p[0]+dx,n)},${R(p[1]+dy,n)}`;let s='',last=null;
  for(const c of segs){if(!last||dist(last,c[0])>.35)s+=(s?(ferme?' Z ':' '):'')+'M'+f(c[0]);const u=tan0(c),plat=Math.abs(cr(sub(c[1],c[0]),sub(c[3],c[0])))/(dist(c[0],c[3])||1)<.03&&Math.abs(cr(sub(c[2],c[0]),sub(c[3],c[0])))/(dist(c[0],c[3])||1)<.03;
    s+=plat?' L'+f(c[3]):` C${f(c[1])} ${f(c[2])} ${f(c[3])}`;last=c[3]}return s+(ferme?' Z':'')}
export const cadre=segs=>{let a=[1e9,1e9],b=[-1e9,-1e9];for(const c of segs)for(let k=0;k<=24;k++){const p=pt(c,k/24);a=[Math.min(a[0],p[0]),Math.min(a[1],p[1])];b=[Math.max(b[0],p[0]),Math.max(b[1],p[1])]}return[...a,...b]};
