import {test} from 'node:test'
import assert from 'node:assert/strict'
import {deflateSync,crc32} from 'node:zlib'
import {execFileSync} from 'node:child_process'
import {fileURLToPath} from 'node:url'
import {mkdtempSync,mkdirSync,readFileSync,writeFileSync,rmSync,existsSync,symlinkSync} from 'node:fs'
import {tmpdir} from 'node:os'
import {join} from 'node:path'
import {smaller,unpack} from './png.mjs'
function chunk(tag,body){
  const data=Buffer.concat([Buffer.alloc(4),Buffer.from(tag),body,Buffer.alloc(4)])
  data.writeUInt32BE(body.length)
  data.writeUInt32BE(crc32(data.subarray(4,-4)),data.length-4)
  return data
}
function fixture(type,extra=[]) {
  const header=Buffer.alloc(13)
  header.writeUInt32BE(64); header.writeUInt32BE(4,4); header[8]=8; header[9]=type
  const pixels=Buffer.alloc((64*(type===6?4:3)+1)*4)
  for(let i=1;i<=64;i++)pixels[1+(i-1)*(type===6?4:3)]=i
  const z=deflateSync(pixels,{level:0})
  return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',header),...extra,
    chunk('IDAT',z.subarray(0,12)),chunk('IDAT',z.subarray(12)),chunk('IEND',Buffer.alloc(0))])
}
for(const type of [2,6]) test('PNG type '+type+' retains samples, hidden RGB and metadata',()=>{
  const text=chunk('tEXt',Buffer.from('Title\0Lily'))
  const src=fixture(type,[text]),out=smaller(src)
  assert.ok(out.length<src.length)
  assert.ok(out.includes(text))
  assert.deepEqual(unpack(out).pixels,unpack(src).pixels)
  assert.equal(unpack(out).pixels[0],1)
})
test('Unsupported chunks, animation, bad checksum and truncated input pass through',()=>{
  const bad=fixture(6);bad[42]^=1
  for(const src of [fixture(6,[chunk('acTL',Buffer.alloc(8))]),fixture(2,[chunk('abcd',Buffer.alloc(8))]),bad,fixture(6).subarray(0,-2)]){
    assert.equal(unpack(src),null);assert.deepEqual(smaller(src),src)
  }
})
test('Only listed public examples travel and a conflict stops the copy',t=>{
  const dir=mkdtempSync(join(tmpdir(),'example-'))
  t.after(()=>rmSync(dir,{recursive:true,force:true}))
  const src=join(dir,'src'),out=join(dir,'out'),list=join(dir,'list')
  mkdirSync(src);mkdirSync(out)
  writeFileSync(join(out,'index.html'),'')
  for(const f of ['a.flet','b.moss'])writeFileSync(join(src,f),f)
  const copy=name=>{writeFileSync(list,name);execFileSync(process.execPath,[fileURLToPath(new URL('./public.mjs',import.meta.url)),src,out,list],{stdio:'pipe'})}
  copy('a.flet');copy('a.flet')
  assert.equal(readFileSync(join(out,'a.flet'),'utf8'),'a.flet')
  assert.equal(existsSync(join(out,'b.moss')),false)
  assert.throws(()=>copy('../src/b.moss'))
  if(process.platform!=='win32'){symlinkSync(join(src,'b.moss'),join(src,'alias.moss'));assert.throws(()=>copy('alias.moss'))}
  writeFileSync(join(out,'a.flet'),'kept')
  assert.throws(()=>copy('b.moss\na.flet'));assert.equal(existsSync(join(out,'b.moss')),false)
  assert.equal(readFileSync(join(out,'a.flet'),'utf8'),'kept')
})
