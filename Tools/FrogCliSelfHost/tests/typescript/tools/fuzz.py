"""fuzz.py <seed> <count> <file.ts>: random programs of numbers, texts, booleans, arrays and values that may be undefined, in one file.
A function of the program is one test; its text says every value and the order in which the calls were made."""
import random,sys
seed,count,out=int(sys.argv[1]),int(sys.argv[2]),sys.argv[3]
R=random.Random(seed)
HEAD='''let trace = "";
function n(k: number, tag: string): number { trace += tag; return k; }
function s(k: string, tag: string): string { trace += tag; return k; }
function b(k: boolean, tag: string): boolean { trace += tag; return k; }
function mn(k: number, tag: string): number | undefined { trace += tag; return k > 2 ? undefined : k; }
function ms(k: string, tag: string): string | undefined { trace += tag; return k.length > 2 ? undefined : k; }
interface P { x: number; y?: number; t: string; u?: string; in?: P }
class C { v = 1; w?: number; t: string; next?: C; list: number[] = []; constructor(t: string, w?: number) { this.t = t; if (w !== undefined) this.w = w; }
  up(by: number = 1): number { this.v += by; trace += "u"; return this.v; } me(): C { trace += "m"; return this; } maybe(on: boolean): C | undefined { trace += "?"; return on ? this : undefined; } }
'''
NUMS=['0','1','2','3','7','10','0.5','2.5','100','-1','-0.5','1e21','NaN','Infinity']
STRS=['""','"a"','"b"','"ab"','"abc"','"10"','" x "','"é"']
class G:
    def __init__(g,top=''): g.top=top; g.vars={'N':[],'S':[],'B':[],'NU':[],'SU':[],'NA':[],'SA':[],'P':[],'C':[]}; g.lets=[]; g.k=0; g.depth=0; g.loop=0; g.tag=0
    def t(g): g.tag+=1; return '"%s"'%'abcdefghijklmnopqrstuvwxyz'[g.tag%26]
    def pick(g,k): return R.choice(g.vars[k]) if g.vars[k] else None
    def N(g,d):
        if d<=0 or R.random()<.2:
            v=g.pick('N')
            return v if v and R.random()<.7 else '('+R.choice(NUMS)+')' if R.random()<.5 else R.choice(NUMS[:9])
        c=R.randrange(24)
        if c<6: return '(%s %s %s)'%(g.N(d-1),R.choice(['+','-','*','/','%','+','-']),g.N(d-1))
        if c==6: return '((%s) ** %s)'%(g.N(d-1),R.choice(['2','0.5','0','-1']))
        if c==7: return 'n(%s, %s)'%(g.N(d-1),g.t())
        if c==8: return '(%s ? %s : %s)'%(g.T(d-1),g.N(d-1),g.N(d-1))
        if c==9: return '(%s ?? %s)'%(g.NU(d-1),g.N(d-1))
        if c==10: return '(%s || %s)'%(R.choice([g.N,g.NU])(d-1),g.N(d-1))
        if c==11: return '(%s && %s)'%(g.N(d-1),g.N(d-1))
        if c==12: return 'Math.%s(%s)'%(R.choice(['floor','ceil','round','abs','trunc','sqrt']),g.N(d-1))
        if c==13: return 'Math.%s(%s, %s)'%(R.choice(['min','max']),g.N(d-1),g.N(d-1))
        if c==14: return '(-%s)'%g.N(d-1).lstrip('-') if R.random()<.7 else '(+%s)'%g.N(d-1)
        if c==15: return '%s.length'%g.S(1)
        if c==16 and g.pick('NA'): return '%s.%s'%(g.pick('NA'),R.choice(['length','indexOf(%s)'%g.N(1),'reduce((p, q) => p + q, %s)'%g.N(1),'filter((q) => q > %s).length'%g.N(1),'map((q, i) => q * i).length']))
        if c==17 and g.lets:
            v=R.choice(g.lets); return R.choice(['(@++)','(--@)','(@ += '+g.N(d-1)+')','(@ = '+g.N(d-1)+')','(@ -= '+g.N(d-1)+')']).replace('@',v)
        if c==18 and g.pick('P'): return '%s.x'%g.pick('P')
        if c==19 and g.pick('C'): return R.choice(['%s.v','%s.up()','%s.up(2)','%s.me().v','%s.me().up()','%s.list.push(3)','(%s.v++)','(%s.v *= 2)','(%s.me().v += 1)'])%g.pick('C')
        if c==20: return '%s.indexOf(%s)'%(g.S(1),g.S(1))
        if c==21 and g.pick('N'): v=g.pick('N'); return '((%s) => %s + q)(%s)'%('q: number',v,g.N(d-1)) if R.random()<.0 else v
        return g.N(d-1)
    def NU(g,d):
        c=R.randrange(9); p,cc,na=g.pick('P'),g.pick('C'),g.pick('NA')
        if c==0 or d<=0: return g.pick('NU') or 'mn(%s, %s)'%(R.choice(NUMS[:6]),g.t())
        if c==1 and p: return R.choice(['%s.y','%s.in?.x','%s.in?.y','%s.in?.in?.x'])%p
        if c==2 and cc: return R.choice(['%s.w','%s.next?.v','%s.next?.up()','%s.maybe('+g.B(1)+')?.v','%s.maybe('+g.B(1)+')?.me().up()','%s.next?.me().w','%s.maybe('+g.B(1)+')?.w'])%cc
        if c==3 and na: return '%s[%s]'%(na,R.choice(['0','1','5','%s.length'%na]))
        if c==4: return '(%s ? %s : undefined)'%(g.T(d-1),g.N(d-1))
        if c==5: return '(%s ?? %s)'%(g.NU(d-1),g.NU(d-1))
        if c==6 and na: return '%s.map((q) => q > 1 ? q : undefined)[%s]'%(na,R.choice(['0','1','7']))
        return 'mn(%s, %s)'%(g.N(d-1),g.t())
    def S(g,d):
        if d<=0 or R.random()<.2:
            v=g.pick('S'); return v if v and R.random()<.7 else R.choice(STRS)
        c=R.randrange(15)
        if c<3: return '(%s + %s)'%(g.S(d-1),R.choice([g.S,g.N,g.B,g.NU,g.SU])(d-1))
        if c==3: return '(%s + %s)'%(R.choice([g.N,g.B])(d-1),g.S(d-1))
        if c<6: return '`%s${%s}%s${%s}`'%(R.choice(['','a','<']),R.choice([g.S,g.N,g.B,g.NU,g.SU])(d-1),R.choice(['','-']),R.choice([g.S,g.N,g.NU,g.SU])(d-1))
        if c==6: return 's(%s, %s)'%(g.S(d-1),g.t())
        if c==7: return '(%s ? %s : %s)'%(g.T(d-1),g.S(d-1),g.S(d-1))
        if c==8: return '(%s %s %s)'%(g.SU(d-1),R.choice(['??','||']),g.S(d-1))
        if c==9: return '(%s || %s)'%(g.S(d-1),g.S(d-1))
        if c==10: return '`${%s}`'%R.choice([g.N,g.B,g.NU])(d-1)
        if c==11: return '%s.%s'%(g.S(1),R.choice(['toUpperCase()','trim()','toLowerCase()','padStart(4, "*")','repeat(2)','padEnd(3)']))
        if c==12 and g.pick('NA'): return '%s.join(%s)'%(g.pick('NA'),R.choice(['','"-"']))
        if c==13 and g.pick('C'): return g.pick('C')+'.t'
        return g.S(d-1)
    def SU(g,d):
        c=R.randrange(6); p,cc=g.pick('P'),g.pick('C')
        if c==0 or d<=0: return g.pick('SU') or 'ms(%s, %s)'%(R.choice(STRS),g.t())
        if c==1 and p: return R.choice(['%s.u','%s.in?.t','%s.in?.u','%s.u?.toUpperCase()'])%p
        if c==2 and cc: return R.choice(['%s.next?.t','%s.next?.t.toUpperCase()','%s.maybe('+g.B(1)+')?.t'])%cc
        if c==3: return '(%s ? %s : undefined)'%(g.T(d-1),g.S(d-1))
        return 'ms(%s, %s)'%(g.S(d-1),g.t())
    def B(g,d):
        if d<=0: return g.pick('B') or R.choice(['true','false'])
        c=R.randrange(14)
        if c<3: return '(%s %s %s)'%(g.N(d-1),R.choice(['<','>','<=','>=']),g.N(d-1))
        if c<5: return '(%s %s %s)'%(g.N(d-1),R.choice(['===','!==']),R.choice([g.N,g.NU])(d-1))
        if c==5: return '(%s %s %s)'%(g.S(d-1),R.choice(['===','!==','<','>']),g.S(d-1))
        if c==6: return '(%s %s undefined)'%(R.choice([g.NU,g.SU])(d-1),R.choice(['===','!==','==','!=']))
        if c==7: return '!%s'%g.T(d-1)
        if c==8: return '(%s && %s)'%(g.B(d-1),g.B(d-1))
        if c==9: return '(%s || %s)'%(g.B(d-1),g.B(d-1))
        if c==10: return 'b(%s, %s)'%(g.B(d-1),g.t())
        if c==11: return '(%s === %s)'%(g.SU(d-1),g.S(d-1))
        if c==12 and g.pick('NA'): return '%s.%s'%(g.pick('NA'),R.choice(['includes(%s)'%g.N(1),'map((q) => q * 2).includes(%s)'%g.N(1)]))
        return g.pick('B') or 'b(true, "z")'
    def T(g,d):
        "a test"
        c=R.randrange(8)
        if c<4: return g.B(d)
        if c==4: return '(%s)'%g.N(d-1)
        if c==5: return '(%s)'%g.S(d-1)
        if c==6: return '(%s)'%g.NU(d-1)
        return '(%s %s %s)'%(R.choice([g.N,g.S,g.NU,g.SU])(d-1),R.choice(['&&','||']),R.choice([g.B,g.N])(d-1))
    def name(g): g.k+=1; return 'v%d%s'%(g.k,g.top)
    def decl(g,ind):
        k=R.choice(['N','N','N','S','S','B','NU','SU','NA','P','C']); v=g.name(); T={'N':'number','S':'string','B':'boolean','NU':'number | undefined','SU':'string | undefined'}
        if k in T:
            word='let' if k=='N' and R.random()<.7 else 'const'
            e=getattr(g,k)(3); line='%s%s %s%s = %s;'%(ind,word,v,': '+T[k] if R.random()<.5 or k in('NU','SU') or word=='let' else '',e)
            g.vars[k].append(v)
            if word=='let': g.lets.append(v)
            return [line]
        if k=='NA': line='%sconst %s: number[] = [%s];'%(ind,v,', '.join(g.N(2) for _ in range(R.randrange(4))))
        elif k=='P': line='%sconst %s: P = { %s };'%(ind,v,g.obj(1))
        else: line='%sconst %s = new C(%s%s);%s'%(ind,v,g.S(2),', '+g.NU(2) if R.random()<.5 else '',' %s.next = new C(%s);'%(v,g.S(1)) if R.random()<.5 else '')
        g.vars[k].append(v); return [line]
    def obj(g,d):
        s='x: %s, t: %s'%(g.N(2),g.S(2))
        if R.random()<.5: s+=', y: %s'%g.N(2)
        if R.random()<.5: s+=', u: %s'%g.S(2)
        if d and R.random()<.5: s+=', in: { %s }'%g.obj(d-1)
        return s
    def block(g,ind,m,fn=False):
        saved={k:list(v) for k,v in g.vars.items()}; lets=list(g.lets); out=[]
        for _ in range(m): out+=g.stmt(ind)
        g.vars=saved; g.lets=lets; return out
    def stmt(g,ind):
        c=R.randrange(34); g.depth+=1; i2=ind+'  '
        try:
            deep=g.depth>3
            if c<5: return g.decl(ind)
            if c<8:
                p=[]
                if g.lets: v=R.choice(g.lets); p+=['%s %s %s;'%(v,R.choice(['=','+=','-=','*=','/=','%=']),g.N(3)),v+R.choice(['++;','--;'])]
                if g.pick('NA'): v=g.pick('NA'); p+=['%s.push(%s);'%(v,g.N(2)),'%s[0] %s %s;'%(v,R.choice(['=']),g.N(2)),'%s.length = 0;'%v]
                if g.pick('P'): v=g.pick('P'); p+=['%s.x %s %s;'%(v,R.choice(['=','+=','*=']),g.N(2)),'%s.y = %s;'%(v,g.N(2)),'%s.y ??= %s;'%(v,g.N(2)),'%s.t += %s;'%(v,R.choice([g.S,g.N])(2)),'%s.u = undefined;'%v]
                if g.pick('C'): v=g.pick('C'); p+=['%s.v %s %s;'%(v,R.choice(['=','+=','-=']),g.N(2)),'%s.me().v %s %s;'%(v,R.choice(['+=','-=']),g.N(2)),'%s.next?.up(%s);'%(v,g.N(1)),'%s.list.push(%s);'%(v,g.N(2)),'%s.w = %s;'%(v,g.N(2))]
                return [ind+R.choice(p)] if p else g.decl(ind)
            if deep: return [ind+'trace += %s;'%g.S(2)]
            if c<11:
                r=[ind+'if (%s) {'%g.T(3)]+g.block(i2,R.randrange(1,3))
                if R.random()<.5: r+=[ind+'} else {']+g.block(i2,R.randrange(1,3))
                return r+[ind+'}']
            if c==11:
                v=g.name(); g.loop+=1; g.vars['N'].append(v); r=[ind+'for (let %s = 0; %s < %d; %s++) {'%(v,v,R.randrange(1,4),v)]+g.block(i2,R.randrange(1,3))+g.leave(i2)+[ind+'}']; g.vars['N'].remove(v); g.loop-=1; return r
            if c==12:
                v=g.name(); a=g.pick('NA') or '[1, 2, 3]'; g.loop+=1; g.vars['N'].append(v); r=[ind+'for (const %s of [...%s]) {'%(v,a)]+g.block(i2,R.randrange(1,3))+g.leave(i2)+[ind+'}']; g.vars['N'].remove(v); g.loop-=1; return r
            if c==13:
                v=g.name(); g.loop+=1; r=[ind+'let %s = 0;'%v,ind+R.choice(['while (%s++ < 3) {','do {'])%(() if False else v) if False else ind+'while (%s++ < 3) {'%v]+g.block(i2,R.randrange(1,3))+g.leave(i2)+[ind+'}']; g.loop-=1; return r
            if c==14:
                v=g.name(); g.loop+=1; r=[ind+'let %s = 0;'%v,ind+'do {']+g.block(i2,R.randrange(1,3))+g.leave(i2)+[ind+'} while (++%s < 3);'%v]; g.loop-=1; return r
            if c<17:
                r=[ind+'switch (%s) {'%R.choice(['Math.trunc(%s)'%g.N(2),'%s.length'%g.S(2),g.N(1)])]; keys=R.sample(['0','1','2','3','4','-1','7','10'],R.randrange(1,4))+(['default'] if R.random()<.7 else []); R.shuffle(keys)
                for x in keys:
                    r.append(ind+('  default: {' if x=='default' else '  case %s: {'%x)); r+=g.block(i2+'  ',R.randrange(0,2))+[i2+'  trace += "%s";'%x]
                    if R.random()<.2 and g.loop: r.append(i2+'  if (%s) continue;'%g.B(1))
                    r.append(i2+'}'+(' break;' if R.random()<.6 else ''))
                return r+[ind+'}']
            if c<19:
                v=g.name()
                r=[ind+'try {']+g.block(i2,R.randrange(1,3))+[i2+'if (%s) throw new Error(%s);'%(g.B(2),g.S(2))]+g.leave(i2)+[i2+'trace += ".";']
                k=R.choice([0,2]) if g.top else R.randrange(3)
                if k!=1: r+=[ind+'} catch (%s) {'%v,i2+'trace += "!" + (%s instanceof Error ? %s.message : "");'%(v,v)]+g.block(i2,R.randrange(0,2))+g.leave(i2)
                if k: r+=[ind+'} finally {',i2+'trace += "f";']+g.block(i2,R.randrange(0,2))
                return r+[ind+'}']
            if c==19 and g.vars['N']:
                f=g.name(); a=g.name(); g.vars['N'].append(a); lo=g.loop; g.loop=0; e=g.N(3); g.vars['N'].remove(a); g.loop=lo
                call='%s(%s) + %s(%s)'%(f,g.N(2),f,g.N(1)); v=g.name(); g.vars['N'].append(v)
                return [ind+'const %s = (%s: number): number => %s;'%(f,a,e),ind+'const %s = %s;'%(v,call)]
            if c==22 and g.pick('NU'):
                v=g.pick('NU'); w=g.name(); how=R.choice(['if (%s !== undefined) {','if (%s) {','if (%s != null) {'])%v; g.vars['N'].append(v); r=[ind+how]+g.block(i2,R.randrange(1,3))+[ind+'}']; g.vars['N'].remove(v); return r
            if c==23 and g.pick('SU'):
                v=g.pick('SU'); r=[ind+'if (%s === undefined) {'%v]+g.block(i2,1)+[ind+'} else {']; g.vars['S'].append(v); r+=g.block(i2,R.randrange(1,3))+[ind+'}']; g.vars['S'].remove(v); return r
            if c==24:
                v=g.name(); r=[ind+'let %s: number | undefined = %s;'%(v,g.NU(2)),ind+'%s %s %s;'%(v,R.choice(['??=','||=','&&=']),g.N(2)),ind+'trace += %s;'%v if False else ind+'trace += "~" + %s;'%v]; g.vars['NU'].append(v); return r
            if c==25 and g.pick('NA'):
                a=g.pick('NA'); i=R.choice(['0','1','%s.length - 1'%a]); return [ind+'if (%s.length > 1) %s'%(a,R.choice(['%s[%s]++;'%(a,i),'%s[%s] += %s;'%(a,i,g.N(2)),'%s[%s] *= 2;'%(a,i),'trace += (%s[%s] -= %s);'%(a,i,g.N(1)),'trace += %s[%s]--;'%(a,i),'%s[%s] = %s[0] + 1;'%(a,i,a),'%s[n(1, %s)] += %s;'%(a,g.t(),g.N(1))]))]
            if c==26:
                v=g.name(); a=g.pick('NA') or '[4, 5]'; r=[ind+'const %s: number[] = [%s];'%(v,', '.join(R.choice(['...%s'%a,g.N(2),'...[%s]'%g.N(1)]) for _ in range(3)))]; g.vars['NA'].append(v); return r
            if c==27 and g.pick('NA'):
                a=g.pick('NA'); zero=g.N(1); q=g.name(); i=g.name(); lo,le=g.loop,g.lets; g.loop=0; g.vars['N']+=[q,i]; body=g.block(i2,R.randrange(1,3)); k=R.choice(['map','filter','forEach','reduce'])
                if k=='forEach': r=[ind+'%s.forEach((%s, %s) => {'%(a,q,i)]+[x for x in body if not x.startswith(i2+'return')]+[ind+'});']
                elif k=='reduce': r=[ind+'trace += %s.reduce((%s, %s) => {'%(a,q,i)]+[x for x in body if not x.startswith(i2+'return')]+[i2+'return %s;'%g.N(2),ind+'}, %s);'%zero]
                else: r=[ind+'trace += %s.%s((%s, %s) => {'%(a,k,q,i)]+[x for x in body if not x.startswith(i2+'return')]+[i2+'return %s;'%(g.N(2) if k=='map' else g.B(2)),ind+'}).join("/");']
                g.vars['N'].remove(q); g.vars['N'].remove(i); g.loop=lo; return r
            if c==28:
                f=g.name(); v=g.name(); lo=g.loop; g.loop=0; g.vars['N'].append(v); body=[x for x in g.block(i2,R.randrange(1,4)) if not x.startswith(i2+'return')]; e=g.N(2); g.vars['N'].remove(v); g.loop=lo
                return [ind+R.choice(['function %s(%s: number = %s, by?: number): number {','const %s = (%s: number = %s, by?: number): number => {'])%(f,v,g.N(1))]+body+[i2+'if (by !== undefined) return by;',i2+'return %s;'%e,ind+'}',ind+'trace += "&" + %s(%s) + %s();'%(f,R.choice([g.N(2),'undefined, 3','1, %s'%g.NU(1)]),f)]
            if c==29 and g.pick('P'):
                p=g.pick('P'); return [ind+'if (%s.in) { %s.in.x += %s; trace += %s.in.x; } else %s.in = { %s };'%(p,p,g.N(2),p,p,g.obj(0))]
            if c==30 and g.pick('C'):
                p=g.pick('C'); return [ind+R.choice(['while (%s.v < 5) { %s.v += 2; if (%s) break; }'%(p,p,g.B(1)),'if (%s.next) %s.next.v = %s;'%(p,p,g.N(2)),'%s.next = %s.maybe(%s);'%(p,p,g.B(1)),'trace += %s.next?.list.map((q) => q + 1).join() ?? "no";'%p])]
            if c==20: return [ind+'return %s;'%g.S(3)] if R.random()<.3 and g.depth>1 and not g.top else [ind+'trace += %s;'%g.S(3)]
            return [ind+'trace += "|" + %s;'%R.choice([g.N,g.B,g.S,g.NU,g.SU])(3)]
        finally: g.depth-=1
    def leave(g,ind):
        if R.random()<.35 and g.loop: return [ind+'if (%s) %s;'%(g.B(2),R.choice(['break','continue']))]
        return []
o=[HEAD]
TOP=len(sys.argv)>4
for i in range(count):
    g=G('_%d'%i if TOP else ''); body=[]; ind='' if TOP else '  '
    for _ in range(3): body+=g.decl(ind)
    for _ in range(R.randrange(2,7)): body+=g.stmt(ind)
    names=[x for k in('N','S','B') for x in g.vars[k]]
    said=' + "," + '.join(['""']+names+['%s.x'%p for p in g.vars['P']]+['%s.v'%c for c in g.vars['C']]+['%s.join()'%a for a in g.vars['NA']])
    if TOP:
        o.append('// t%d\ntrace = "";\n%s\nconsole.log("%d", %s, trace);'%(i,'\n'.join(body),i,said))
        continue
    body.append('  return %s;'%said)
    o.append('function t%d(): string {\n%s\n}'%(i,'\n'.join(body)))
    o.append('trace = ""; try { console.log("%d", t%d(), trace); } catch (e) { console.log("%d stopped", e instanceof Error ? e.message : "", trace); }'%(i,i,i))
open(out,'w').write('\n'.join(o)+'\n')
