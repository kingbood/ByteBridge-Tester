const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}:{})
 try{
  const p=await b.newPage({viewport:{width:1010,height:710},reducedMotion:'reduce'})
  const failures=[]
  p.setDefaultTimeout(15000)
  p.on('pageerror',e=>failures.push(e.message))
  await p.addInitScript(()=>{
   localStorage.setItem('bb.tester.presentation.v1','1')
   window.actions=[]
   const host=window.chrome.webview=new EventTarget()
   window.dispatchNative=data=>host.dispatchEvent(new MessageEvent('message',{data}))
   host.postMessage=m=>window.actions.push(m)
  })
  const msg=data=>p.evaluate(m=>window.dispatchNative(m),data)
  const init=async(extra={})=>{
   await p.goto(url)
   await p.waitForFunction(()=>window.actions?.[0]?.action==='ready')
   await msg({type:'init',notebookDetected:true,options:{gpu:[1200,1800]},levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],hdd:[900,3600,86400],mb:[300,1800,3600]},lowMemory:true,...extra})
  }
  const action=()=>p.evaluate(()=>window.actions.at(-1))
  const options=id=>p.locator(id+' option:enabled').evaluateAll(nodes=>nodes.map(el=>Number(el.value)))
  const approve=async(online=false)=>{
   await p.check('#allowTest')
   if(online)await p.check('#allowSend')
   await p.click('#dialogActions .primary')
  }
  const plan={kind:'gpu',seconds:1200,level:1,gpuMode:2,renderWidth:640}
  await init({kind:'gpu',buyer:true,online:true,pages:true,listing:'test',sellerPlan:plan})
  assert.equal(await p.locator('#gpuSize').count(),0)
  assert.match(await p.innerText('.fixedLevel'),/640 × 360/)
  await approve(true)
  assert.deepEqual((await action()).plan,plan)
  await init({resumeKind:'gpu',progress:[{at:540,plan,dxWarmupSec:30}]})
  assert.equal(await p.inputValue('#gpuSize'),'640')
  assert.deepEqual(await options('#gpuSize'),[1920,2560,3840])
  assert.match(await p.innerText('#resumeInfo'),/20:30/)
  await approve()
  assert.deepEqual((await action()).plan,plan)
  await init({kind:'gpu'})
  assert.equal(await p.inputValue('#gpuSize'),'1920')
  await p.check('input[name=testLevel][value="1"]')
  await p.selectOption('#gpuSize','2560')
  await approve()
  assert.deepEqual((await action()).plan,{...plan,renderWidth:2560,gpuMode:1})
  const sample=(phase,sec)=>({phase,sec,temp:58,load:74})
  await msg({type:'sample',sample:sample('gpuWarmup',390),counters:{dxWarmupSec:30}})
  assert.match(await p.innerText('.step.live'),/Прогрев/)
  assert.match(await p.innerText('#sceneStatus'),/вне зачёта/)
  assert.equal(await p.locator('body.dxScene').count(),0)
  assert.equal(await p.innerText('#percent'),'30%')
  await msg({type:'sample',sample:sample('render',421),counters:{dxWarmupSec:60}})
  assert.match(await p.innerText('.step.live'),/DirectX 11/)
  assert.match(await p.innerText('#sceneInfo'),/21:00/)
  assert.doesNotMatch(await p.innerText('.step.live'),/00:31/)
  const evidence=await p.evaluate(()=>{
   const results={gpuProof:1,gpuShared:0,dxMode:2,dxProfileSec:480,dxProfileLongestSec:60,dxObservedSec:540,
    vramInitialRounds:12,vramWarmRounds:12,vramPatterns:12,vramHostWords:8,vramErrors:0,
    vramBufferMiB:1024,vramCheckedMiB:1024,vramTotalMiB:2048,
    dxFrames:60,sceneFrames:120,dxWidth:2560,dxHeight:1440,dxErrors:0,dxPixels:60*2560*1440,dxActiveSec:400,
    gfxVersion:1,gfxIterations:96,gfxPairs:200,gfxFps:13.33,gfxErrors:0,gfxSec:30}
   return [{},{dxProfileLongestSec:59},{sceneFrames:122},{gfxSec:33.1},{vramCheckedMiB:700},{vramErrors:1}].map(patch=>{
    const stages=stageEvidence({state:'completed',plan:{kind:'gpu',seconds:1200},results:{...results,...patch}})
    return [stages[1].ok,stages[3].ok,stages[6].ok]
   })
  })
  assert.deepEqual(evidence,[[true,true,true],[true,false,true],[true,false,true],[true,true,false],[false,true,true],[false,true,true]])
  const info={maker:'ASUS',model:'X550CC',batteries:[],online:true,disk:'ssd'}
  for(const resume of [false,true]){
   await init()
   await p.click('#notebook')
   const cycle=resume?{at:540,index:4,level:1,disk:'ssd',mode:2,manual:{},renderWidth:640,dxWarmupSec:60}:null
   await msg({type:'laptopInfo',info,cycle})
   await msg({type:'gpuModes',name:'GT 720M',blocks:[null,null,'Нет данных']})
   assert.equal(await p.isDisabled('#nbSize'),resume)
   assert.equal(await p.inputValue('#nbSize'),resume?'640':'1920')
   if(!resume){
    assert.deepEqual(await options('#nbSize'),[1920,2560,3840])
    await p.selectOption('#nbSize','3840')
    await p.selectOption('#nbLevel','1')
   }else assert.match(await p.innerText('#nbKept'),/21:00/)
   await p.selectOption('#nb-charger','ok')
   await p.check('#nbConsent')
   await p.click('#nbStart')
   const request=await action()
   assert.equal(request.action,'laptop')
   assert.equal(request.resume,resume)
   assert.equal(request.renderWidth,resume?640:3840)
   await msg({type:'laptopStep',index:4,plan:{...plan,renderWidth:request.renderWidth},at:resume?540:0,dxWarmupSec:resume?60:0})
   if(!resume){
    await msg({type:'laptopSample',sample:sample('gpuWarmup',370),dxWarmupSec:10})
    assert.match(await p.innerText('#nbPhase'),/Прогрев/)
   }
   await msg({type:'laptopSample',sample:sample('render',560),dxWarmupSec:60,sceneFps:18})
   assert.match(await p.innerText('#nbPhase'),/18 FPS/)
   assert.match(await p.innerText('#nbStatus'),resume?/21:00/:/32:00/)
  }
  assert.deepEqual(failures,[])
  console.log('GPU UI passed: seller, locked buyer, notebook, checkpoint, separate warm-up and measured time')
 }finally{await b.close()}
})()
