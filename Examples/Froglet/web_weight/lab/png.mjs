// Lossless experiment for an exported site. Only writes into a new directory.
// node png.mjs <web output> <new directory>
import {crc32,deflateSync,inflateSync} from 'node:zlib'
import {mkdirSync,readFileSync,writeFileSync,readdirSync,realpathSync,lstatSync} from 'node:fs'
import {resolve,join,sep} from 'node:path'
import {pathToFileURL} from 'node:url'

const signature=Buffer.from('89504e470d0a1a0a','hex')
function predict(kind,a,b,c) {
  if (!kind) return 0
  if (kind===1) return a
  if (kind===2) return b
  if (kind===3) return (a+b)>>1
  const p=a+b-c, x=Math.abs(p-a), y=Math.abs(p-b), z=Math.abs(p-c)
  return x<=y && x<=z ? a : y<=z ? b : c
}
export function unpack(file) {
  if (!file.subarray(0,8).equals(signature)) return null
  let start,end,row,height,stride
  const parts=[]
  for(let i=8;i+12<=file.length;){
    const len=file.readUInt32BE(i), next=i+12+len, tag=file.toString('latin1',i+4,i+8)
    if(next>file.length || crc32(file.subarray(i+4,next-4))!==file.readUInt32BE(next-4)) return null
    if(i===8){
      if(tag!=='IHDR'||len!==13||file[24]!==8||![2,6].includes(file[25])||file[26]||file[27]||file[28]) return null
      stride=file[25]===6?4:3
      row=file.readUInt32BE(16)*stride
      height=file.readUInt32BE(20)
      if(!row||!height||(row+1)*height>32*1024*1024) return null
    } else if(tag==='IDAT'){
      if(end && end!==i) return null
      start??=i; end=next;parts.push(file.subarray(i+8,next-4))
    } else if(tag==='IEND'){
      if(next!==file.length || len || !start) return null
      const size=(row+1)*height
      const filtered=inflateSync(Buffer.concat(parts),{maxOutputLength:size})
      if(filtered.length!==size) return null
      const pixels=Buffer.alloc(row*height)
      for(let y=0;y<height;y++){
        const pos=y*row, kind=filtered[pos+y]
        if(kind>4) return null
        for(let x=0;x<row;x++){
          const i=pos+x
          pixels[i]=filtered[i+y+1]+predict(kind,x>=stride?pixels[i-stride]:0,y?pixels[i-row]:0,x>=stride&&y?pixels[i-row-stride]:0)
        }
      }
      return {pixels,filtered,row,height,stride,start,end}
    } else if(!['sRGB','iCCP','gAMA','cHRM','pHYs','tEXt','iTXt','zTXt','tRNS','bKGD','sBIT','eXIf','tIME','PLTE'].includes(tag)) return null
    i=next
  }
  return null
}
function filter({pixels,row,height,stride}){
  const out=Buffer.alloc((row+1)*height), scratch=Buffer.alloc(row)
  for(let y=0;y<height;y++){
    let best=Infinity
    for(let kind=0;kind<5;kind++){
      let total=0
      for(let x=0;x<row;x++){
        const i=y*row+x
        const d=(pixels[i]-predict(kind,x>=stride?pixels[i-stride]:0,y?pixels[i-row]:0,y&&x>=stride?pixels[i-row-stride]:0))&255
        scratch[x]=d;total+=Math.min(d,256-d)
        if(total>=best) break
      }
      if(total<best){
        best=total;out[y*(row+1)]=kind;scratch.copy(out,y*(row+1)+1)
      }
    }
  }
  return out
}
export function smaller(file){
  const src=unpack(file)
  if(!src) return file
  const data=[src.filtered,filter(src)].map(b=>deflateSync(b,{level:9})).sort((a,b)=>a.length-b.length)[0]
  if(data.length+12>=src.end-src.start) return file
  const chunk=Buffer.alloc(data.length+12)
  chunk.writeUInt32BE(data.length);chunk.write('IDAT',4);data.copy(chunk,8)
  chunk.writeUInt32BE(crc32(chunk.subarray(4,-4)),chunk.length-4)
  const out=Buffer.concat([file.subarray(0,src.start),chunk,file.subarray(src.end)])
  if(!unpack(out)?.pixels.equals(src.pixels)) throw Error('Pixel mismatch')
  return out
}
if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
  const src=realpathSync(process.argv[2]), dst=resolve(process.argv[3])
  if(!lstatSync(src).isDirectory()||dst===src||dst.startsWith(src+sep)||realpathSync(resolve(dst,'..')).startsWith(src+sep)||realpathSync(resolve(dst,'..'))===src) throw Error('Choose a separate output directory')
  const stats={png:0,checked:0,smaller:0,before:0,after:0}
  const cache=new Map()
  function copy(a,b){
    mkdirSync(b)
    for(const entry of readdirSync(a,{withFileTypes:true})){
      const from=join(a,entry.name),to=join(b,entry.name)
      if(entry.isDirectory()){copy(from,to);continue}
      if(!entry.isFile())throw Error('Unexpected entry '+from)
      const file=readFileSync(from)
      let out=file
      if(/\.png$/i.test(entry.name)){
        stats.png++;stats.before+=file.length
        const key=file.toString('base64')
        if(!cache.has(key)){
          try{cache.set(key,unpack(file)?smaller(file):null)}
          catch(e){if(!String(e.code).startsWith('Z_'))throw e;cache.set(key,null)}
        }
        if(cache.get(key)){out=cache.get(key);stats.checked++}
        stats.after+=out.length;if(out.length<file.length)stats.smaller++
      }
      writeFileSync(to,out,{flag:'wx'})
    }
  }
  copy(src,dst);console.log({...stats,unique:cache.size})
}
