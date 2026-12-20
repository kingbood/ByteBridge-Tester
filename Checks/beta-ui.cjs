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
 assert(run.plan.flow99&&run.plan.seconds===120&&run.flowConsent&&!('singleApi' in run.plan))
 await msg({type:'identified',model:'GT 720M'})
 await msg({type:'sample',sample:{phase:'gpuWarmup',sec:5,temp:64,load:65},counters:{dxFlow99:1}})
 await msg({type:'preview',png:await p.evaluate(()=>document.createElement('canvas').toDataURL().split(',')[1])})
 await p.waitForSelector('#flowScene:visible')
 await msg({type:'sample',sample:{phase:'render',sec:75,temp:71,load:98},counters:{dxFlightVersion:1,dxFlow99:1,dxWarmupSec:15}})
 assert.equal(await p.innerText('#flowTime'),'1/2 · DirectX 11 · 01:00 / 02:00')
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
 const first={graphicsApi:'DirectX 11',state:'diagnostic',results:{dx99LongestSec:118,dxObservedSec:120,dxErrors:0,dxPairsVerified:1,renderWallSec:120,dxNoWorkSleepSec:6,dxBudgetSleepSec:4,dxProtectSleepSec:2,dxVerifierSleepSec:0}}
 await msg({type:'postCheck',temp:57})
 assert.match(await p.innerText('#status'),/Сверяем температуру после DirectX/)
 await msg({type:'nextApi',report:first})
 await msg({type:'cooldown',temp:65,sec:3,target:60})
 assert.match(await p.innerText('#values'),/60 °C/)
 assert.match(await p.innerText('#status'),/Охлаждение/)
 const between={type:'cooldown',temp:59,load:0,sec:27,target:60,reference:44,preferred:49}
 await msg(between)
 assert.match(await p.innerText('#values'),/DirectX было 44 °C.*до 49 °C/)
 await msg({...between,sec:55})
 assert.match(await p.innerText('#values'),/до 60 °C/)
 await msg({type:'sample',sample:{phase:'render',sec:30,temp:71,load:98},counters:{dxFlightVersion:1,dxFlow99:1,dxWarmupSec:15}})
 await marker(15)
 assert.equal(await p.innerText('#flowTime'),'2/2 · OpenGL · 00:15 / 02:00')
 await msg({type:'done',report:{...first,openGl:{...first,graphicsApi:'OpenGL',results:{...first.results,dx99LongestSec:120}}}})
 assert.match(await p.innerText('#values'),/DirectX 11 .*не подтверждены[\s\S]*OpenGL .*все 2 минуты/)
 assert.match(await p.innerText("#values"),/5,00%/)
 assert.doesNotMatch(await p.innerText('#values'),/До прогрева/)
 for(const [idleC,cooldownMismatch] of [[48,0],[59,1]]){
  await msg({type:'done',report:{...first,openGl:{...first,graphicsApi:'OpenGL',results:{
   ...first.results,idleC,cooldownReferenceC:44,cooldownIdleDeltaC:idleC-44,cooldownMismatch}}}})
  const values=await p.innerText('#values')
  assert(values.includes('DirectX 44 °C · OpenGL '+idleC+' °C'))
  assert.equal(values.includes('условия старта различались'),!!cooldownMismatch)
 }
 await msg({type:'done',report:{...first,openGl:{state:'incomplete',reason:'Отмена'}}})
 assert.match(await p.innerText('#values'),/DirectX 11[\s\S]*Отмена/)
 await msg({type:'done',report:{...first,results:{...first.results,dx99Sec:52.12,dx99LongestSec:38.71},openGl:{
  graphicsApi:'OpenGL',state:'incomplete',reason:'120 с истекли во время сверки датчиков.',
  results:{...first.results,renderSec:120.03,dxFinishedOnHold:1,dx99Sec:23.57,dx99LongestSec:11.45}}}})
 assert.match(await p.innerText('#values'),/38,71 с · всего 52,12 с[\s\S]*11,45 с · всего 23,57 с/)
 assert.match(await p.innerText('#status'),/OpenGL .*защитной паузы/)
 const spike='Резкий скачок температуры ядра GPU с 52 до 69 °C. Нагрузка снята.'
 await msg({type:'done',report:{state:'incomplete',reason:spike,results:{dxWarmupSec:3.42}}})
 assert.equal(await p.innerText('#status'),'Прогрев остановлен')
 assert.match(await p.innerText('#values'),/прогрев остановлен через 3,4 с[\s\S]*замер не начался[\s\S]*52 до 69 °C[\s\S]*OpenGL не запускался/)
 const reason='120 с истекли во время сверки датчиков.'
 await msg({type:'done',report:{state:'incomplete',reason,results:{dxFinishedOnHold:1,dxFrames:905,dxErrors:0}}})
 assert((await p.innerText('#values')).includes(reason))
 await p.click('#save')
 assert.equal(await p.evaluate(()=>window.actions.at(-1).action),'save')
 for(const singleApi of ['OpenGL','DirectX 11']){
  await p.selectOption('#apiChoice',singleApi)
  assert.equal(await p.innerText('#start'),'Запустить '+singleApi)
  await p.click('#start');await p.click('#go')
  const single=await p.evaluate(()=>window.actions.at(-1))
  assert.equal(single.plan.singleApi,singleApi)
  assert(single.plan.flow99&&single.plan.seconds===120&&single.flowConsent)
  assert(await p.isDisabled('#apiChoice'))
  if(singleApi==='OpenGL')await msg({type:'cooldown',temp:55,sec:3,target:60,load:2})
  await msg({type:'sample',sample:{phase:'render',sec:30,temp:71,load:98},counters:{
   dxFlightVersion:1,dxFlow99:1,dxWarmupSec:15,glEngine:singleApi==='OpenGL'?1:0}})
  await marker(15)
  await p.waitForSelector('#flowScene:visible')
  assert.equal(await p.innerText('#flowTime'),singleApi+' · 00:15 / 02:00')
  assert.equal(await p.textContent('#flowKind'),singleApi)
  assert.equal(await p.innerText('#flowSteps'),singleApi+' · 2 мин')
  await msg({type:'done',report:{...first,graphicsApi:singleApi}})
  assert.equal(await p.innerText('#status'),singleApi+' · замер завершён')
  const values=await p.innerText('#values')
  assert(values.startsWith(singleApi+' · ')&&!values.includes(singleApi==='OpenGL'?'DirectX':'OpenGL'))
  assert(await p.isEnabled('#apiChoice'))
  await p.click('#save')
  assert.equal(await p.evaluate(()=>window.actions.at(-1).action),'save')
 }
 await p.selectOption('#apiChoice','')
 assert.equal(await p.innerText('#start'),'Запустить оба теста')
 await p.click('#theme');await p.setViewportSize({width:800,height:650})
 await p.screenshot({path:'../betasmall.png'})
 assert.deepEqual(failures,[])
 console.log('Beta launch, warm-up, overlay, time, incomplete result, export passed')
 }finally{await b.close()}
})()
