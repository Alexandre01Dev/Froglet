"""Run on the generated Froglet site after tools/build.mjs."""
from pathlib import Path
import re,sys,json
base=Path(__file__).resolve().parent
frog=Path(sys.argv[1]).resolve()
if not (frog/'fr/install.html').is_file(): raise SystemExit('Pass the compiled Froglet site directory')
if 'data-ribbit=""' in (frog/'en/index.html').read_text(): raise SystemExit('This site was built without Ribbit: "Open in Ribbit" is not on its pages. Give --desk to tools/build.mjs')
urls={'Froglet':'https://discord.gg/HMxDXytrRe','LilyFrame':'https://discord.gg/3Apmm6ZGmP'}
messages={'fr':'Rejoindre {p} sur Discord','en':'Join {p} on Discord','es':'Únete a {p} en Discord','pt-BR':'Entre no Discord de {p}','de':'{p} auf Discord beitreten','ru':'Присоединиться к {p} в Discord','zh-Hans':'加入 {p} 的 Discord 社区','ja':'{p} の Discord に参加する','ko':'{p} Discord 참여하기','ar':'انضم إلى {p} على Discord'}
style="""a.community-text{text-decoration:underline;text-underline-offset:.2em;color:inherit}
a.community-text:focus-visible{outline:3px solid #8791ff;outline-offset:3px}
"""
def anchor(product,lang):
    label=messages.get(lang,messages['en']).format(p=product)
    dest='href="'+urls[product]+'" target="_blank" rel="noopener noreferrer"'
    return '<a class="community-text" '+dest+'>'+label+'</a>'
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
    if 'class="community-text"' in s:return 1
    lang=re.search(r'<html[^>]+lang="([^"]+)"',s)[1]
    words=anchor(product,lang)
    s=replace1(s,'</head>','<link rel="stylesheet" href="/community.css"></head>')
    s=replace1(s,'</span></footer>',' · '+words+'</span></footer>') if '</span></footer>' in s else replace1(s,'</footer>','<span>'+words+'</span></footer>')
    s=re.sub(r'https://lilyframe\.dev/(en|fr)/enterprise\.html',r'https://lilyframe.dev/enterprise/?lang=\1',s)
    f.write_text(s)
    return 1
root,product=frog,"Froglet"
(root/'community.css').write_text(style)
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
