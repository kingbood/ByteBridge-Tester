const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}:{})
 try{
  const p=await b.newPage({viewport:{width:980,height:680},reducedMotion:'reduce'})
  const failures=[]
  p.setDefaultTimeout(20000)
  p.on('pageerror',e=>failures.push(e.message))
  await p.addInitScript(()=>{
   localStorage.setItem('bb.tester.presentation.v1','1')
   window.actions=[]
   const host=window.chrome.webview=new EventTarget()
   window.dispatchNative=data=>host.dispatchEvent(new MessageEvent('message',{data}))
   host.postMessage=m=>window.actions.push(m)
  })
  const msg=data=>p.evaluate(m=>window.dispatchNative(m),data)
  const init=async extra=>{
   await p.goto(url)
   await p.waitForFunction(()=>window.actions?.[0]?.action==='ready')
   await msg({type:'init',options:{gpu:[1200,1800],cpu:[900]},levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400]},lowMemory:true,portable:true,flow99:true,...extra})
  }
  await init({flow99:false})
  assert.equal(await p.inputValue('#duration'),'level2')
  await init({portable:false,flow99:false,flowOption:true,history:true})
  if(await p.isVisible('#testMenu [data-test=full]'))await p.click('#testMenu [data-test=full]')
  await p.click('#action')
    if(await p.isVisible('#gpuFull'))await p.click('#gpuFull')
  assert.equal(await p.locator('#useFlow99').count(),0)
  await p.check('input[name=testLevel][value="1"]')
  assert.doesNotMatch(await p.innerText('#content'),/Flow 99|только JSON без паспорта/)
  assert.match(await p.innerText('#gpuHint'),/DirectX 11 10 мин.*OpenGL 10 мин/)
  await p.check('#saveHistory')
  await p.check('#allowTest')
  await p.click('#dialogActions .primary')
  const launch=await p.evaluate(()=>window.actions.at(-1))
  assert(!('flowConsent' in launch) && !('flow99' in launch.plan) && launch.archive && launch.plan.seconds===1200)
  await init({notebookDetected:true})
  await p.click('#tabs [data-kind=cpu]')
  assert.equal(await p.inputValue('#duration'),'level2')
  await p.click('#tabs [data-kind=gpu]')
  if(await p.isVisible('#testMenu [data-test=full]'))await p.click('#testMenu [data-test=full]')
  assert.equal(await p.inputValue('#duration'),'level1')
  await p.click('#action')
    if(await p.isVisible('#gpuFull'))await p.click('#gpuFull')
  await p.click('#dialogActions .primary')
  assert.equal(await p.inputValue('#gpuSize'),'1920')
  assert.match(await p.innerText('#modeHint'),/10 минут.*99–100%.*остановится/)
  assert.match(await p.innerText('#levelHint'),/без паспорта/)
  const approval='#dialogActions .primary'
  assert(await p.isDisabled(approval))
  await p.check('#allowTest')
  await p.check('input[name=testLevel][value="2"]')
  assert.doesNotMatch(await p.innerText('#modeHint'),/99–100%/)
  assert(await p.isDisabled(approval))
  await p.check('input[name=testLevel][value="1"]')
  await p.selectOption('#gpuSize','2560')
  assert.match(await p.innerText('#modeHint'),/99–100%/)
  await p.check('#allowTest')
  await p.click(approval)
  const plan=await p.evaluate(()=>window.actions.at(-1).plan)
  assert.deepEqual(plan,{kind:'gpu',seconds:1200,level:1,gpuMode:1,renderWidth:2560})
  await msg({type:'identified',model:'GT 720M'})
  await msg({type:'gpuSelected',mode:2,flow99:true})
  const sample={phase:'render',sec:462,temp:62,load:98,mhz:740}
  const results={dxFlow99:1,dxMode:2,dxLoad:98.52,dxLoadPeak:100,dx99RequestedSec:600,dxObservedSec:600,dx99Sec:599.99,dx99LongestSec:497.99,dxCoolingSamples:1}
  await msg({type:'sample',sample,counters:{dxFlow99:1}})
  assert.match(await p.innerText('#flowStats'),/98%/)
  await p.click('#history')
  assert.match(await p.innerText('#insp-note'),/цель 100%/)
  await msg({type:'done',report:{model:'GT 720M',state:'diagnostic',plan:{...plan,gpuMode:2},elapsed:1240,samples:[sample],reason:'Диагностика завершена',results}})
  assert.match(await p.innerText('#dialogTitle'),/Диагностика видеокарты/i)
  const body=await p.innerText('#content')
  assert.match(body,/Средняя загрузка 98,52% · максимум 100%/)
  assert.match(body,/суммарно 09:59 из 10:00 · подряд до 08:17/)
  assert.doesNotMatch(body,/70–85%|Коротких попыток|нагрузка подтверждена/)
  assert.equal(await p.locator('#content .passedLevel').count(),0)
  const summaries=await p.evaluate(({plan,results})=>[
    {dx99Sec:600,dx99LongestSec:600},
    {dx99Sec:0,dx99LongestSec:0},
    {dx99Sec:0,dx99LongestSec:600},
    {dxObservedSec:0},
    {dx99Sec:undefined,dx99LongestSec:undefined},
  ].map(patch=>gpuEvidence({plan,state:'diagnostic',results:{...results,...patch}})),{plan,results})
  assert.match(summaries[0],/суммарно 10:00 из 10:00 · подряд до 10:00/)
  assert.match(summaries[1],/суммарно 00:00 из 10:00 · подряд до 00:00/)
  for(const s of summaries.slice(2))assert.match(s,/Нет достоверных данных/)
  assert.deepEqual(failures,[])
  console.log('Flow 99 diagnostic level, consent, live load, graph target, interrupted and complete measurements passed')
 }finally{await b.close()}
})()
