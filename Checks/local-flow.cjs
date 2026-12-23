// Run with TEST_UI pointing at Tester/ui/index.html. Real worker PNGs can be
// supplied in FLOW_CAPTURE. Otherwise, check placement with a canvas fixture.
const {chromium}=require('playwright'), assert=require('node:assert/strict')
const fs=require('node:fs'),path=require('node:path')
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}:{} )
 try{
  const p=await b.newPage({viewport:{width:1364,height:716},reducedMotion:'reduce'})
  const errors=[]
  p.on('pageerror',e=>errors.push(e.message))
  await p.addInitScript(()=>{
    localStorage.setItem('bb.tester.presentation.v1','1')
    window.actions=[]
    const host=window.chrome.webview=new EventTarget()
    window.msg=data=>host.dispatchEvent(new MessageEvent('message',{data}))
    host.postMessage=m=>actions.push(m)
  })
  const msg=data=>p.evaluate(m=>window.msg(m),data)
  const init=async(extra={})=>{
    await p.goto(process.env.TEST_UI||'http://127.0.0.1:3100/index.html')
    await p.waitForFunction(()=>window.actions?.[0]?.action==='ready')
    await msg({type:'init',portable:true,elevated:false,lowMemory:true,maxCpuThreads:4,cpuProfiles:['auto','fpu','sse2','avx'],
      options:{gpu:[1200],cpu:[900],ram:[900],mb:[0],ssd:[60],hdd:[120]},levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],hdd:[900,3600,86400],mb:[300,1800,3600]},...extra})
  }
  await init()
  await p.click('#tabs [data-kind=cpu]')
  await msg({type:'headerDevices',data:{access:'denied',devices:[{cpu:true,name:'Intel Core i3-3217U'}]}})
  await p.click('#testMenu [data-test=cpu]')
  await p.click('#action')
  assert.match(await p.innerText('#content'),/PawnIO/)
  await p.click('#dialogActions .primary')
  assert.deepEqual(await p.evaluate(()=>actions.at(-1)),{action:'openStorageAdmin',kind:'cpu'})
  await init({hardwareSetup:true,cpuAccess:'denied'})
  await p.click('#tabs [data-kind=cpu]')
  await p.click('#testMenu [data-test=cpu]')
  await p.click('#action')
  assert.match(await p.innerText('#content'),/ByteBridge Hardware/)
  await p.click('#dialogActions .primary')
  assert.equal(await p.evaluate(()=>actions.at(-1).action),'installHardware')
  await msg({type:'hardwareSetup',ok:true})
  assert.match(await p.innerText('#content'),/Права администратора/)
  await init({hardwareService:true,hardwareSetup:true,cpuAccess:'open'})
  for(const kind of ['ram','ssd','hdd','cpu']){
   await p.click('#tabs [data-kind='+kind+']')
   assert.equal(await p.locator('#storageAdmin').count(),0)
  }
  assert.equal(await p.evaluate(()=>actions.some(m=>m.action==='start'||m.action==='installHardware')),false)
  await init({elevated:true,storageTab:'cpu'})
  assert.equal(await p.locator('#storageAdmin').count(),0)
  assert.equal(await p.evaluate(()=>actions.some(m=>m.action==='start')),false)
  await p.click('#action')
  await p.waitForSelector('#allowLocal')
  for(const id of ['dx','gl','dx12','auto']){
   await init()
   const name='GeForce GT 720M'
   await msg({type:'graphicsInventory',devices:[{key:'a'.repeat(64),name,mb:2048,dx12:true}]})
   await p.click('#testMenu [data-test='+id+']')
   await p.click('[data-sec="60"]')
   await p.selectOption('#deskSize','1920')
   await p.click('#action')
   assert.match(await p.innerText('#content'),/без регулирования/)
   assert.doesNotMatch(await p.innerText('#content'),/нагрузка снижается/)
   await p.check('#allowLocal')
   await p.click('#dialogActions .primary')
   const plan=await p.evaluate(()=>actions.filter(m=>m.action==='start').at(-1).plan)
   assert.equal(plan.gpuMode,3)
   assert.equal(plan.renderWidth,1920)
   assert.equal(plan.localGpu,id)
   const capture=process.env.FLOW_CAPTURE, key=id==='auto'?'dx12':id
   const d=capture?JSON.parse(fs.readFileSync(path.join(capture,key+'.json'))):null
   await msg({type:'identified',model:name})
   const s=d?.samples.find(s=>s.phase==='render')||{phase:'render',sec:7,temp:55,load:81}
   await msg({type:'sample',sample:s,counters:{dxFrames:1,dxErrors:0,dx12Available:key==='dx12'?1:0,dx12Checks:key==='dx12'?65536:0}})
   const png=capture?fs.readFileSync(path.join(capture,key+'.png')).toString('base64'):await p.evaluate(()=>{
     const c=document.createElement('canvas');c.getContext('2d').fillRect(50,50,20,20);return c.toDataURL().split(',')[1]})
   await msg({type:'preview',png})
   await p.waitForSelector('#dxLive:visible')
   assert.equal(await p.isVisible('#picture'),false)
   assert.equal(await p.isVisible('.scene-tools'),false)
   assert(await p.isVisible('#action'))
   assert(await p.evaluate(()=>document.querySelector('#dxLive').getContext('2d').getImageData(0,0,320,320).data.some(x=>x)))
   assert.equal(await p.evaluate(()=>actions.some(m=>m.action==='previewRead')),true)
   await p.click('#history')
   const note=await p.innerText('#insp-note')
   assert(note.includes(key==='gl'?'OpenGL':key==='dx12'?'DirectX 12':'DirectX 11'),note)
   assert.match(note,/цель 100%.*без регулирования/)
   await p.click('#exitInspector')
   if(d){
    await msg({type:'done',report:{...d,plan,facts:{},missing:[]}})
    await p.waitForSelector('dialog.report')
    assert.match(await p.innerText('#content'),/Средняя загрузка GPU/)
    if(d.results.dxLoadSamples)assert.match(await p.innerText('#content'),/Замеров при 100%/)
    assert.equal(await p.evaluate(()=>gpuNotices.list({gpuLoadZeroDrops:1,gpuFirstZeroSec:20,gpuPerformanceDrops:1,gpuFirstClockDropSec:23}).length),2)
   }else await msg({type:'cancelled'})
   await p.waitForSelector('#dxLive',{state:'hidden'})
   console.log(id+' checked')
  }
  assert.deepEqual(errors,[])
 }finally{await b.close()}
})().catch(e=>{console.error(e);process.exitCode=1})
