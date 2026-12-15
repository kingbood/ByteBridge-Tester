// node Installer/publish-update.mjs stable out/app ../web/updates 0.11.0 http://127.0.0.1:39141/ "Notes"
import {readFileSync,writeFileSync,mkdirSync,readdirSync,existsSync,renameSync} from 'node:fs'
import {join,resolve} from 'node:path'
import {createHash,sign,createPublicKey} from 'node:crypto'
import {gzipSync} from 'node:zlib'
const [channel,folder,out,version,origin,notes]=process.argv.slice(2)
if(!['stable','dev'].includes(channel)||!/^\d+\.\d+\.\d+$/.test(version)||!notes||!process.env.BB_SIGN_KEY)throw Error('Missing channel, version, notes or BB_SIGN_KEY')
const key=readFileSync(process.env.BB_SIGN_KEY)
const pin=createPublicKey(key).export({format:'der',type:'spki'}).toString('base64')
if(!readFileSync('Core/Updates.cs','utf8').includes(pin))throw Error('Wrong release key')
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
  files.push({path,sha256,size:data.length})
 }
}
walk('')
if(!files.find(f=>f.path==='ByteBridge.exe'))throw Error('Not a published tester')
const payload=Buffer.from(JSON.stringify({channel,origin,version,notes,files}))
const signature=sign('sha256',payload,{key,dsaEncoding:'ieee-p1363'}).toString('base64')
const file=join(out,channel+'.json')
if(existsSync(file)){
 const old=JSON.parse(Buffer.from(JSON.parse(readFileSync(file)).payload,'base64'))
 if(old.version===version && hash(payload)!==hash(Buffer.from(JSON.stringify(old))))throw Error('Bump version for changed release')
}
writeFileSync(file+'.tmp',JSON.stringify({payload:payload.toString('base64'),signature})+'\n')
renameSync(file+'.tmp',file)
console.log(channel,version,files.length,hash(payload))
