// Some tutorials fetch their own source as text. Never ship all compiler inputs.
// node public.mjs <source> <completed web build> <list of public examples, one per line>
import { readFileSync, realpathSync, writeFileSync, lstatSync, existsSync } from 'node:fs'
import { dirname, join, sep } from 'node:path'
const [from,to,list] = process.argv.slice(2)
if(!list) throw Error('Expected source directory, web output directory and list')
const src=realpathSync(from), dst=realpathSync(to)
const inside=(root,file)=>file===root||file.startsWith(root+sep)
if(inside(src,dst)||inside(dst,src)||!existsSync(join(dst,'index.html')))throw Error('Use a separate completed web build')
const names=new Set(readFileSync(list,'utf8').split(/\r?\n/).map(x=>x.trim()).filter(x=>x&&!x.startsWith('#')))
const queue=[]
for(const name of names){
  if(!/^(?:[\w-]+\/)*[\w.-]+\.(?:fletx?|moss)$/.test(name))throw Error('Invalid example '+name)
  const a=join(src,name), b=join(dst,name)
  if(realpathSync(a)!==a||!lstatSync(a).isFile()||realpathSync(dirname(b))!==dirname(b))throw Error('Unexpected path '+name)
  if(existsSync(b)){
    if(!lstatSync(b).isFile()||!readFileSync(a).equals(readFileSync(b)))throw Error('Conflict '+name)
    continue
  }
  queue.push([a,b])
}
for(const [a,b] of queue)writeFileSync(b,readFileSync(a),{flag:'wx'})
console.log(queue.length+' public sources added, '+names.size+' listed')
