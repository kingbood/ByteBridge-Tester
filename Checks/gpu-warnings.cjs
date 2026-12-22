'use strict'
// Exercise the actual WebView UI with synthetic counter snapshots only.
const assert=require('node:assert/strict')
const {chromium}=require('playwright')
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}: {})
 try{
  const p=await b.newPage({viewport:{width:1366,height:768},reducedMotion:'reduce'})
  const failures=[]
  p.on('pageerror',e=>failures.push(e.message))
  p.setDefaultTimeout(7500)
  await p.addInitScript(()=>{
   const bridge=window.chrome.webview=new EventTarget()
   window.calls=[]
   bridge.postMessage=m=>calls.push(m.action)
   window.packet=data=>bridge.dispatchEvent(new MessageEvent('message',{data}))
  })
  const msg=data=>p.evaluate(m=>packet(m),data)
  const text=id=>p.textContent('#'+id)
  const read=id=>p.innerText('#'+id)
  const png=await p.evaluate(()=>document.createElement('canvas').toDataURL().split(',')[1])
  await p.goto(process.env.TEST_UI||'http://127.0.0.1:3100/index.html')
  await p.waitForFunction(()=>window.calls[0]==='ready')
  await msg({type:'init',options:{gpu:[1200,1800]},levels:{gpu:[1200,2700,5400]},lowMemory:true})
  await p.click('#action')
    if(await p.isVisible('#gpuFull'))await p.click('#gpuFull')
  assert.doesNotMatch(await text('modeHint'),/доступна только ограниченная/)
  await p.check('input[name=testLevel][value="1"]')
  await p.check('#allowTest')
  await p.click('#dialogActions .primary')
  await msg({type:'identified',model:'GT 720M'})
  const point=(sec,fields,counters)=>msg({type:'sample',sample:{phase:'render',temp:78,mhz:840,load:100,sec,...fields},
   counters:{dualApi:1,apiDuration:600,apiSec:sec-360,dxFrames:50,dxErrors:0,dxFullQueue:1,stopC:100,...counters}})
  await point(360,{phase:'gpuRest',load:0,gpuTelemetryGap:true},{dxFullQueue:0,dxFrames:0})
  assert.equal(await text('flowHealth'),'Плановый отдых без нагрузки')
  assert.match(await text('flowWarnings'),/Задержка показаний датчиков/)
  await point(368,{},{})
  await msg({type:'preview',png})
  await p.waitForSelector('#flowScene:visible')
  assert.equal(await text('flowHealth'),'Ошибок не обнаружено')
  await point(368.5,{gpuTelemetryGap:true},{})
  assert.equal(await text('flowHealth'),'Задержка показаний датчиков')
  assert.equal(await text('flowUsage'),'100%')
  await point(368.7,{load:0},{})
  assert.equal(await text('flowUsage'),'0%')
  assert.doesNotMatch(await text('flowHealth'),/Задержка/)
  const notices=[
   [{load:null},{gpuLoadMissing:1},/Нет данных о загрузке/],
   [{mhz:null},{gpuClockMissing:1},/Нет данных о частоте/],
   [{},{gpuSensorDisagreement:1},/Расхождение/],
   [{mhz:514},{gpuPerformanceDrops:1},/Падение частоты/],
   [{},{gpuThrottleWarnings:1},/Контроль троттлинга неполный/],
   [{},{thermalFlags:1,gpuThrottleWarnings:1},/Обнаружен троттлинг/],
   [{},{gpuPowerLost:1},/питание от сети/],
   [{},{gpuTemperatureRecoveries:1,gpuTemperatureRetries:1},/восстановлен/]
  ]
  for(const [index,[fields,counters,pattern]] of notices.entries()){
   await point(369+index,fields,counters)
   assert.match(await text('flowHealth'),pattern)
   assert.equal(await p.getAttribute('#flowHealth','data-tone'),'throttle')
  }
  await p.click('#flowAdvanced')
  const counts={gpuPreflightErrors:1,computeErrors:2,integerErrors:1,vramErrors:3,vramInitialErrors:3,dxErrors:4}
  await point(392,{},{...counts,thermalFlags:1})
  assert.equal(await text('flowHealth'),'Обнаружены ошибки')
  assert.match(await text('flowWarnings'),/троттлинг/)
  assert.match(await text('flowStats'),/Ошибки11/)
  await point(971,{phase:'gpuWarmup'},{...counts,glRunning:1,dxFrames:0})
  assert.match(await text('flowMode'),/OpenGL/)
  await point(975,{},{...counts,glRunning:1,glErrors:5,apiSec:4,dxFrames:1})
  assert.match(await text('flowState'),/Ошибки кадров · 5/)
  assert.match(await text('flowStats'),/Ошибки16/)
  assert.match(await text('flowExtra'),/Ошибки DirectX 114.*Ошибки OpenGL5/)
  await point(976,{temp:null},{...counts,glRunning:1,glErrors:5})
  assert.equal(await text('flowHealth'),'Нет температуры GPU')
  assert.equal(await p.getAttribute('#flowHealth','data-tone'),'error')
  assert.deepEqual(await p.evaluate(()=>calls.filter(k=>['start','cancel'].includes(k))),['start'])
  const plan={kind:'gpu',seconds:1200,level:1,renderWidth:1920,gpuMode:2}
  const finish=(state,severity,results,errors=0)=>msg({type:'done',report:{plan,state,severity,errors,model:'GT 720M',
   reason:'Результат сверки',elapsed:1200,results:{dualApi:1,...results},samples:[{phase:'warmVram',sec:975,temp:71}]}})
  await finish('fault','critical',{...counts,glErrors:5,vramWarmErrors:0,thermalFlags:1},16)
  assert.match(await text('dialogTitle'),/Требуется диагностика/)
  assert.doesNotMatch(await read('content'),/Защитная остановка/)
  assert.match(await read('content'),/Предупреждения GPU/)
  assert.match(await text('flowOutcome'),/Обнаружены ошибки/)
  assert.equal(await p.locator('#steps .failed').count(),5)
  assert.equal(await p.locator('.passedLevel').count(),0)
  await finish('incomplete','review',{glRuleMismatch:1,glErrors:1},1)
  assert.match(await text('dialogTitle'),/Нужна диагностика/)
  assert.doesNotMatch(await read('content'),/приостановлена/)
  await finish('incomplete','incomplete',{gpuLoadMissing:17,glLoad:95,glErrors:0,gpuIncompleteStages:1})
  assert.match(await read('content'),/Пропуски замеров загрузки GPU/)
  assert.match(await read('content'),/DirectX 11 · в среднем нет замеров/)
  assert.match(await read('content'),/OpenGL · в среднем 95%/)
  assert.equal(await p.locator('.passedLevel').count(),0)
  await finish('incomplete','critical',{gpuProtectionStop:1,thermalFlags:1,dxErrors:2},2)
  assert.equal(await text('dialogTitle'),'Защитная остановка')
  assert.equal(await text('flowOutcome'),'Защитная остановка')
  assert.deepEqual(failures,[])
  console.log('GPU warning priorities, DX → GL error totals, missing evidence and protective outcomes passed')
 }finally{await b.close()}
})()
