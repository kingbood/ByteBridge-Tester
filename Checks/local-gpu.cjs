const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const cpuCores = ['tested','tested','tested','tested'].map((state,i)=>({state,group:0,number:i,physical:Math.floor(i/2),efficiencyClass:0,sec:1.75,errors:0,batches:2000}));
const perCore={cpuCoreAvailable:1,cpuCoreComplete:1,cpuLogicalTested:4,cpuLogicalTotal:4,cpuLogicalSkipped:0,cpuPhysicalTested:2,cpuPhysicalTotal:2,cpuCoreErrors:0,cpuCoreSec:7,cpuCoreBatches:8000};
const cpuMeasurements=(id,variant)=>({
  activeSec:54.1,stressLoad:93.47,
  ...({
    cores:perCore,
    cache:variant?{cacheKiBPerWorker:128,cpuCacheLevel:2,cpuCacheL2Checks:2}:{cacheKiBPerWorker:256,cpuBufferSweeps:101},
    memory:{cpuMixedMiB:64,cpuMixedChecks:12},
    maximum:{cpuPeakWorkers:4},
    variable:{cpuLowBatches:101,cpuHighBatches:247,cpuPeakWorkers:4},
    vector:variant?{cpuSse2Checks:29001}:{cpuAvxChecks:1190},
    benchmark:{sha256MiBs:127.5}
  })[id]
});
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}:{})
 try{
  const p=await b.newPage({viewport:{width:1010,height:710},reducedMotion:'reduce'})
  const failures=[]
  p.setDefaultTimeout(15000)
  p.on("pageerror",e=>{console.error(e);failures.push(e.message)})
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
   await msg({type:'init',notebookDetected:true,maxCpuThreads:4,cpuProfiles:["auto","fpu","sse2","avx"],options:{gpu:[1200,1800],cpu:[900,120,300,600],ram:[900,300,600],mb:[0],ssd:[60],hdd:[120]},levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],hdd:[900,3600,86400],mb:[300,1800,3600]},lowMemory:true,...extra})
  }
  const action=()=>p.evaluate(()=>window.actions.at(-1))
  await init({portable:true})
  const cards=[{key:'a'.repeat(64),name:'GT 720M',mb:2048,dx12:true,vulkan:false,ray:false},
    {key:'b'.repeat(64),name:'Second adapter',mb:8192,dx12:true,vulkan:true,ray:true},
    {key:'c'.repeat(64),name:'Legacy adapter',mb:1024,dx12:false,vulkan:false,ray:false}]
  const menuCount=id=>p.locator('#testMenu [data-test="'+id+'"]').count()
  await msg({type:'graphicsInventory',devices:cards})
  assert.equal(await menuCount('rt'),0)
  assert.equal(await menuCount('vulkan'),0)
  assert.equal(await menuCount('dx12'),1)
  await p.selectOption('#gpuDevice','1')
  assert.equal(await menuCount('rt'),1)
  assert.equal(await menuCount('vulkan'),1)
  await p.click('#testMenu [data-test=rt]')
  await p.selectOption('#gpuDevice','2')
  assert.equal(await menuCount('rt'),0)
  assert.equal(await menuCount('dx12'),0)
  assert.match(await p.innerText('#testName'),/автоматически/i)
  await p.selectOption('#gpuDevice','1')
  await p.click('#testMenu [data-test=rt]')
  await p.click('#action')
  await p.check('#allowLocal')
  await p.click('#dialogActions .primary')
  assert.equal((await action()).graphicsKey,cards[1].key)
  assert.equal((await action()).plan.localGpu,'rt')
  assert.equal((await action()).plan.renderWidth,0)
  await init({portable:true})
  await p.click('#tabs [data-kind=ram]')
  await p.click('#bootRam')
  await msg({type:'bootRamFiles',scan:false,reports:[{id:'beef0123456789ab',state:'completed',availablePages:1048576,
    targetPages:943616,allocatedPages:943300,verifiedPages:943300,fullPages:943300,patternsCompleted:12,errors:0}]})
  await p.waitForSelector('#saveBootCard:enabled')
  assert.match(await p.getAttribute('#bootCard','aria-label'),/Все 12 шаблонов/)
  assert.equal(await p.locator('#passportSell').count(),0)
  await p.click('#saveBootCard')
  assert.equal((await action()).action,'saveBootPassport')
  await p.keyboard.press('Escape')
  await p.evaluate(()=>localStorage.removeItem('bb.local.diagnostics.v1'))
  await p.setViewportSize({width:1028,height:602})
  await init({portable:true,build:'1.6.49'})
  await msg({type:"headerStats",cpu:43.1,ram:82.2,gpu:9,used:3368,total:4096})
  await msg({type:"headerDevices",data:{devices:[
   {cpu:true,name:"Intel Core i3-3217U",temp:58,volts:.821,watts:7.48,mhz:832},
   {cpu:false,name:"Intel HD Graphics 4000",id:'intel',temp:41},
   {cpu:false,name:"NVIDIA GeForce GT 720M",id:'nv',temp:53,volts:.925,load:10,mhz:162,used:101,total:2048}]}})
  assert.equal(await p.textContent("#meterCpu .m-load strong"),"43")
  assert.equal(await p.locator('header #builder').count(),0)
  assert.equal(await p.getAttribute('#systemInfo','aria-label'),'Мой компьютер')
  await p.click('#meterGpu button')
  assert.match(await p.innerText('#meterGpu'),/Intel/)
  await p.click('#meterGpu button')
  assert.match(await p.innerText('#meterGpu'),/NVIDIA/)
  await p.evaluate(()=>document.fonts.ready);await p.screenshot({path:'../gpu4.png'})
  assert.equal(await p.isVisible('#steps'),false)
  for(const width of [800,960,1028,1100,1192,1366,1440,1920]){
   await p.setViewportSize({width,height:width>1100?768:602})
   const sizes=await p.evaluate(()=>Array.from(document.querySelectorAll('.meterReadings')).map(e=>[e.clientWidth,e.scrollWidth]))
   console.log(width,JSON.stringify(sizes));assert(sizes.every(([w,needed])=>needed<=w+1))
   if(width===1366)await p.screenshot({path:'../wide4.png'})
  }
  await p.setViewportSize({width:1028,height:602})
  assert.match(await p.innerText('#safety'),/вручную/)
  await p.click('#openGuide')
  assert.deepEqual(await action(),{action:'market',route:'guide'})
  await p.click('#deskScenario')
  assert(await p.locator('dialog[open]').count())
  await p.keyboard.press('Escape')
  await p.click('#testMenu [data-test=full]')
  assert(await p.isVisible('#duration'))
  await p.click('#tabs [data-kind=cpu]')
  assert.match(await p.innerText('#testName'),/Процессор/i)
  assert.equal(await p.isVisible('#mode'),false)
  assert.equal(await p.locator('#tabs [data-kind]').count(),6)
  assert.equal(await p.locator('#tabs [data-test]').count(),0)
  assert.equal(await p.isVisible('#notebook'),true)
  await p.click('#notebook')
  assert.equal(await p.isVisible('#testMenu'),false)
  await msg({type:'gpuModes',name:'GT 720M',blocks:[null,null,null]})
  await p.click('#tabs [data-kind=cpu]')
  await p.screenshot({path:'../cpu4.png'})
  await p.click('#testMenu [data-test=cache]')
  for(const [width,height] of [[800,610],[1366,724],[1920,1080],[1028,602]]){
   await p.setViewportSize({width,height})
   await p.waitForTimeout(100)
   const bounds=await p.evaluate(()=>{
    const box=id=>document.getElementById(id).getBoundingClientRect()
    const menu=document.getElementById('testMenu')
    return [menu.querySelectorAll('[data-test]').length===11,menu.scrollWidth<=menu.clientWidth+1,
      box('action').bottom<=innerHeight+1,box('testName').top>=0,
      box('cacheSize').right<=box('testSetup').right+1,box('testMenu').bottom<=innerHeight+1]
   })
   assert(bounds.every(Boolean),'CPU '+width+'×'+height+' '+JSON.stringify(bounds))
  }
  for(const [kind,id,ramUnit] of [['cpu','cpu'],['cpu','vector'],['cpu','integer'],['cpu','fpu'],['cpu','cache'],['cpu','cache','L2'],['cpu','memory'],['cpu','vector','sse2'],['cpu','cores'],['cpu','variable'],['cpu','maximum'],['cpu','benchmark'],['ram','ram','time'],['ram','ram','auto'],['ram','ram','percent'],['ram','ram','mib'],['ssd','random'],['hdd','random'],['ssd','smart'],['hdd','smart'],['ssd','sample'],['hdd','sequential'],['mb','board'],['mb','observe']]){
   await p.click('#tabs [data-kind='+kind+']')
   await p.click('#testMenu [data-test=full]')
   assert(await p.isVisible('#duration'))
   await p.click('#testMenu [data-test='+id+']')
   if(id==='cache'){
     assert.deepEqual(await p.locator('#cacheSize option').evaluateAll(nodes=>nodes.map(n=>n.value)),['L1','L2','L3','16','256','2048'])
     await p.selectOption('#cacheSize',ramUnit||'256')
     await p.selectOption('#operandMode','fixed')
     await msg({type:"headerStats",cpu:43.1,ram:82.2,gpu:9,used:3368,total:4096})
     await msg({type:"headerDevices",data:{devices:[
       {cpu:true,name:"Intel Core i3-3217U",temp:58,volts:.821,watts:7.48,mhz:832},
       {cpu:false,name:"NVIDIA GeForce GT 720M",id:'nv',temp:53,volts:.925,load:10,mhz:162,used:101,total:2048}]}})
     await p.screenshot({path:'../cache4.png'})
     const button=await p.locator('#action').boundingBox()
     assert(button.y+button.height<=602)
   }
   if(id==='memory')await p.selectOption('#mixSize','256')
   if(id==='vector'){
    assert.deepEqual(await p.locator('#partProfile option').evaluateAll(nodes=>nodes.map(n=>n.value)),['fpu','sse2','avx'])
    await p.selectOption('#partThreads','2')
    await p.selectOption('#partProfile',ramUnit||'avx')
   }
   if(id==='cores')assert.equal(await p.locator('#partThreads').count(),0)
   if(['maximum','variable','benchmark'].includes(id))await p.selectOption('#partThreads','4')
   if(id==='ram'){
    assert.equal(await p.locator('#ramThreads option').count(),5)
    if(ramUnit==='time'){
     assert.equal(await p.getAttribute('[data-ram-mode=time]','aria-pressed'),'true')
     assert.equal(await p.inputValue('#ramThreads'),'0')
     assert.equal(await p.locator('#partAmount').count(),0)
     await p.fill('#partMinutes','61')
     assert(await p.isDisabled('#action'))
     await p.fill('#partMinutes','1')
     assert(await p.isEnabled('#action'))
    }else{
     await p.click('[data-ram-mode=volume]')
     assert.equal(await p.locator('#partMinutes').count(),0)
     assert.match(await p.innerText('#ramHint'),/60 мин/)
     await p.selectOption('#ramThreads','2')
    }
    if(ramUnit==='auto'){
     assert(await p.isDisabled('#partAmount'))
     assert.match(await p.innerText('#ramHint'),/80%/)
     const actionBox=await p.locator('#action').boundingBox()
     assert(actionBox.y+actionBox.height<=602)
    }else if(ramUnit!=='time'){
     await p.click('[data-ram='+ramUnit+']')
     const pct=ramUnit==='percent'
     for(const invalid of pct?['0','91','26.5']:['48','65','131088']){
      await p.fill('#partAmount',invalid)
      assert(await p.isDisabled('#action'))
     }
     await p.fill('#partAmount',pct?'90':'131072')
     assert(await p.isEnabled('#action'))
     await p.fill('#partAmount',pct?'75':'8192')
     await p.selectOption('#ramPattern','6')
     if(pct){
      await p.click('[data-ram=mib]')
      await p.click('[data-ram=percent]')
      assert.equal(await p.inputValue('#partAmount'),'75')
      await p.click('[data-ram-mode=time]')
      assert.equal(await p.inputValue('#partMinutes'),'1')
      assert.equal(await p.inputValue('#ramThreads'),'2')
      await p.click('[data-ram-mode=volume]')
      assert.equal(await p.inputValue('#partAmount'),'75')
      assert.equal(await p.inputValue('#ramPattern'),'6')
     }
    }
   }
   if(id==='sequential')await p.fill('#partMinutes','12')
   await p.click('#action')
   assert(await p.isDisabled('#dialogActions .primary'))
   await p.check('#allowLocal')
   await p.click('#dialogActions .primary')
   const request=await action()
   assert.equal(request.plan.kind,kind)
   assert.equal(request.plan.localTask,kind==='cpu'?'cpu':id)
   if(['integer','fpu','memory','cache'].includes(id))assert.equal(request.plan.cpuWork,id)
   if(id==='cache'){
    assert.equal(request.plan.cacheKiB,ramUnit?undefined:256)
    assert.equal(request.plan.cacheLevel,ramUnit?2:undefined)
    assert(request.plan.steady)
   }
   if(['cores','variable','maximum','benchmark'].includes(id)){
    assert.equal(request.plan.cpuWork,id)
    assert.equal(request.plan.steady,false)
    assert.equal(request.plan.cpuThreads,id==='cores'?0:4)
    assert.equal(request.plan.cpuProfile,'auto')
    assert.equal(request.plan.seconds,id==='benchmark'?60:300)
   }
   if(id==='memory')assert.equal(request.plan.ramMiB,256)
   if(id==='ram')assert.equal(request.plan.ramPattern,['auto','time'].includes(ramUnit)?0:6)
   assert.equal(request.share,false)
   assert.equal(request.localConsent,true)
   if(id==='vector'){assert.equal(request.plan.cpuThreads,2);assert.equal(request.plan.cpuProfile,ramUnit||'avx')}
   let measured={}
   if(kind==='cpu'){
    measured=cpuMeasurements(id,ramUnit)
    await msg({type:'sample',sample:{phase:id==='benchmark'?'bench':'stress',sec:55,temp:60,load:84},
     passes:8,counters:measured})
    const live=await p.innerText('#partRows')
    if(id==='cores')assert.match(live,/4 из 4/)
    if(id==='vector'&&ramUnit)assert.match(live,/Сверки SSE2/)
    if(id==='variable')assert.match(live,/Блоки · высокая/)
    if(id==='maximum')assert.match(live,/Потоки · пик/)
    if(id==='benchmark')assert.match(live,/SHA-256/)
   }
   if(id==='ram'){
    const timed=ramUnit==='time',automatic=timed||ramUnit==='auto',fixed=ramUnit==='mib'
    assert.equal(request.plan.seconds,timed?60:3600)
    assert.equal(request.plan.ramAutoTime,timed?undefined:true)
    assert.equal(request.plan.ramThreads,timed?0:2)
    assert.equal(request.plan.ramMiB,fixed?8192:undefined)
    assert.equal(request.plan.ramPercent,ramUnit==='percent'?75:undefined)
    const used=automatic?6400:6000
    const base={ramProof:1,ramEngine:2,ramReserveMiB:336,ramReservePeakMiB:384,ramPressure:0,ramLegacyMiB:used,availableRamMiB:8000,ramTargetMiB:fixed?8192:used,ramPatterns:automatic?12:2,
      ramLimit:fixed?2:timed?5:0,ramThreadLimit:timed?4:2,ramWorkers:2,ramHoldTargetSec:timed?1:5}
    const size=fixed?7040:timed?5600:used
    const sample=(sec,ramStage,extra={})=>msg({type:'sample',sample:{phase:ramStage<2?'fill':'verify',sec,temp:52,rate:450},
       passes:ramStage<2?0:16,counters:{...base,ramStage,...extra}})
    await sample(1,0)
    assert.match(await p.innerText('#partState'),/Измерение скорости/)
    assert.doesNotMatch(await p.innerText('#status'),/≈|1:00:00/)
    await sample(2,1,{ramEtaSec:49,ramFilledMiB:144,bufferMiB:160,ramCheckedMiB:0})
    assert.match(await p.innerText('#partRows'),/Первая запись/)
    assert.doesNotMatch(await p.innerText('#partRows'),/Сверено/)
    if(!timed){
     assert.match(await p.innerText('#status'),/Осталось ≈ 00:49/)
     assert.equal(await p.innerText('#percent'),'0 из '+(base.ramPatterns+2))
    }else assert.match(await p.innerText('#partRows'),/До конца цикла/)
    measured={...base,bufferMiB:size,ramCheckedMiB:size,ramCompletedPatterns:base.ramPatterns,
     ramVerifiedMiB:16*size,ramErrors:0,ramCoveragePct:size/80}
    await sample(25,2,{...measured,ramEtaSec:24})
    assert.match(await p.innerText('#partState'),/Смешанная запись/)
    measured={...measured,ramControllerDone:1,ramControllerMiB:size}
    await sample(33,4,{...measured,ramHoldSec:.5,ramEtaSec:17})
    assert.match(await p.innerText('#partState'),/Пауза перед сверкой/)
    assert.doesNotMatch(await p.innerText('#partRows'),/После паузы/)
    await sample(39,5,{...measured,ramRetentionMiB:48,ramHoldSec:base.ramHoldTargetSec})
    assert.match(await p.innerText('#partState'),/Сверка после паузы/)
    assert.match(await p.innerText('#partRows'),/48 \//)
    measured={...measured,ramHoldSec:base.ramHoldTargetSec,ramRetentionMiB:size,ramRetentionDone:1}
    if(!fixed)Object.assign(measured,{ramEccMode:5,ramWheaCorrected:0,ramWheaUncorrected:0})
    await sample(45,6,measured)
    assert.match(await p.innerText('#partRows'),/Сверено/)
    assert.match(await p.innerText('#partRows'),/От свободной ОЗУ/)
   }
   if(id==='sequential'){assert.equal(request.plan.seconds,720);assert.equal(request.extendedConsent,true)}
   await msg({type:'done',report:{state:'diagnostic',model:'test',elapsed:60,errors:0,passes:16,reason:'OK',samples:[],results:measured,cpuCores:id==='cores'?cpuCores:undefined,missing:[],facts:{},plan:request.plan}})
   if(id==='ram'){
    const card=await p.getAttribute('#passportImage','aria-label')
    assert(card.replace(/(\d)\s(?=\d)/g,'$1').includes('Сверено ОЗУ '+measured.ramCheckedMiB+' МиБ'))
    assert(card.includes('От свободной ОЗУ '+measured.ramCoveragePct+'%'))
    assert(card.includes('Сверено шаблонов '+measured.ramPatterns+' из '+measured.ramPatterns))
    assert.match(card,/Смешанный доступ/)
    assert.match(card,/После паузы [15] с/)
    assert.match(card,/Потоков · пик 2/)
    assert.match(card,/Запас ОЗУ на старте 336 МиБ/)
    assert.match(card,/Прежний расчёт объёма/)
    assert.match(await p.innerText('#content'),/пик 384 МиБ/)
    assert(card.includes(ramUnit==='time'?'По времени':'По объёму'))
    if(ramUnit!=='time')assert.doesNotMatch(await p.innerText('#content'),/из 1:00:00/)
    if(ramUnit!=='mib'){
     assert.match(card,/Однобитная ECC/)
     assert.match(card,/WHEA · исправлено 0/)
    }
    if(ramUnit==='time')assert.match(await p.innerText('#content'),/Лимит времени/)
    if(ramUnit==='mib'){
     assert.match(card,/События памяти WHEA Нет данных/)
     assert.doesNotMatch(card,/исправлено 0/)
     assert.match(card,/Проверена часть объёма/)
     assert.match(await p.innerText('#content'),/Запас выделения Windows/)
    }
   }
   if(kind==='cpu'){
    const card=await p.getAttribute('#passportImage','aria-label')
    if(id==='benchmark'){
     assert.match(card,/Скорость SHA-256 127[,.]5 МиБ/)
     assert.doesNotMatch(card,/Активная работа|Сверки|нагрузка/)
    }else{
     assert.match(await p.innerText('#content'),/Доля активного времени/)
     assert.match(await p.innerText('#content'),/90[,.]2/)
    }
    if(id==='vector'&&ramUnit)assert.match(card,/Сверки SSE2/)
    if(id==='cache'&&ramUnit)assert.match(card,/Размер для уровня L2/)
    if(id==='cores'){
     assert.match(card,/Логические процессоры 4 из 4/)
     assert.match(card,/Физические ядра 2 из 2/)
     await p.click('.cpuDetails summary')
     assert.equal(await p.locator('.coreTable tbody tr').count(),4)
     assert.match(await p.innerText('.coreTable tbody tr:last-child'),/0:3/)
    }
   }
   assert.doesNotMatch(await p.innerText('#dialogTitle'),/DirectX/)
   await p.click('#reportDetails')
   assert(await p.locator('#content details[open]').count())
   await p.click('#dialogActions .primary')
  }
  await p.click('#tabs [data-kind=mb]')
  await p.click('#testMenu [data-test=bios]')
  await p.click('#action')
  assert.equal((await action()).mode,'overview')
  await p.keyboard.press('Escape')
  await p.click('#tabs [data-kind=ram]')
  await p.click('#testMenu [data-test=windows]')
  await p.click('#action')
  assert(await p.isVisible('#dialogActions'))
  await p.keyboard.press('Escape')
  await p.click('#tabs [data-kind=gpu]')
  for(const [id,reached] of [['vram',false],['vram',true],['compute'],['dx'],['gl']]){
   await p.click('#testMenu [data-test='+id+']')
   if(id==='vram'){
    await p.fill('#deskMinutes','0')
    assert(await p.isDisabled('#action'))
    await p.fill('#deskMinutes','17')
    await p.fill('#deskAmount','101')
    assert(await p.isDisabled('#action'))
    await p.click('[data-unit="МиБ"]')
    await p.fill('#deskAmount','768')
    assert(await p.isEnabled('#action'))
    await p.click('#action')
    assert.equal(await p.inputValue('#localTime'),'1020')
    assert.match(await p.innerText('#content'),/768 МиБ/)
    await p.click('#dialogActions .secondary')
    await p.click('#resetPreset')
   }
   await p.click('[data-sec="60"]')
   if(id==='vram')await p.screenshot({path:'../select.png'})
   await p.click('#action')
   assert.equal(await p.inputValue('#localTime'),'60')
   assert.match(await p.innerText('#content'),/Температура только записывается/)
   assert(await p.isDisabled('#dialogActions .primary'))
   await p.check('#allowLocal')
   await p.click('#dialogActions .primary')
   const request=await action()
   assert.equal(request.plan.localGpu,id)
   assert.equal(request.share,false)
   assert.equal(request.plan.seconds,60)
   assert.equal(request.plan.vramPercent,id==='vram'?80:undefined)
   await msg({type:'identified',model:'NVIDIA GeForce GT 720M'});await msg({type:'sample',sample:{phase:id==='compute'?'stress':id==='vram'?'vram':'render',sec:10,temp:54,load:70,mhz:624},counters:{vramRounds:4,vramBufferMiB:1024,gpuUsedMiB:1116,gpuTotalMiB:2048}})
   if(id==='vram'){
    const point=(vramRounds)=>msg({type:'sample',sample:{phase:'vram',sec:11+vramRounds,temp:62,load:33,mhz:937},counters:{vramRounds,vramBufferMiB:1024,vramLimit:1,gpuShared:0,vramTotalMiB:2048,gpuUsedMiB:1096,gpuTotalMiB:2048,stopC:73,workerCpuPct:14.5,headerGpuV:.925}})
    await point(0)
    assert.doesNotMatch(await p.innerText('#partRows'),/50%/)
    await point(7)
    assert.match(await p.innerText('#partRows'),/50%/)
    assert.match(await p.innerText('#partRows'),/ОЗУ/)
    assert.match(await p.innerText('#partRows'),/14,5%/)
    await p.screenshot({path:'../run2.png'})
   }
   await msg({type:'done',report:{state:'diagnostic',model:'GPU',elapsed:60,errors:0,passes:16,reason:'OK',samples:[],results:reached?{gpuShared:0,vramRequestedPercent:80,vramRequestedMiB:1354,vramStepMiB:1,vramAlignedRequestMiB:1354,vramBufferMiB:1354,vramLimit:7,vramCheckedMiB:1354,vramCoveragePct:66.11,vramBudgetCoveragePct:80.05,videoBudgetMiB:1691.4}:id==='vram'?{vramRequestedPercent:80,vramRequestedMiB:1353,vramBufferMiB:1024,vramLimit:1,vramCheckedMiB:1024,vramCoveragePct:50,videoBudgetMiB:1691.4,gpuShared:0}: {},missing:[],facts:{},plan:request.plan}})
   if(id==='vram'){
    await p.waitForSelector('#passportExport:enabled')
    const label=await p.getAttribute('#passportImage','aria-label')
    assert.match(label,/Самостоятельная проверка.*BB-L-/)
    if(reached){
     assert.match(label,/80[,.]05%/)
     await p.click('#passportExport')
     const png=await action()
     assert.equal(png.action,'savePassport')
     assert(png.image.startsWith('iVBOR'))
     await p.click('#passportSell')
     assert.deepEqual(await action(),{action:'market',route:'sell',kind:'gpu'})
    }
    const resultText=await p.innerText('#content')
    assert.match(resultText,reached?/Цель достигнута/:/Цель не достигнута/)
    assert.match(resultText,reached?/80[,.]05%/:/60[,.]54%/)
    if(reached)assert.match(resultText,/66[,.]11%/)
   }else if(id==='dx'){
    const label=await p.getAttribute('#passportImage','aria-label')
    assert.match(label,/DirectX/)
    assert.doesNotMatch(label,/VRAM/)
   }
   await p.click('#dialogActions .primary')
  }
  await init({portable:true,elevated:false})
  await p.click('#tabs [data-kind=ram]')
  await p.click('#testMenu [data-test=ram]')
  await msg({type:'headerStats',total:4096,used:3361,commit:4096})
  assert.match(await p.innerText('#ramHint'),/400 МиБ/)
  await p.evaluate(()=>localStorage.setItem('bb.ram.v2.0.0',JSON.stringify({at:Date.now(),us:50000,start:0})))
  await msg({type:'headerStats',total:8192,used:4096,commit:8192})
  await p.fill('#partMinutes','1')
  assert.match(await p.innerText('#ramHint'),/464 МиБ/)
  await p.fill('#partMinutes','5')
  assert.match((await p.innerText('#ramHint')).replace(/\s/g,''),/3264МиБ/)
  await p.click('[data-ram-mode=volume]')
  assert.match(await p.innerText('#ramHint'),/≈/)
  await p.selectOption('#ramThreads','1')
  assert.match(await p.innerText('#ramHint'),/Замер при старте/)
  await p.selectOption('#ramThreads','0')
  await msg({type:'headerStats',total:8192,used:4096,commit:768})
  assert.match(await p.innerText('#ramHint'),/384 МиБ/)
  for(const [width,height] of [[800,610],[1028,602],[1366,724],[1920,1080]]){
   await p.setViewportSize({width,height})
   for(const mode of ['time','volume']){
    await p.click('[data-ram-mode='+mode+']')
    await p.waitForTimeout(120)
    const bounds=await p.evaluate(()=>{
     const box=id=>document.getElementById(id).getBoundingClientRect()
     const choices=box('ramPattern'),workers=box('ramThreads'),action=box('action')
     return [choices.right<=workers.left,workers.right<=box('testSetup').right+1,action.bottom<=innerHeight+1,box('testName').top>=0,
       box('storageAdmin').bottom<=action.top+1,document.getElementById('testSetup').scrollWidth<=box('testSetup').width+1]
    })
    assert(bounds.every(Boolean),'RAM '+mode+' '+width+'×'+height+' '+JSON.stringify(bounds))
    if(width===1028)await p.screenshot({path:mode==='time'?'../ram-options.png':'../ram-volume.png'})
   }
  }
  await p.setViewportSize({width:1028,height:602})
  await p.click('#storageAdmin')
  assert.deepEqual(await action(),{action:'openStorageAdmin',kind:'ram'})
  await msg({type:'storageAdmin',opened:false})
  assert(await p.isEnabled('#storageAdmin'))
  await init({portable:true,elevated:true,storageTab:'ram'})
  assert.equal(await p.getAttribute('#tabs [data-kind=ram]','aria-pressed'),'true')
  assert.equal(await p.isVisible('#storageAdmin'),false)
  assert.equal(await p.locator('dialog[open]').count(),0)
  assert.equal(await p.evaluate(()=>window.actions.some(a=>a.action==='start')),false)
  await init({portable:true,elevated:false})
  await p.click('#tabs [data-kind=ssd]')
  await p.click('#storageAdmin')
  assert.deepEqual(await action(),{action:'openStorageAdmin',kind:'ssd'})
  await msg({type:'storageAdmin',opened:false})
  assert(await p.isEnabled('#storageAdmin'))
  await init({portable:true,elevated:true,storageTab:'ssd'})
  assert.equal(await p.getAttribute('#tabs [data-kind=ssd]','aria-pressed'),'true')
  assert.equal(await p.isVisible('#storageAdmin'),false)
  assert.equal(await p.locator('dialog[open]').count(),0)
  assert.equal(await p.evaluate(()=>window.actions.some(a=>a.action==='start')),false)
  // A full profile can carry a limitation. A standalone per-core test needs all logical processors.
  const limited={...perCore,cpuLogicalTested:3,cpuLogicalSkipped:1,cpuCoreComplete:0}
  const partial={model:'CPU',elapsed:90,errors:0,passes:3,reason:'OK',samples:[],missing:[],facts:{},
   cpuCores:[...cpuCores.slice(0,3),{...cpuCores[3],state:'restricted',sec:0,batches:0}]}
  await init({portable:true})
  await p.click('#tabs [data-kind=cpu]')
  await p.click('#testMenu [data-test=cores]')
  await p.click('#action')
  await p.check('#allowLocal')
  await p.click('#dialogActions .primary')
  await msg({type:'done',report:{...partial,state:'diagnostic',results:limited,plan:(await action()).plan}})
  assert.equal(await p.locator('#passportImage').count(),0)
  assert.match(await p.innerText('#dialogTitle'),/неполная/i)
  await p.click('.cpuDetails summary')
  assert.match(await p.innerText('.coreTable'),/Доступ ограничен/)
  await init({kind:'cpu',online:true,pages:true,listing:'1'})
  assert.equal(await p.isVisible('#testMenu'),false)
  await p.check('#allowTest');await p.check('#allowSend')
  await p.click('#dialogActions .primary')
  const listingCpu=(await action()).plan
  assert.equal(listingCpu.cpuWork,undefined)
  await msg({type:'done',report:{...partial,state:'completed',plan:listingCpu,results:{
   ...limited,cpuSse2Checks:123,cpuCacheL1Checks:456,cpuCacheL2Checks:234,cpuCacheL3Checks:0,
   cpuMixedChecks:17,cpuMixedMiB:64,sha256MiBs:142.5}}})
  const cpucard=await p.getAttribute('#passportImage','aria-label')
  assert.match(cpucard,/Не все ядра проверены отдельно/)
  assert.match(cpucard,/Логические процессоры 3 из 4/)
  assert.match(cpucard,/L1, L2/)
  assert.doesNotMatch(cpucard,/L3|AVX/)
  assert.match(cpucard,/Инструкции SSE2/)
  await init({kind:'gpu',online:true,pages:true,listing:'1'})
  assert.equal(await p.isVisible("#testMenu"),false)
  assert.equal(await p.locator('#content button[data-test]').count(),0)
  await p.check('#allowTest');await p.check('#allowSend')
  await p.click('#dialogActions .primary')
  assert.equal((await action()).plan.localGpu,undefined)
  await msg({type:'done',report:{state:'completed',model:'GPU',elapsed:2700,errors:0,passes:24,reason:'OK',samples:[{temp:88,phase:'render',sec:1}],results:{dxPeakC:90,glPeakC:88,computePeakC:88},missing:[],facts:{},plan:(await action()).plan}})
  await msg({type:'transfer',state:'reopened'})
  await p.waitForSelector('#passportExport:enabled')
  assert.match(await p.getAttribute('#passportImage','aria-label'),/Пик температуры 90 °C/)
  await p.getByRole('button',{name:'Вернуться на ByteBridge',exact:true}).last().click()
  assert.equal((await action()).action,'returnToSite')
  await p.keyboard.press('Escape')
  await p.setViewportSize({width:900,height:610})
  assert(await p.isVisible('#mode.siteReturn'))
  await p.click('#mode.siteReturn')
  assert.equal((await action()).action,'returnToSite')
  await init({kind:'gpu',online:true,listing:'1'})
  await p.check('#allowTest');await p.check('#allowSend')
  await p.click('#dialogActions .primary')
  const plan=(await action()).plan
  await msg({type:'headerStats',cpu:21,cpuMhz:1200,ram:84,used:3320,total:4096})
  await msg({type:'headerDevices',mode:'headerCpu',data:{access:'open',devices:[{cpu:true,id:'cpu0',name:'CPU',temp:59,watts:8}]}})
  await msg({type:'identified',model:'Radeon RX',facts:{}})
  await msg({type:'sample',sample:{phase:'vram',sec:1,temp:63,mhz:1500,load:0},counters:{gpuUsedMiB:1432,gpuTotalMiB:2048}})
  assert.equal(await p.textContent('#meterGpu .m-temp strong'),'63')
  assert.equal(await p.textContent('#meterGpu .m-load strong'),'0')
  assert.equal(await p.textContent('#meterGpu .m-used strong'),'1432')
  assert.equal(await p.textContent('#meterCpu .m-temp strong'),'59')
  await msg({type:'headerDevices',mode:'headerCpu',data:{access:'open',devices:[{cpu:true,id:'cpu0',name:'CPU'}]}})
  assert.equal(await p.textContent('#meterCpu .m-temp strong'),'≈59')
  await msg({type:'headerDevices',mode:'headerCpu',data:{access:'open',devices:[{cpu:true,id:'cpu0',name:'CPU',temp:61}]}})
  assert.equal(await p.textContent('#meterCpu .m-temp strong'),'61')
  await msg({type:'sample',sample:{phase:'render',sec:500,temp:82,mhz:930,load:99},counters:{dualApi:1,apiDuration:600,apiSec:20,dxFrames:48,glRunning:0,gpuUsedMiB:1466}})
  await p.evaluate(()=>FlowHUD.frame(document.getElementById('dxLive')))
  for(const [width,height] of [[800,610],[1028,602],[1366,724],[1920,1080]]){
   await p.setViewportSize({width,height})
   await p.waitForTimeout(100)
   const check=await p.evaluate(()=>{
     const box=id=>document.getElementById(id).getBoundingClientRect()
     const meters=box('systemMeters'),frame=box('flowScene'),stop=box('flowStop')
     return [document.body.classList.contains('flowOpen'),meters.width>0,meters.bottom<=frame.top+1,stop.bottom<=innerHeight+1,stop.top>=frame.top,
       document.querySelector('#meterGpu .m-temp strong').textContent==='82']
   })
   assert(check.every(Boolean),'Graphics overlay '+width+' '+JSON.stringify(check))
   if(width===1366)await p.screenshot({path:'../meters-flow9.png'})
  }
  await p.setViewportSize({width:900,height:610})
  await msg({type:'done',report:{state:'completed',model:'GPU',elapsed:1200,errors:0,passes:24,reason:'OK',samples:[],results:{},missing:[],facts:{},plan}})
  assert(await p.isVisible('#passportImage'))
  assert.match(await p.getAttribute('#passportImage','aria-label'),/Проверка из объявления/)
  assert.equal(await p.isVisible('#passportSell'),false)
  const receipt='ba50ba50-63ba-4551-87cc-9625391c37e0'
  await msg({type:'transfer',state:'sent',receipt,face:{code:'GPU-2026-7DEC7284F165',grade:'A',score:93,stars:5}})
  await p.waitForSelector('#passportExport:enabled')
  const signed=await p.getAttribute('#passportImage','aria-label')
  assert(signed.includes('GPU-2026-7DEC7284F165')&&signed.includes(receipt)&&signed.includes('Проверка для продажи'))
  await p.click('#passportSell')
  assert.deepEqual(await action(),{action:'market',route:'draft',kind:'gpu'})
  assert.deepEqual(failures,[])
  console.log('Local GPU and listing UI OK')
 }catch(e){console.error(e);process.exitCode=1}finally{await b.close()}
})()
