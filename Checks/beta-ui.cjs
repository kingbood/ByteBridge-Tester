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
 assert.equal(await p.innerText('#cover h2'),'95–100%')
 for(const cancel of ['button','escape']){
  await p.click('#start')
  assert.match(await p.innerText('#consent'),/Полная подача.*3 секунды.*После прогрева.*600 секунд.*Фактическую загрузку измеряет датчик[\s\S]*0,2 секунды.*0,65 секунды.*защиты эксперимент прекратится/)
  assert.match(await p.innerText('#consent'),/до 100 °C.*105 °C/)
  assert.equal(await p.evaluate(()=>document.activeElement.id),'back')
  if(cancel==='button')await p.click('#back')
  else await p.keyboard.press('Escape')
  await p.waitForSelector('#consent',{state:'hidden'})
  assert.equal(await p.evaluate(()=>window.actions.filter(x=>x.action==='start').length),0)
 }
 await p.click('#start')
 await p.click('#go')
 assert(!await p.isVisible('#idleWarning'))
 await msg({type:'awakeUnavailable'})
 assert.match(await p.innerText('#flowIdleWarning'),/Экран может погаснуть/)
 const run=await p.evaluate(()=>window.actions.at(-1))
 assert(!('fullQueue' in run.plan)&&!('fullQueueConsent' in run))
 assert(run.plan.flow99&&run.plan.seconds===600&&run.plan.flowTenMinutes&&run.flowConsent&&!('singleApi' in run.plan))
 assert(await p.isVisible('#flowScene #dxLive.openingRing'))
 assert(await p.isVisible('#flowStop'))
 assert.equal(await p.textContent('#flowStats'),'')
 await msg({type:'flowReady'})
 assert.deepEqual(await p.evaluate(()=>window.actions.at(-1)),{action:'flowFullscreen',active:true})
 await msg({type:'pick',names:['GPU 1','GT 720M']})
 await p.click('#flowScene #choices button:nth-child(2)')
 assert.deepEqual(await p.evaluate(()=>window.actions.at(-1)),{action:'choose',index:1})
 await msg({type:'identified',model:'GT 720M'})
 assert.equal(await p.textContent('#flowModel'),'GT 720M')
 await p.screenshot({path:'../opening126.png'})
 await msg({type:'sample',sample:{phase:'gpuWarmup',sec:5,temp:64,load:65},counters:{dxFlow99:1}})
 assert(await p.isVisible('#flowScene #dxLive.openingRing'))
 assert.match(await p.innerText('#flowStats'),/64 °C/)
 await msg({type:'flowClose'})
 // Replay a ten-minute trace before reopening the overlay. Keep the early
 // extremes, the break in the load trace and both ends of the time axis.
 await p.evaluate(()=>{
  const c=document.getElementById('dxLive')
  for(let i=0;i*70<600000;i++)
   FlowHUD.sample(c,{phase:'render',sec:15+i*0.07,temp:i===301?88:70,load:i===302?42:i===602?null:99},{dxWarmupSec:15},1920,'GT 720M')
 })
 await msg({type:'sample',sample:{phase:'render',sec:615,temp:70,load:99},counters:{dxWarmupSec:15}})
 await msg({type:'preview',png:await p.evaluate(()=>document.createElement('canvas').toDataURL().split(',')[1])})
 await p.waitForSelector('#dxLive:not(.openingRing)')
 assert(!await p.isVisible('#flowScene'))
 await p.click('#flowExpand')
 await p.waitForSelector('#flowScene:visible')
 const line=await p.getAttribute('#flowUsageLine','d')
 assert.match(line,/^M0\.00 1\.00h0.*L35\.23 58\.00.*M.*L1000\.00 1\.00$/)
 assert.match(await p.getAttribute('#flowTempLine','d'),/L35\.12 12\.00/)
 await msg({type:'sample',sample:{phase:'render',sec:75,temp:71,load:98},counters:{dxFlightVersion:1,dxFlow99:1,dxTargetMin:95,dxWarmupSec:15}})
 assert.match(await p.innerText('#flowMode'),/DirectX 11 .*цель 95–100%/)
 assert.equal(await p.innerText('#flowTime'),'Этап 3/7 — DirectX 11 · 01:00 / 10:00')
 assert.equal(await p.locator('#flightDepth canvas').count(),3)
 assert.equal(await p.innerText('#flowPercent'),'10%')
 assert.equal(await p.textContent('#flowAxis span:last-child'),'10:00')
 for(const seconds of [120,300,599,600]){
  await msg({type:'sample',sample:{phase:'render',sec:seconds+15,temp:78,load:100},counters:{dxFlightVersion:2,dxFlow99:1,dxTargetMin:95,dxWarmupSec:15}})
  assert.equal(await p.innerText('#flowPercent'),Math.floor(seconds/6)+'%')
 }
 assert.equal(await p.innerText('#flowTime'),'Этап 3/7 — DirectX 11 · 10:00 / 10:00')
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
 assert.equal(await p.innerText('#flowRemaining'),'Осталось 00:00')
 const first={plan:{seconds:120},graphicsApi:'DirectX 11',state:'diagnostic',results:{dx99LongestSec:118,dxObservedSec:120,dxErrors:0,dxPairsVerified:1,renderWallSec:120,dxNoWorkSleepSec:6,dxBudgetSleepSec:4,dxProtectSleepSec:2,dxVerifierSleepSec:0}}
 await msg({type:'postCheck',temp:57})
 assert.match(await p.innerText('#status'),/Сверяем температуру после DirectX/)
 await msg({type:'nextApi',report:first})
 await msg({type:'memoryWait',ram:561,commit:5865,required:576,limit:20,sec:2})
 assert.match(await p.innerText('#status'),/OpenGL.*памяти/)
 assert.match(await p.innerText('#values'),/561.*576.*00:02.*00:20/)
 assert(await p.isVisible('#flowScene'))
 assert.equal(await p.textContent('#flowKind'),'Этап 4/7 — OpenGL')
 assert(await p.isVisible('#flowIdleWarning'))
 assert.match(await p.innerText('#flowState'),/памяти/)
 assert.equal(await p.textContent('#flowUsage'),'—')
 assert.equal(await p.evaluate(()=>document.querySelector('#dxLive').getContext('2d').getImageData(45,10,1,1).data[3]),255)
 await msg({type:'sample',sample:{phase:'render',sec:30,temp:71,load:98},counters:{dxFlightVersion:1,dxFlow99:1,dxTargetMin:95,glEngine:1,dxWarmupSec:15}})
 await marker(15)
 assert.equal(await p.innerText('#flowRemaining'),'Осталось 09:45')
 assert.doesNotMatch(await p.innerText('#flowStats'),/Ошибки сверки\s*0/)
 await msg({type:'sample',sample:{phase:'render',sec:30,temp:71,load:98},counters:{dxFlightVersion:1,dxFlow99:1,dxTargetMin:95,glEngine:1,dxWarmupSec:15,dxFrames:4,dxErrors:0}})
 assert.match(await p.innerText('#flowStats'),/Ошибки сверки\s*0/)
 assert(await p.evaluate(()=>window.actions.filter(x=>x.action==='flowFullscreen'&&!x.active).length===0))
 assert.match(await p.innerText('#flowMode'),/OpenGL .*цель 95–100%/)
 assert.equal(await p.innerText('#flowTime'),'Этап 4/7 — OpenGL · 00:15 / 10:00')
 await p.keyboard.press('Escape')
 assert(!await p.isVisible('#flowScene'))
 await msg({type:'done',report:{...first,openGl:{...first,graphicsApi:'OpenGL',results:{...first.results,dx99LongestSec:120}}}})
 assert(!await p.isVisible('#idleWarning'))
 assert(await p.getAttribute('#flowIdleWarning','hidden')!==null)
 assert.match(await p.innerText('#values'),/DirectX 11 .*не подтверждены[\s\S]*OpenGL .*все 2 минуты/)
 assert.match(await p.innerText("#values"),/5,00%/)
 assert.doesNotMatch(await p.innerText('#values'),/До прогрева/)
 assert.doesNotMatch(await p.innerText('#values'),/95–100%/)
 const ten={...first,plan:run.plan,results:{...first.results,dxTargetMin:95,dx95Sec:600,dx95LongestSec:600,dx99Sec:600,dx99LongestSec:600,renderWallSec:600,dxObservedSec:600}}
 await msg({type:'done',report:{...ten,openGl:{...ten,graphicsApi:'OpenGL'}}})
 assert.equal((await p.innerText('#values')).split('95–100% все 10 минут').length-1,2)
 for(const fields of [{dxObservedSec:599.99},{dx95LongestSec:599.99},{dxErrors:1},{renderWallSec:120},{...first.results}]){
  await msg({type:'done',report:{...ten,results:{...ten.results,...fields}}})
  assert.match(await p.innerText('#values'),/10 минут при 95–100% не подтверждены/)
 }
 const measured={...first.results,dxTargetMin:95,dx95Sec:120,dx95LongestSec:120,dx99Sec:94.39,dx99LongestSec:39.69,
  dxNoWorkSleepSec:0,dxBudgetSleepSec:0,dxProtectSleepSec:0}
 await msg({type:'done',report:{...first,results:measured,openGl:{...first,graphicsApi:'OpenGL',results:{
  ...measured,dx95Sec:8,dx95LongestSec:5.72,dx99Sec:6.25,dx99LongestSec:5.14,dxObservedSec:116.84,
  dxNoWorkSleepSec:55.05,dxBudgetSleepSec:52.84,dxProtectSleepSec:2.21}}}})
 const comparison=await p.innerText('#values')
 assert.match(comparison,/DirectX 11 · 95–100% все 2 минуты[\s\S]*95–100% подряд 120 с · всего 120 с[\s\S]*99–100% подряд 39,69 с · всего 94,39 с/)
 assert.match(comparison,/OpenGL · 2 минуты при 95–100% не подтверждены[\s\S]*95–100% подряд 5,72 с · всего 8 с[\s\S]*99–100% подряд 5,14 с · всего 6,25 с/)
 assert.match(comparison,/116,84 с из 120 с[\s\S]*ограничение 52,84 с · защита 2,21 с/)
 const continuous={...measured,dxGovernorVersion:17,dxUnpacedSec:120,dxSafetyLimitedSec:0,dxSafetyHeldSec:0,
  dxLoad:61,dx95Sec:0,dx95LongestSec:0,dx99Sec:0,dx99LongestSec:0}
 await msg({type:'done',report:{...first,results:continuous,openGl:{...first,graphicsApi:'OpenGL',results:{
  ...continuous,dxUnpacedSec:90,dxSafetyLimitedSec:24,dxSafetyHeldSec:6,dxObservedSec:113.5,
  dxNoWorkSleepSec:9,dxBudgetSleepSec:4,dxProtectSleepSec:5}}}})
 const grants=await p.innerText('#values')
 assert.match(grants,/DirectX 11 · 2 минуты при 95–100% не подтверждены[\s\S]*Средняя 61%[\s\S]*95–100% подряд 0 с[\s\S]*Подача без ограничений 120 с/)
 assert.match(grants,/OpenGL[\s\S]*Подача без ограничений 90 с[\s\S]*Защита · снижение 24 с · пауза 6 с[\s\S]*Ожидание с пустой очередью 9 с \(7,50%\)/)
 assert.doesNotMatch(grants,/Паузы тестера|все 2 минуты/)
 assert(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'results exceed viewport')
 await msg({type:'done',report:{...first,results:{...continuous,dxGovernorVersion:19,dxFullQueue:1,
  dxSensorWaits:1,dxSensorWaitSec:.025,dxObservedSec:119.8}}})
 assert.match(await p.innerText('#values'),/Ожидание свежих данных GPU · 25 мс/)
 const stopped='Резкий скачок температуры ядра GPU с 75 до 88 °C. Нагрузка снята.'
 await msg({type:'done',report:{...first,state:'incomplete',severity:'critical',reason:stopped,
  results:{...continuous,dxGovernorVersion:18,renderWallSec:31.79,dxObservedSec:31.53,dxUnpacedSec:29.91,
   dxSafetyLimitedSec:1.7,dxSafetyHeldSec:0,dxNoWorkSleepSec:.39,dx95Sec:29.09,dx95LongestSec:26.21}}})
 assert.equal(await p.innerText('#status'),'DirectX 11 · замер не завершён')
 const partial=await p.innerText('#values')
 assert(partial.includes(stopped))
 assert.match(partial,/Подача без ограничений 29,91 с[\s\S]*OpenGL не запущен/)
 assert.doesNotMatch(partial,/все 2 минуты/)
 for(const missing of [{dx95LongestSec:119.99},{dxObservedSec:119.99},{dxPairsVerified:0},{dxFinishedOnHold:1},{dxErrors:1},
    {dx95LongestSec:undefined,dx95Sec:undefined,dx99LongestSec:120,dx99RequestedSec:120}]){
  await msg({type:'done',report:{...first,results:{...measured,...missing}}})
  assert.match(await p.innerText('#values'),/2 минуты при 95–100% не подтверждены/)
 }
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
  plan:{seconds:120},graphicsApi:'OpenGL',state:'incomplete',reason:'120 с истекли во время сверки датчиков.',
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
  assert(!('fullQueue' in single.plan)&&!('fullQueueConsent' in single))
  assert(single.plan.flow99&&single.plan.seconds===600&&single.plan.flowTenMinutes&&single.flowConsent)
  assert(await p.isDisabled('#apiChoice'))
  await msg({type:'sample',sample:{phase:'render',sec:30,temp:71,load:98},counters:{
   dxFlightVersion:1,dxFlow99:1,dxWarmupSec:15,glEngine:singleApi==='OpenGL'?1:0}})
  await marker(15)
  await p.waitForSelector('#flowScene:visible')
  assert.equal(await p.innerText('#flowTime'),singleApi+' · 00:15 / 10:00')
  assert.equal(await p.textContent('#flowKind'),singleApi)
  assert.equal(await p.innerText('#flowSteps'),singleApi+' · 10 мин')
  for(const [duty,expected,extra] of [
   [1,'Непрерывная подача кадров'],[.95,'Защита ограничила подачу кадров'],[0,'Защитная пауза'],
   [0,'Пауза охлаждения',{gpuResting:1,gpuRestC:90}]
  ]){
   await msg({type:'sample',sample:{phase:'render',sec:30,temp:71,load:61,dispatch:{duty}},counters:{
    dxGovernorVersion:17,dxFlightVersion:1,dxFlow99:1,dxTargetMin:95,dxWarmupSec:15,glEngine:singleApi==='OpenGL'?1:0,...extra}})
   assert.equal(await p.textContent('#status'),expected)
   assert((await p.textContent('#flowState')).startsWith(expected))
   assert.match(await p.innerText('#flowStats'),/61%/)
  }
  await msg({type:'done',report:{...first,graphicsApi:singleApi}})
  assert.equal(await p.innerText('#status'),singleApi+' · замер завершён')
  const values=await p.innerText('#values')
  assert(values.startsWith(singleApi+' · ')&&!values.includes(singleApi==='OpenGL'?'DirectX':'OpenGL'))
  assert(await p.isEnabled('#apiChoice'))
  await p.click('#save')
  assert.equal(await p.evaluate(()=>window.actions.at(-1).action),'save')
 }
 for(const singleApi of ['OpenGL','DirectX 11','']){
  await p.selectOption('#apiChoice',singleApi)
  await p.click('#start')
  assert.match(await p.innerText('#go'),/запустить эксперимент/)
  await p.click('#go')
  const experiment=await p.evaluate(()=>window.actions.at(-1))
  assert.equal(experiment.plan.singleApi,singleApi||undefined)
  assert(!('fullQueue' in experiment.plan)&&!('fullQueueConsent' in experiment))
  assert(experiment.flowConsent&&experiment.consent&&experiment.plan.seconds===600&&experiment.plan.flowTenMinutes)
  const counters={...continuous,dxGovernorVersion:20,dxFullQueue:1,dxFlightVersion:2,dxFlow99:1,dxWarmupSec:15,glEngine:singleApi==='OpenGL'?1:0}
  Object.assign(counters,{gpuRestC:90,stopC:100,hotspotStopC:86,vramStopC:82,dxRestC:90,dxHotspotGuardC:81,dxMemoryGuardC:77})
  const sample={phase:'render',sec:30,temp:71,hotspot:73,memoryC:70,load:61,dispatch:{duty:1}}
  await msg({type:'sample',sample:{...sample,phase:'gpuWarmup',sec:5},counters})
  await marker(15)
  await p.waitForSelector('#flowScene:visible')
  assert.equal(await p.textContent('#status'),'Прогрев GPU')
  assert.equal(await p.textContent('#flowBrand'),'ByteBridge / Flow')
  assert(await p.isVisible('#ringMotes'))
  assert(!await p.isVisible('#flightDepth'))
  assert(await p.evaluate(()=>document.querySelector('#ringMotes').getContext('2d')
   .getImageData(0,0,960,540).data.some(x=>x>0)))
  assert.match(await p.innerText('#flowStats'),/Пауза \/ возврат/)
  await msg({type:'sample',sample,counters})
  assert.match(await p.innerText('#flowMode'),/Полная подача \(эксперимент\)/)
  const stats=await p.innerText('#flowStats')
  assert.match(stats,/71 °C \/ 90/)
  assert.match(stats,/73 °C \/ 81/)
  assert.match(stats,/70 °C \/ 77/)
  assert.doesNotMatch(stats,/Пауза|возврат|\/ 100/)
  await msg({type:'sample',sample:{...sample,temp:91},counters:{...counters,dxRestC:100,gpuRestC:100,gpuEmergencyC:105}})
  assert.match(await p.innerText('#flowStats'),/91 °C \/ 100[\s\S]*Аварийная отсечка\s*105 °C/)
  await msg({type:'sample',sample:{...sample,gpuCooling:true},counters:{...counters,gpuResting:1}})
  assert.equal(await p.textContent('#flowState'),'Защита остановила тест')
  assert.equal(await p.textContent('#status'),'Защита остановила тест')
  const report={...first,graphicsApi:singleApi||'DirectX 11',results:counters}
  if(!singleApi)report.openGl={...report,graphicsApi:'OpenGL',severity:'critical',state:'incomplete',reason:stopped}
  await msg({type:'done',report})
  const result=await p.innerText('#values')
  assert.equal(result.split('Полная подача (эксперимент)').length-1,singleApi?1:2)
  assert.match(result,/Средняя 61%/)
  assert.doesNotMatch(result,/все 2 минуты/)
  if(!singleApi)assert(result.includes(stopped))
 }
 await p.selectOption('#apiChoice','')
 assert.equal(await p.innerText('#start'),'Начать проверку')
 await p.click('#start');await p.click('#go')
 const transition={glProbeSec:3,glProbePassed:0,dxGovernorVersion:20,dxFullQueue:1,dxFlow99:1,dxTargetMin:95,
  glEngine:1,handoffGuardC:90,stopC:100,dxWarmupSec:2.79,glProbePairs:2,dxFrames:0}
 await msg({type:'nextApi',report:first})
 await msg({type:'sample',sample:{phase:'gpuWarmup',sec:2.79,temp:89,load:100},counters:transition})
 assert.equal(await p.textContent('#flowPhase'),'Проверка стабильности')
 assert.match(await p.innerText('#flowStats'),/89 °C \/ 90/)
 assert.doesNotMatch(await p.innerText('#flowStats'),/Пауза|возврат|\/ 100|FPS/)
 assert.match(await p.textContent('#flowTime'),/OpenGL · Стабильность 00:02/)
 const trip='Проверка стабильности OpenGL · GPU 91 °C, предел 90 °C. Нагрузка снята.'
 await msg({type:'done',report:{...ten,openGl:{graphicsApi:'OpenGL',state:'incomplete',reason:trip,results:transition}}})
 assert((await p.textContent('#status')).includes(trip))
 assert.match(await p.innerText('#values'),/Основной замер не начался/)
 await msg({type:'done',report:{...ten,openGl:{...ten,graphicsApi:'OpenGL',results:{...ten.results,
  glProbeSec:3,glProbePassed:1,dxWarmupSec:3.26}}}})
 assert.match(await p.innerText('#values'),/Проверка стабильности OpenGL · 3,26 с · вне замера/)
 assert.match(await p.innerText('#values'),/OpenGL · 99–100% все 10 минут/)
 for(const change of [{dx99Sec:599.8},{dx99LongestSec:428},{dxObservedSec:599.9},{dxErrors:1}]){
  await msg({type:'done',report:{...ten,openGl:{...ten,graphicsApi:'OpenGL',results:{...ten.results,
   glProbeSec:3,glProbePassed:1,dxWarmupSec:3.26,...change}}}})
  assert.doesNotMatch(await p.innerText('#values'),/OpenGL · 99–100% все/)
 }
 await p.click('#start');await p.click('#go')
 await p.click('#flowStop')
 assert.equal(await p.evaluate(()=>window.actions.at(-1).action),'cancel')
 await msg({type:'cancelled'})
 assert(!await p.isVisible('#flowScene'))
 await p.click('#start');await p.click('#go')
 await msg({type:'problem',reason:'Нет датчика'})
 assert(!await p.isVisible('#flowScene'))
 assert.equal(await p.textContent('#status'),'Нет датчика')
 await p.click('#theme');await p.setViewportSize({width:800,height:650})
 await p.screenshot({path:'../betasmall.png'})
 assert.deepEqual(failures,[])
 console.log('Beta launch, warm-up, overlay, time, incomplete result, export passed')
 }finally{await b.close()}
})()
