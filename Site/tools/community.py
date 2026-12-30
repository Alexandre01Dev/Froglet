"""Run on the generated Froglet site after tools/build.mjs."""
from pathlib import Path
import re,sys,shutil,json
base=Path(__file__).resolve().parent
frog=Path(sys.argv[1]).resolve()
if not (frog/'fr/install.html').is_file(): raise SystemExit('Pass the compiled Froglet site directory')
urls={'Froglet':'https://discord.gg/HMxDXytrRe','LilyFrame':'https://discord.gg/3Apmm6ZGmP'}
messages={'fr':'Rejoindre {p} sur Discord','en':'Join {p} on Discord','es':'Únete a {p} en Discord','pt-BR':'Entre no Discord de {p}','de':'{p} auf Discord beitreten','ru':'Присоединиться к {p} в Discord','zh-Hans':'加入 {p} 的 Discord 社区','ja':'{p} の Discord に参加する','ko':'{p} Discord 참여하기','ar':'انضم إلى {p} على Discord'}
style="""a.community-icon{display:inline-flex!important;align-items:center;justify-content:center;flex:0 0 40px;inline-size:40px;block-size:40px;color:inherit;border-radius:12px;transition:background .16s,color .16s;text-decoration:none}
a.community-icon::before{content:"";display:block;width:23px;height:23px;background:currentColor;mask:url(/discord.svg) center/contain no-repeat;-webkit-mask:url(/discord.svg) center/contain no-repeat}
a.community-icon:hover,a.community-icon:focus-visible{color:white;background:#4752c4}
a.community-icon:focus-visible,a.community-text:focus-visible{outline:3px solid #8791ff;outline-offset:3px}
a.community-text{text-decoration:underline;text-underline-offset:.2em;color:inherit}
@media (prefers-reduced-motion:reduce){a.community-icon{transition:none}}
"""
fstyle="""[data-ui="topbarInner"]>a.community-icon{margin-inline-start:-6px}
[dir=rtl] [data-ui="topbarInner"]>a.community-icon{order:-1}
@media(max-width:760px){[data-ui="topbarInner"]>a.community-icon{margin-inline-start:0;flex-basis:36px;width:36px}}
@media(max-width:550px){[data-ui="topbarInner"]>[data-ui="experimental"]{display:none!important}}
@media(max-width:384px){[data-ui="topbarInner"]{gap:1px!important;padding-inline:8px 4px!important}[data-ui="topbarInner"] [data-ui="menuButton"]{padding-inline:5px!important}}
"""
def anchors(product,lang):
    label=messages.get(lang,messages['en']).format(p=product)
    dest='href="'+urls[product]+'" target="_blank" rel="noopener noreferrer"'
    icon='<a class="community-icon" '+dest+' title="'+label+'" aria-label="'+label+'"></a>'
    words='<a class="community-text" '+dest+'>'+label+'</a>'
    return icon,words
def replace1(s,what,by):
    if what not in s:raise ValueError(what)
    return s.replace(what,by,1)
def patch(path,fn):
    data=path.read_text()
    out=fn(data)
    if out!=data:path.write_text(out)
def docs(f,product):
    s=f.read_text()
    if '<header data-ui="topbar"' not in s:return 0
    if 'class="community-icon"' in s:return 1
    lang=re.search(r'<html[^>]+lang="([^"]+)"',s)[1]
    icon,words=anchors(product,lang)
    s=replace1(s,'</head>','<link rel="stylesheet" href="/community.css"></head>')
    s=replace1(s,'</details></div></header>','</details>'+icon+'</div></header>')
    s=replace1(s,'</span></footer>',' · '+words+'</span></footer>') if '</span></footer>' in s else replace1(s,'</footer>','<span>'+words+'</span></footer>')
    s=re.sub(r'https://lilyframe\.dev/(en|fr)/enterprise\.html',r'https://lilyframe.dev/enterprise/?lang=\1',s)
    f.write_text(s)
    return 1
root,product,extra=frog,"Froglet",fstyle
shutil.copyfile(base/'discord.svg',root/'discord.svg')
(root/'community.css').write_text(style+extra)
folder=root
count=sum(docs(f,product) for f in folder.rglob('*.html'))
print(product,count,'en-têtes et pieds de page')
for f in (folder/'shared').glob('froglet-*/frog.js'):
    patch(f,lambda s:s.replace('http://192.168.0.81:8790','https://frogpkg.com'))
(root/'_headers').write_text('/*\n  X-Content-Type-Options: nosniff\n  Referrer-Policy: strict-origin-when-cross-origin\n')


commands = json.loads((base/'settings.json').read_text())['release']['commands']
for page in frog.glob("*/install.html"):
    html = page.read_text()
    if any(command['text'] not in html for command in commands) or '<figure data-code=' in html:
        raise ValueError(f'Unrendered installation command on {page}')
    md = page.with_suffix('.md')
    if md.is_file():
        text = md.read_text()
        for command in commands:
            line = command['text']
            if line not in text:
                lang = 'powershell' if 'install.ps1' in line else 'sh'
                text += f"\n{command['system']}\n\n```{lang}\n{line}\n```\n"
        md.write_text(text)
