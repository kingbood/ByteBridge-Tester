import {readFileSync,writeFileSync,mkdirSync,readdirSync,existsSync,renameSync} from 'node:fs'
import {join} from 'node:path'
import {createHash} from 'node:crypto'
import {gzipSync} from 'node:zlib'
import {execFileSync} from 'node:child_process'
import {gunzipSync} from 'node:zlib'
const [folder,out]=process.argv.slice(2)
const channel='stable',origin=process.argv[4]||'http://127.0.0.1:39141/'
if(origin!=='http://127.0.0.1:39141/'&&(!origin.startsWith('https://')||new URL(origin).origin+'/'!==origin))throw Error('Invalid origin')
if(JSON.parse(readFileSync('out/tester-release.json')).origin!==new URL(origin).origin)throw Error('Installer origin mismatch')
const version=readFileSync('Tester/Tester.csproj','utf8').match(/<Version>([0-9]+\.[0-9]+\.[0-9]+)<\/Version>/)?.[1]
const notes=readFileSync('Installer/release-notes.txt','utf8').trim()
if(!folder||!out||!version||!notes||notes.length>1500)throw Error('Missing release parameters')
const file=join(out,'stable.json')
if(existsSync(file)){
 const old=JSON.parse(Buffer.from(JSON.parse(readFileSync(file)).payload,'base64'))
 const previous=old.version.split('.').map(Number),next=version.split('.').map(Number)
 const diff=next.findIndex((n,i)=>n!==previous[i])
 if(diff<0||next[diff]<previous[diff])throw Error('Version must increase')
}
const hash=b=>createHash('sha256').update(b).digest('hex')
const files=[]
mkdirSync(join(out,'objects'),{recursive:true})
function walk(dir){
 for(const f of readdirSync(join(folder,dir),{withFileTypes:true}).sort((a,b)=>a.name.localeCompare(b.name))){
  const path=dir+f.name
  if(!/^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$/.test(f.name)||f.isSymbolicLink())throw Error(path)
  if(f.isDirectory()){walk(path+'/');continue}
  if(!f.isFile()||/\.(pdb|pem|pfx|key)$/i.test(path))throw Error(path)
  const data=readFileSync(join(folder,path)),sha256=hash(data)
  const object=join(out,'objects',sha256+'.bin')
  if(!existsSync(object))writeFileSync(object,gzipSync(data,{level:9}))
  else if(hash(gunzipSync(readFileSync(object)))!==sha256)throw Error('Corrupt object '+sha256)
  files.push({path,sha256,size:data.length})
 }
}
walk('')
if(!files.find(f=>f.path==='ByteBridge.exe'))throw Error('Not a published tester')
const payload=Buffer.from(JSON.stringify({channel,origin,version,notes,files}))
// Only sign the manifest. No persistent signing key or credentials in the feed.
writeFileSync('out/payload.json',payload)
execFileSync('cosign',['sign-blob','--yes','--bundle','out/bundle.json','out/payload.json'],{stdio:'inherit'})
const bundle=JSON.parse(readFileSync('out/bundle.json'))
writeFileSync(file+'.tmp',JSON.stringify({payload:payload.toString('base64'),bundle})+'\n')
renameSync(file+'.tmp',file)
console.log(channel,version,files.length,hash(payload))
