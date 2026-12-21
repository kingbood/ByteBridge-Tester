import test from 'node:test'
import assert from 'node:assert/strict'
import {createHash} from 'node:crypto'
import {prepare} from '../Installer/sync-pages.mjs'

const setup='ByteBridge-Setup.exe',info='tester-release.json',index='index.html',sums='tester-sha256.txt'
const digest=bytes=>createHash('sha256').update(bytes).digest('hex')
function packageFiles(version){
  const exe=Buffer.from('test '+version)
  return {[setup]:exe,[info]:Buffer.from(JSON.stringify({version,origin:'http://127.0.0.1:39141',sha256:digest(exe)}))}
}
function release(version,files){
  return {tag_name:'v'+version,draft:false,prerelease:false,assets:[setup,info].map(name=>({name,digest:'sha256:'+digest(files[name])}))}
}
function site(version){
  const files=packageFiles(version)
  files[index]=Buffer.from([
    'Windows 10/11 x64 · '+version,'./ByteBridge-Setup.exe?v='+version,'ByteBridge-Setup.exe?v='+version,
    'ByteBridge-3D.html?v=1.6.9#gpu','ByteBridge-3D.html?v=1.6.4-frames#intro','Обновите тестер до версии '+version,'обновите тестер до '+version,
    'ByteBridge-${mode}-${kind}-${id}-${job.key}.exe','Historical report 1.6.9'
  ].join('\n'))
  files[sums]=Buffer.from([setup,info,index].map(n=>digest(files[n])+'  '+n).join('\r\n')+'\r\n'+'a'.repeat(64)+'  other\r\n')
  return files
}
const v='1.6.10',download=packageFiles(v),latest=release(v,download)
test('Only update same-origin installer links, version labels and file hashes',()=>{
  const before=site('1.6.9')
  assert.deepEqual(prepare(before,download,latest,v),site(v))
  assert.deepEqual(before,site('1.6.9'))
  assert.equal(prepare(site(v),download,latest,v),null)
})
test('Reject rollback, replacing a published version, and stale Pages hashes',()=>{
  assert.throws(()=>prepare(site('1.6.11'),download,latest,v),/downgrade/)
  const replacement=packageFiles(v)
  replacement[info]=Buffer.concat([replacement[info],Buffer.from('\n')])
  assert.throws(()=>prepare(site(v),replacement,release(v,replacement),v),/replace/)
  const broken=site('1.6.9')
  broken[sums]=Buffer.from('invalid')
  assert.throws(()=>prepare(broken,download,latest,v),/checksums/)
  const other=site('1.6.9')
  other[index]=Buffer.concat([other[index],Buffer.from('!')])
  assert.throws(()=>prepare(other,download,latest,v),/existing checksum/)
})
test('Require the expected stable tag, both release digests and matching installer metadata',()=>{
  const current=site('1.6.9')
  for(const delta of [{prerelease:true},{draft:true},{tag_name:'v1.6.11'},{assets:[]},{assets:[...latest.assets,...latest.assets]}])
    assert.throws(()=>prepare(current,download,{...latest,...delta},v))
  for(const name of [setup,info]){
    const modified={...download,[name]:Buffer.from('bad')}
    assert.throws(()=>prepare(current,modified,latest,v),/digest mismatch/)
  }
  for(const delta of [{version:'1.6.11'},{sha256:'0'.repeat(64)},{origin:'https://example.com'}]){
    const modified={...download,[info]:Buffer.from(JSON.stringify({...JSON.parse(download[info]),...delta}))}
    assert.throws(()=>prepare(current,modified,release(v,modified),v))
  }
})
