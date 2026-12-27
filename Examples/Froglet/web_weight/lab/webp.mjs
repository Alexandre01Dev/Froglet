// Measure optional lossless WebP alternatives without changing a single public address.
// node webp.mjs <export folder> <new directory>     (cwebp and dwebp on PATH)
import {unpack} from './png.mjs'
import {execFileSync} from 'node:child_process'
import {unlinkSync,mkdirSync,readFileSync,readdirSync,writeFileSync,realpathSync} from 'node:fs'
import {join,resolve,relative,dirname,sep} from 'node:path'
import {isDeepStrictEqual} from 'node:util'
const input=realpathSync(process.argv[2]), output=resolve(process.argv[3])
const parent=realpathSync(dirname(output))
if(parent===input||parent.startsWith(input+sep))throw Error('Choose a separate output directory')
const files=[]
function walk(folder){
  for(const entry of readdirSync(folder,{withFileTypes:true})){
    const path=join(folder,entry.name)
    if(entry.isDirectory())walk(path)
    else if(entry.isFile() && /\.png$/i.test(path))files.push(path)
  }
}
walk(input)
mkdirSync(output)
const seen=new Map(), manifest=[]
function rgba({stride,pixels}){
  if(stride===4)return pixels
  const out=Buffer.alloc(pixels.length/3*4,255)
  for(let i=0,j=0;i<pixels.length;i+=3,j+=4){out[j]=pixels[i];out[j+1]=pixels[i+1];out[j+2]=pixels[i+2]}
  return out
}
for(const path of files.sort()){
  const data=readFileSync(path),key=data.toString('base64')
  if(seen.has(key)){seen.get(key).paths.push(relative(input,path));continue}
  const entry={paths:[relative(input,path)],before:data.length,after:data.length,checked:false}
  seen.set(key,entry);manifest.push(entry)
  const src=unpack(data)
  if(!src || data.includes(Buffer.from('tRNS')))continue
  const options={maxBuffer:64*1024*1024}
  const webp=execFileSync('cwebp',['-quiet','-lossless','-exact','-m','6','-metadata','all',path,'-o','-'],options)
  const temp=join(output,'decode.webp')
  writeFileSync(temp,webp,{flag:'wx'})
  const decoded=unpack(execFileSync('dwebp',['-quiet',temp,'-o','-'],options))
  unlinkSync(temp)
  if(!decoded || src.row/src.stride!==decoded.row/decoded.stride || src.height!==decoded.height || !isDeepStrictEqual(rgba(src),rgba(decoded))) throw Error('Pixel mismatch '+path)
  entry.checked=true
  if(webp.length<data.length){
    entry.file=manifest.length+'.webp';entry.after=webp.length
    writeFileSync(join(output,entry.file),webp,{flag:'wx'})
  }
}
writeFileSync(join(output,'manifest.json'),JSON.stringify(manifest,null,2))
console.log({files:files.length,unique:manifest.length,verified:manifest.filter(x=>x.checked).length,before:manifest.reduce((n,x)=>n+x.before,0),after:manifest.reduce((n,x)=>n+x.after,0)})
