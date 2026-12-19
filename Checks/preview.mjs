import {readFileSync} from "node:fs"
import assert from "node:assert/strict"
import vm from "node:vm"
const code=readFileSync("Tester/ui/app.js","utf8")
const notebook=readFileSync("Tester/ui/laptop-ui.js","utf8")
const script=code.slice(code.indexOf("let previewGeneration"),code.indexOf("function receive(m)"))+
"function receive(m){ if(window.notebookMessage(m))return; switch(m.type){"+
code.slice(code.indexOf("case 'previewFrame':"),code.indexOf("case 'offer':offerUpdate"))+"}}; "+
"window.notebookMessage=(m)=>{if(!laptop)return false;switch(m.type){"+
notebook.slice(notebook.indexOf("case 'previewFrame':"),notebook.indexOf("case 'laptopStep':"))+"};return true}"
let acks=0,closes=0,frames=0
const target=()=>({hidden:true,width:0,height:0,getContext:()=>({clearRect(){},drawImage(){frames++}})})
const canvases={dxLive:target(),nbLive:target()}
const globals={FlowHUD:{frame(){},clear(){}},window:{},document:{hidden:false,body:{classList:{contains:()=>true}}},Blob,atob,send:(m)=>{assert.equal(m,'previewRead');acks++},createImageBitmap:async b=>({height:160,width:160,close(){closes++}}),state:"running",laptop:false,preparing:false,running:true,i:0,sequence:["gpu"],panel:{classList:{add(){}}},setText(){},$:id=>canvases[id]}
vm.createContext(globals)
vm.runInContext(script,globals)
for (const name of ["dxLive","nbLive"]) {
 await globals.presentPreview("Zm9v")
 const c=canvases[name]
 assert.equal(c.hidden,false)
 assert.equal(c.width,160)
 globals.clearPreview(c)
 assert.equal(c.width,0)
 assert.equal(c.hidden,true)
 globals.laptop=true
}
await globals.presentPreview("bad="+"%")
globals.document.hidden=true
await globals.presentPreview("Zm9v")
globals.document.hidden=false
const late=globals.presentPreview("Zm9v")
globals.clearPreview(canvases.nbLive)
await late
assert.equal(acks,5)
assert.equal(closes,3)
assert.equal(frames,2)
console.log("Pass: desktop + laptop, drop invalid/hidden frames, close images, release surfaces, acknowledge every packet")
