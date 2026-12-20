const {chromium}=require('playwright')
const assert=require('node:assert/strict')
;(async()=>{
 const b=await chromium.launch({executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']})
 try{
 const p=await b.newPage({viewport:{width:1080,height:685}})
 const failures=[]
 p.on('pageerror',e=>{failures.push(e.message);console.log(e.message)})
 p.setDefaultTimeout(4000)
 await p.addInitScript(()=>{
  window.actions=[]
  const host=window.chrome.webview=new EventTarget()
  window.notify=data=>host.dispatchEvent(new MessageEvent('message',{data}))
  host.postMessage=m=>window.actions.push(m)
 })
 const msg=m=>p.evaluate(m=>window.notify(m),m)
 await p.goto(process.env.TEST_UI)
 assert.equal(await p.evaluate(()=>window.actions[0].action),'ready')
 await msg({type:'init',build:'1.0.0'})
 await p.screenshot({path:'../beta.png'})
 await p.click('#start');await p.click('#go')
 const run=await p.evaluate(()=>window.actions.at(-1))
 assert(run.plan.flow99&&run.plan.seconds===600&&run.flowConsent)
 await msg({type:'identified',model:'GT 720M'})
 await msg({type:'sample',sample:{phase:'gpuWarmup',sec:5,temp:64,load:65},counters:{dxFlow99:1}})
 await msg({type:'preview',png:await p.evaluate(()=>document.createElement('canvas').toDataURL().split(',')[1])})
 await p.waitForSelector('#flowScene:visible')
 await msg({type:'sample',sample:{phase:'render',sec:356,temp:71,load:98},counters:{dxFlightVersion:1,dxFlow99:1,dxWarmupSec:56}})
 assert.equal(await p.innerText('#flowTime'),'05:00 / 10:00')
 assert.equal(await p.locator('#flightDepth canvas').count(),3)
 // The transparent pixels of a second image must erase the first ring.
 async function marker(x){
  const png=await p.evaluate(x=>{
   const c=document.createElement('canvas');c.width=c.height=64
   c.getContext('2d').fillRect(x,10,5,5)
   return c.toDataURL().split(',')[1]
  },x)
  await msg({type:'preview',png})
  await p.waitForFunction(x=>document.querySelector('#dxLive').getContext('2d').getImageData(x,10,1,1).data[3]===255,x)
 }
 await marker(7);await marker(45)
 assert.equal(await p.evaluate(()=>document.querySelector('#dxLive').getContext('2d').getImageData(7,10,1,1).data[3]),0)
 for(const [width,height] of [[1361,759],[1080,685],[800,650],[640,560]]){
  await p.setViewportSize({width,height})
  assert(await p.evaluate(()=>document.querySelector('#dxLive').getBoundingClientRect().bottom<=document.querySelector('#flowChart').getBoundingClientRect().top-4),'chart clearance '+width)
 }
 await p.keyboard.press('Escape')
 await msg({type:'done',report:{state:'diagnostic',results:{dx99LongestSec:598,dxObservedSec:600,dxErrors:0,renderWallSec:600,dxNoWorkSleepSec:30,dxBudgetSleepSec:20,dxProtectSleepSec:10,dxVerifierSleepSec:0}}})
 assert.match(await p.innerText('#status'),/не подтверждены/)
 assert.match(await p.innerText("#values"),/5,00%/)
 const reason='10 минут истекли во время сверки датчиков. Сверено пар кадров без ошибок — 905. Непрерывная нагрузка 99–100% не подтверждена.'
 await msg({type:'done',report:{state:'incomplete',reason,results:{dxFinishedOnHold:1,dxFrames:905,dxErrors:0}}})
 assert.equal(await p.innerText('#status'),reason)
 await p.click('#save')
 assert.equal(await p.evaluate(()=>window.actions.at(-1).action),'save')
 await p.click('#theme');await p.setViewportSize({width:800,height:650})
 await p.screenshot({path:'../betasmall.png'})
 assert.deepEqual(failures,[])
 console.log('Beta launch, warm-up, overlay, time, incomplete result, export passed')
 }finally{await b.close()}
})()
