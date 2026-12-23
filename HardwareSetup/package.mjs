import {execFileSync} from 'node:child_process'
import {createHash} from 'node:crypto'
import {copyFileSync,mkdirSync,readFileSync,readdirSync,writeFileSync} from 'node:fs'
import {join,resolve} from 'node:path'
import {fileURLToPath,pathToFileURL} from 'node:url'

export function packageHardware(folder){
  const project=fileURLToPath(new URL('.',import.meta.url))
  const build=join(project,'obj','package')
  mkdirSync(build,{recursive:true})
  const required=['ByteBridge.exe','ByteBridge.deps.json','ByteBridge.runtimeconfig.json','Core.dll','ByteBridge.dll','coreclr.dll']
  const files=readdirSync(folder,{withFileTypes:true}).filter(f=>f.isFile()&&
    (required.includes(f.name)||/\.dll$/i.test(f.name))).map(f=>f.name).sort()
  if(!required.every(f=>files.includes(f)))throw Error('Incomplete Windows publish')
  const manifest=join(build,'hardware-files.txt')
  writeFileSync(manifest,files.map(name=>{
    if(!/^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$/.test(name))throw Error('Unexpected service filename')
    const data=readFileSync(join(folder,name))
    return [name,data.length,createHash('sha256').update(data).digest('hex')].join(' ')
  }).join('\n'))
  const run=(...args)=>execFileSync('dotnet',args,{cwd:project,stdio:'inherit'})
  run('restore','--locked-mode')
  run('build','--no-restore','-c','Release','-o',build,'-p:HardwareFiles='+manifest)
  const exe='ByteBridgeHardwareSetup.exe'
  copyFileSync(join(build,exe),join(folder,exe))
  console.log('Packaged '+exe+' with '+files.length+' verified files')
}
if(process.argv[1]&&pathToFileURL(process.argv[1]).href===import.meta.url){
  if(!process.argv[2])throw Error('Expected published application directory')
  packageHardware(resolve(process.argv[2]))
}
