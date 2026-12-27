// node Tools/FrogCliSelfHost/tests/DirectWeb.mjs /path/to/frog
// Check that a page's module is JavaScript alone unless the machine is asked for
// (--no-direct-js, the project's direct-js, --dev, --keep-all, --no-optimize), and
// that both forms print the same. What the writer of JavaScript does not know is
// in DirectRefusals.sh. Use fresh output folders.
import { strict as assert } from 'node:assert'
import { mkdtempSync, writeFileSync, readFileSync, existsSync, statSync, rmSync, mkdirSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { resolve, join } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { execFileSync } from 'node:child_process'
const frog=resolve(process.argv[2]), root=mkdtempSync(join(tmpdir(),'frog-direct-'))
const source=process.env.FROG_REPO_ROOT || fileURLToPath(new URL('../../../',import.meta.url))
const machine=['--no-direct-js']
const run=(code,id,options,expected,settings)=>{
 const folder=join(root,id),file=join(folder,'demo.flet'),out=join(folder,'web')
 mkdirSync(folder)
 writeFileSync(file,code+'\n')
 if(settings)writeFileSync(join(folder,'project.pad'),`project demo {\n    include std\n    ${settings}\n}\n`)
 const msg=execFileSync(frog,['build','--target','web',file,'-o',out,'--report',join(folder,'report.txt'),...options],{cwd:folder,env:{...process.env,FROG_REPO_ROOT:source},encoding:'utf8',stdio:['ignore','pipe','pipe']})
 const script=join(out,'demo.js'),html=join(out,'index.html'),vm=join(out,'froglet-vm.js')
 const direct=!existsSync(vm)
 assert.equal(direct,expected,id)
 assert.equal(msg.includes('direct JavaScript'),expected,id)
 if(direct) for(const file of [script,html,join(folder,'report.txt')])assert.ok(!readFileSync(file,'utf8').includes('froglet-vm.js'),file)
 const bytes=[script,html,...(direct?[]:[vm])].reduce((n,f)=>n+statSync(f).size,0)
 const program=`import {call} from ${JSON.stringify(pathToFileURL(script).href)}; if(call('notDefined')!==undefined)throw Error('wrong call result')`
 const result=execFileSync(process.execPath,['--input-type=module','-e',program],{encoding:'utf8'})
 console.log(id,bytes,'bytes',direct?'direct':'runtime')
 return {result,bytes}
}
try{
 const code='print("Hello");'
 const old=run(code,'machine',machine,false)
 const one=run(code,'hello',['--budget','1KB'],true)
 assert.equal(one.result,old.result)
 assert.ok(one.bytes<1024)
 const string='print("Été \\"Lily\\" \\\\");\nprint("Mint\\nMoss");\nprint("");'
 assert.equal(run(string,'strings',[],true).result,run(string,'original',machine,false).result)
 for(const option of ['--keep-all','--no-optimize','--dev'])assert.equal(run(code,'with'+option,[option],false).result,old.result)
 // The option of before, and which of them wins.
 run(code,'named',['--direct-js'],true)
 run(code,'both',['--direct-js','--no-direct-js'],false)
 run(code,'dev-named',['--dev','--direct-js'],true)
 for(const option of ['--keep-all','--no-optimize'])run(code,'named'+option,['--direct-js',option],false)
 // project.pad, which an option wins over.
 run(code,'pad-off',[],false,'direct-js = "off"')
 run(code,'pad-on',[],true,'direct-js = "on"')
 run(code,'pad-named',['--direct-js'],true,'direct-js = "off"')
 run(code,'pad-plain',[],false,'optimize = "off"')
 assert.throws(()=>run(code,'pad-wrong',[],true,'direct-js = "never"'),(error)=>/FLET1501[^]*"on" or "off"/.test(error.stdout+error.stderr))
 const more='print("first");\nprint(12);\nprint("last");'
 assert.equal(run(more,'numbers',[],true).result,run(more,'untouched',machine,false).result)
 const long='print("'+ 'x'.repeat(16400) +'");'
 assert.equal(run(long,'long',[],true).result,run(long,'cut',machine,false).result)
 // What a program does, what it refuses, and the error that ends it.
 const program=`class Pad { var name: String = "lily"; var seen: Int = 0; fun hop(): Int { this.seen += 1; return this.seen; } }
fun twice(f: fun(): Int): Int { return f() + f(); }
Pad pad = Pad();
print(twice(fun(): Int { return pad.hop(); }), pad.name, pad.seen, 7 / 2, 7.5 / 2.5);
List<Int> all = [3, 1, 2]; all.sort(); print(all);
for (n in all) { if (n == 2) { break; }; print(n); }
try { print(all[9]); } catch (error: Error) { print(error.code, error.message); }
Map<String, Int> ages = {"Lily": 3}; print(ages.get("Moss") ?? 0, ages);`
 assert.equal(run(program,'program',[],true).result,run(program,'program-machine',machine,false).result)
}finally{rmSync(root,{recursive:true,force:true})}
