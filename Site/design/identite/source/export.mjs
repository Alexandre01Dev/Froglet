// export.mjs : ecrit des SVG qu'on peut lire et modifier a la main
import * as g from './geo.mjs';
const {dist,sub,cr,tan0}=g;
const R=v=>{const y=Math.round(v*10)/10;return Object.is(y,-0)?'0':String(y)};
// un contour, une ligne par paquet de courbes
export function chemin(contours,dx=0,dy=0,ind='      '){const f=p=>`${R(p[0]+dx)},${R(p[1]+dy)}`,L=[];
  for(const segs of contours){let l='M'+f(segs[0][0]);for(const c of segs){const d=dist(c[0],c[3])||1,plat=Math.abs(cr(sub(c[1],c[0]),sub(c[3],c[0])))/d<.12&&Math.abs(cr(sub(c[2],c[0]),sub(c[3],c[0])))/d<.12;if(dist(c[0],c[3])<.9)continue;
      const m=plat?`L${f(c[3])}`:`C${f(c[1])} ${f(c[2])} ${f(c[3])}`;if(l.length+m.length>104){L.push(l);l=''}l+=(l?' ':'')+m}L.push(l+' Z')}
  return L.length>1?'\n'+L.map(x=>ind+x).join('\n')+'\n'+ind.slice(2):L[0]}
const lignes=(S,dx,dy)=>{const f=p=>`${R(p[0]+dx)},${R(p[1]+dy)}`;let s='',last=null;for(const c of S){if(!last||dist(last,c[0])>.5)s+=(s?' ':'')+'M'+f(c[0]);const d=dist(c[0],c[3])||1,plat=Math.abs(cr(sub(c[1],c[0]),sub(c[3],c[0])))/d<.12&&Math.abs(cr(sub(c[2],c[0]),sub(c[3],c[0])))/d<.12;s+=plat?' L'+f(c[3]):` C${f(c[1])} ${f(c[2])} ${f(c[3])}`;last=c[3]}return s};
// el : {d:[contours],eo} | {rond:[x,y,r]} | {rect:[x,y,w,h,r,(angle)]} | {trait:[segs],w}
export function element(e,{dx=0,dy=0,ind='    ',fixe=null,coul={}}={}){const c=e.c?(fixe?` fill="${coul[e.c]}"`:` class="${e.c}"`):'',id=e.id?` id="${e.id}"`:'',com=e.com?`${ind}<!-- ${e.com} -->\n`:'';
  const sty=e.o?` style="transform-origin: ${R(e.o[0]+dx)}px ${R(e.o[1]+dy)}px"`:'',op=e.cache?' opacity="0"':'';
  if(e.g)return`${com}${ind}<g${id}${sty}${op}>\n${e.g.map(x=>element(x,{dx,dy,ind:ind+'  ',fixe,coul})).join('')}${ind}</g>\n`;
  if(e.ligne)return`${com}${ind}<path${id}${fixe?` fill="none" stroke="${coul[e.t]}" stroke-linecap="round" stroke-linejoin="round"`:` class="trait-${e.t}"`} stroke-width="${R(e.w)}" d="${lignes(e.ligne,dx,dy)}"/>\n`;
  if(e.rond)return`${com}${ind}<circle${id}${c} cx="${R(e.rond[0]+dx)}" cy="${R(e.rond[1]+dy)}" r="${R(e.rond[2])}"/>\n`;
  if(e.rect)return`${com}${ind}<rect${id}${c} x="${R(e.rect[0]+dx)}" y="${R(e.rect[1]+dy)}" width="${R(e.rect[2])}" height="${R(e.rect[3])}" rx="${R(e.rect[4])}"/>\n`;
  return`${com}${ind}<path${id}${c}${sty}${e.eo?' fill-rule="evenodd"':''} d="${chemin(e.d,dx,dy,ind+'  ')}"/>\n`}
export function fichier({titre,note,vb,dx,dy,cls,coul,aide,els,fond,css,anime},fixe=false){const noms=[...new Set((function f(a){return a.flatMap(e=>e.g?f(e.g):e.c?[e.c]:e.t?[e.t]:[])})(els))],traits=[...new Set((function f(a){return a.flatMap(e=>e.g?f(e.g):e.t?[e.t]:[])})(els))],pleins=new Set((function f(a){return a.flatMap(e=>e.g?f(e.g):e.c?[e.c]:[])})(els));
  let s=`<svg xmlns="http://www.w3.org/2000/svg" viewBox="${vb.map(R).join(' ')}"${fixe?'':` class="${cls}${anime?' anime':''}"`} role="img" aria-label="${titre}">\n  <title>${titre}</title>\n`;
  if(note)s+=`  <!-- ${note} -->\n`;
  if(!fixe){s+=`\n  <!-- LES COULEURS. On change un code ici, tout le dessin suit.\n${noms.map(n=>`       ${n.padEnd(12)} ${aide[n]||''}`).join('\n')}\n       (Ne rien écrire entre les accolades en dehors des couleurs : macOS afficherait du noir.) -->\n  <style>\n    :root, .${cls} { ${noms.map(n=>`--${n}: ${coul[n]}`).join('; ')} }\n${noms.filter(n=>pleins.has(n)).map(n=>`    .${n} { fill: var(--${n}) }`).join('\n')}\n${traits.map(n=>`    .trait-${n} { fill: none; stroke: var(--${n}); stroke-linecap: round; stroke-linejoin: round }\n`).join('')}  </style>\n`;
    if(css){const rac=`.${cls}.anime`,k=cls.replace('froglet-','')+'-';s+=`\n  <!-- L'ANIMATION. Elle dort. Pour la lancer : ajouter le mot anime à la classe du dessin (class="${cls} anime"). -->\n  <style>\n${css.replace(/&/g,rac).replace(/~/g,k).trim().split('\n').map(l=>'    '+l).join('\n')}\n    @media (prefers-reduced-motion: reduce) { ${rac} * { animation: none !important } }\n  </style>\n`}}
  s+='\n'+els.map(e=>element(e,{dx,dy,ind:'  ',fixe,coul})).join('\n')+'</svg>\n';return s}
