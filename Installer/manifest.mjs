import {readdirSync, writeFileSync} from "node:fs"
import {join,relative} from "node:path"
import {packageHardware} from '../HardwareSetup/package.mjs'
packageHardware('out/app')
const list=[]
function walk(folder){
  for(const entry of readdirSync(folder,{withFileTypes:true})){
    const p=join(folder,entry.name)
    if(entry.isDirectory()) walk(p)
    list.push((entry.isDirectory()?'RMDir':'Delete')+' "$INSTDIR\\'+relative('out/app',p).replaceAll('/','\\')+'"')
  }
}
walk('out/app')
writeFileSync('out/files.nsh',list.join('\n'))
