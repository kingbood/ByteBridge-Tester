// Invoke after the release driver verifies the signed stable feed.
// Keep same-origin downloads: the browser's download attribute carries the job key.
import {execFileSync} from 'node:child_process'
import {createHash} from 'node:crypto'
import {lstatSync,mkdtempSync,readFileSync,rmSync,writeFileSync} from 'node:fs'
import {tmpdir} from 'node:os'
import {join,resolve} from 'node:path'
import {pathToFileURL} from 'node:url'

const tester='kingbood/ByteBridge-Tester',pages='kingbood/ByteBridge'
const setup='ByteBridge-Setup.exe',info='tester-release.json',index='index.html',sums='tester-sha256.txt'
const paths=[setup,info,index,sums]
const hash=data=>createHash('sha256').update(data).digest('hex')
function requireThat(ok,message){if(!ok)throw Error(message)}
function number(version){
  requireThat(typeof version==='string'&&/^(?:0|[1-9]\d{0,7})(?:\.(?:0|[1-9]\d{0,7})){2}$/.test(version),'Invalid version')
  return version.split('.').map(Number)
}
function releaseAssets(release,version){
  number(version)
  requireThat(release.tag_name==='v'+version&&release.draft===false&&release.prerelease===false,'Expected latest stable release v'+version)
  return [setup,info].map(name=>{
    const files=release.assets.filter(asset=>asset.name===name)
    requireThat(files.length===1&&/^sha256:[0-9a-f]{64}$/.test(files[0].digest),'Missing release digest for '+name)
    return files[0].digest
  })
}
function metadata(files){
  const m=JSON.parse(files[info])
  number(m.version)
  requireThat(m.origin==='http://127.0.0.1:39141'&&m.sha256===hash(files[setup]),'Unexpected installer origin or checksum')
  return m.version
}
function links(source,from,to){
  // Replace only the installer links and their displayed versions. Other
  // numbers, including those in saved reports and examples, must be preserved.
  const markers=/(ByteBridge-Setup\.exe\?v=|Windows 10\/11 x64 · |Обновите тестер до версии |обновите тестер до )(\d+\.\d+\.\d+)/g
  let downloads=0,label=false
  const html=new TextDecoder('utf-8',{fatal:true,ignoreBOM:true}).decode(source)
  const updated=html.replace(markers,(_,prefix,value)=>{
    requireThat(value===from,'Unexpected version in '+prefix)
    if(prefix===setup+'?v=')downloads++
    if(prefix.startsWith('Windows '))label=true
    return prefix+to
  })
  requireThat(downloads>0&&label,'Missing installer links or version label')
  return Buffer.from(updated)
}
export function prepare(current,download,release,version){
  const digests=releaseAssets(release,version)
  for(const [i,name] of [setup,info].entries()){
    requireThat('sha256:'+hash(download[name])===digests[i],'GitHub release digest mismatch for '+name)
  }
  requireThat(metadata(download)===version,'Installer metadata version mismatch')
  const old=metadata(current),a=number(old),b=number(version)
  const first=a.findIndex((v,i)=>v!==b[i])
  requireThat(first===-1||a[first]<b[first],'Refusing downgrade from '+old)
  const files={[setup]:download[setup],[info]:download[info],[index]:links(current[index],old,version)}
  const seen=new Set()
  files[sums]=Buffer.from(current[sums].toString().replace(/^([a-f0-9]{64})  ([^\r\n]+)$/gm,(line,digest,name)=>{
    if(!Object.hasOwn(files,name))return line
    requireThat(!seen.has(name)&&hash(current[name])===digest,'Invalid existing checksum for '+name)
    seen.add(name)
    return hash(files[name])+'  '+name
  }))
  requireThat(seen.size===3,'Missing checksums in '+sums)
  if(old===version){
    requireThat(paths.every(name=>current[name].equals(files[name])),'Refusing to replace an existing release')
    return null
  }
  return files
}

function sync(dir,version,publish){
  const run=(cmd,args)=>execFileSync(cmd,args,{encoding:'utf8',timeout:180000}).trim()
  const git=(...args)=>run('git',['-C',dir,...args])
  const api=path=>JSON.parse(run('gh',['api','repos/'+path]))
  const latest=()=>api(tester+'/releases/latest')
  const head=git('rev-parse','HEAD')
  function checkSite(){
    requireThat(git('remote','get-url','--push','--all','origin')==='https://github.com/'+pages+'.git','Wrong Pages remote')
    requireThat(git('branch','--show-current')==='main'&&git('rev-parse','HEAD')===head&&!git('status','--porcelain'),'Expected clean Pages main checkout')
    requireThat(api(pages+'/branches/main').commit.sha===head,'Pages main changed. Update the checkout first.')
  }
  number(version)
  checkSite()
  const release=latest()
  const digests=releaseAssets(release,version)
  const read=name=>{
    const path=join(dir,name)
    requireThat(lstatSync(path).isFile(),'Expected regular file '+name)
    return readFileSync(path)
  }
  const current=Object.fromEntries(paths.map(name=>[name,read(name)]))
  const temp=mkdtempSync(join(tmpdir(),'bytebridge-pages-'))
  let files
  try{
    run('gh',['release','download','v'+version,'-R',tester,'-D',temp,'-p',setup,'-p',info])
    const download={[setup]:readFileSync(join(temp,setup)),[info]:readFileSync(join(temp,info))}
    files=prepare(current,download,release,version)
  }finally{rmSync(temp,{recursive:true,force:true})}
  if(!files)return console.log('Pages already matches verified release '+version)
  if(!publish)return console.log('Dry run passed for '+version+' — '+paths.join(', '))
  // Check again after the network round trip. A concurrent remote commit
  // after this point will cause a normal non-fast-forward push rejection.
  checkSite()
  const next=releaseAssets(latest(),version)
  requireThat(next.every((digest,i)=>digest===digests[i]),'Release changed while downloading')
  for(const name of paths)writeFileSync(join(dir,name),files[name])
  git('add','--',...paths)
  git('commit','--only','-m','Refresh verified ByteBridge installer '+version,'--',...paths)
  const commit=git('rev-parse','HEAD')
  requireThat(git('rev-parse',commit+'^')===head,'Unexpected Pages parent')
  git('-c','credential.helper=','-c','credential.helper=!gh auth git-credential','push','origin',commit+':refs/heads/main')
  console.log('Pushed Pages '+commit+' for '+version)
}
if(process.argv[1]&&pathToFileURL(process.argv[1]).href===import.meta.url){
  const [dir,version,flag,...extra]=process.argv.slice(2)
  requireThat(dir&&version&&(flag===undefined||flag==='--publish')&&!extra.length,
    'Usage: node Installer/sync-pages.mjs <pages-checkout> <version> [--publish]')
  sync(resolve(dir),version,flag==='--publish')
}
