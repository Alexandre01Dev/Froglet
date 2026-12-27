// node Tools/FrogCliSelfHost/tests/DirectWeb.mjs /path/to/frog
// Check observable output, including a fallback, and refusal to optimise
// when the caller wants the complete runtime. Use fresh output folders.
import { strict as assert } from 'node:assert'
import { mkdtempSync, writeFileSync, readFileSync, existsSync, statSync, rmSync, mkdirSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { resolve, join } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { execFileSync } from 'node:child_process'
const frog=resolve(process.argv[2]), root=mkdtempSync(join(tmpdir(),'frog-direct-'))
const source=process.env.FROG_REPO_ROOT || fileURLToPath(new URL('../../../',import.meta.url))
const run=(code,id,options,expected)=>{
 const folder=join(root,id),file=join(folder,'demo.flet'),out=join(folder,'web')
 mkdirSync(folder)
 writeFileSync(file,code+'\n')
 const msg=execFileSync(frog,['build','--target','web',file,'-o',out,'--report',join(folder,'report.txt'),...options],{cwd:folder,env:{...process.env,FROG_REPO_ROOT:source},encoding:'utf8'})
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
 const code='print("Hello");',flag=['--direct-js']
 const old=run(code,'normal',[],false)
 const one=run(code,'hello',[...flag,'--budget','1KB'],true)
 assert.equal(one.result,old.result)
 assert.ok(one.bytes<1024)
 const string='print("Été \\"Lily\\" \\\\");\nprint("Mint\\nMoss");\nprint("");'
 assert.equal(run(string,'strings',flag,true).result,run(string,'original',[],false).result)
 for(const option of ['--keep-all','--no-optimize'])assert.equal(run(code,'with'+option,[...flag,option],false).result,old.result)
 const more='print("first");\nprint(12);\nprint("last");'
 assert.equal(run(more,'fallback',flag,false).result,run(more,'untouched',[],false).result)
 const long='print("'+ 'x'.repeat(16400) +'");'
 assert.equal(run(long,'long',flag,false).result,run(long,'cut',[],false).result)
}finally{rmSync(root,{recursive:true,force:true})}
