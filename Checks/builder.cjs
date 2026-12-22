const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}: {})
 try{
   const p=await b.newPage({viewport:{width:800,height:610},reducedMotion:'reduce'})
   const errors=[]
   p.setDefaultTimeout(12000)
   p.on('pageerror',e=>errors.push(e.message))
   await p.addInitScript(()=>{
     localStorage.setItem('bb.tester.presentation.v1','1')
     if(location.hash==='#demo')return
     window.actions=[]
     const host=window.chrome.webview=new EventTarget()
     window.dispatchNative=data=>host.dispatchEvent(new MessageEvent('message',{data}))
     host.postMessage=m=>window.actions.push(m)
   })
   const init=async(extra={})=>{
     await p.goto(url);await p.waitForFunction(()=>window.actions?.[0]?.action==='ready')
     await p.evaluate(opts=>window.dispatchNative({type:'init',options:{gpu:[1200,1800],cpu:[900,120],ram:[900,300],ssd:[60],hdd:[120],mb:[0]},online:false,lowMemory:true,maxCpuThreads:4,cpuProfiles:['auto','fpu','avx'],...opts}),extra)
     await p.evaluate(()=>document.fonts.ready)
   }
   const click=s=>p.click(s)
   const select=(key,v)=>p.selectOption('#sb-'+key,String(v))
   const shot=async n=>{if(process.env.BUILDER_SHOTS)await p.screenshot({path:process.env.BUILDER_SHOTS+'/'+n+'.png'})}
   const size=async(width,height)=>{
     await p.setViewportSize({width,height})
     const overflow=await p.evaluate(()=>[...document.querySelectorAll('header,header .tools,#scenarioBuilder[open],.sb-body,.sb-foot,#sb-list')].filter(e=>e.scrollWidth>e.clientWidth+1).map(e=>e.className||e.id||e.nodeName))
     assert.deepEqual(overflow,[])
   }
   const rows=p.locator('#sb-list li')
   await init()
   await size(800,610);await shot('head')
   await click('#help');await click('#dialogActions button:has-text("Конструктор")')
   await shot('quick')
   assert(await p.isDisabled('#sb-start'))
   assert.equal(await rows.count(),2)
   await select('preset','gaming')
   assert.match(await p.innerText('#sb-total'),/33 мин с прогревом GPU/)
   await rows.last().locator('[data-action=select]').click()
   assert.equal(await p.inputValue('#sb-renderWidth'),'1920')
   assert.deepEqual(await p.locator('#sb-renderWidth option').evaluateAll(nodes=>nodes.map(n=>+n.value)),[1920,2560,3840])
   await select('renderWidth',3840);await select('gpuMode',3)
   await size(1200,820);await shot('gaming')
   await select('pause',30)
   await click('#sb-allow')
   assert(await p.isEnabled('#sb-start'))
   await rows.last().locator('[data-action=up]').click()
   assert(await p.isDisabled('#sb-start'))
   assert.match(await rows.nth(1).innerText(),/Видеокарта/)
   await rows.nth(1).locator('[data-action=down]').click()
   await select('add-kind','gpu');await click('#sb-add')
   await select('seconds',1800)
   assert.match(await p.innerText('#sb-error'),/60 мин/)
   assert(await p.isDisabled('#sb-allow'))
   assert(await p.isDisabled('#sb-save'))
   await rows.last().locator('[data-action=remove]').click()
   for(const selector of ['#sb-kind','#sb-add-kind']){
     assert.deepEqual(await p.locator(selector+' option').evaluateAll(nodes=>nodes.map(n=>n.value)),
       ['cpu','gpu','ram','ssd','hdd','mb'])
   }
   await select('add-kind','mb');await click('#sb-add')
   await select('add-kind','ssd');await click('#sb-add')
   await select('add-kind','hdd');await click('#sb-add')
   assert.match(await p.innerText('#sb-extra'),/только на чтение/)
   assert(await p.isDisabled('#sb-add'))
   await rows.first().locator('[data-action=select]').click()
   assert.equal(await p.locator('#sb-cpuThreads option').count(),5)
   assert.equal(await p.locator('#sb-cpuProfile option').count(),3)
   await select('cpuThreads',3);await select('cpuProfile','avx')
   await click('#sb-save')
   await size(800,610);await shot('six')
   await p.keyboard.press('Escape')
   assert(await p.isHidden('#scenarioBuilder'))
   await click('#theme')
   await size(390,790);await shot('head390')
   await click('#help');await click('#dialogActions button:has-text("Конструктор")');await size(390,790);await shot('mobile')
   assert.equal(await rows.count(),6)
   assert(await p.isDisabled('#sb-start'))
   await size(1200,850);await shot('light')
   await select('preset','custom')
   assert.equal(await rows.count(),1)
   assert(await p.locator('[data-action=remove]').isDisabled())
   await select('kind','gpu')
   assert.doesNotMatch(await p.innerText('#sb-confirm'),/одновременную нагрузку/)
   await select('preset','saved')
   assert.equal(await rows.count(),6)
   // Capture the callback at the editor boundary. No real workload is launched.
   await p.evaluate(()=>{window.startScenario=(plans,restSeconds)=>window.submitted={plans,restSeconds}})
   await click('#sb-allow');await click('#sb-start')
   assert(await p.isHidden('#scenarioBuilder'))
   assert.deepEqual(await p.evaluate(()=>window.submitted),{plans:[
     {kind:'cpu',seconds:300,cpuProfile:'avx',cpuThreads:3},
     {kind:'ram',seconds:300},{kind:'gpu',seconds:1200,gpuMode:3,renderWidth:3840},
     {kind:'mb',seconds:0},{kind:'ssd',seconds:60},{kind:'hdd',seconds:120}
   ],restSeconds:30})
   // Reject the whole obsolete sequence, even if somebody changes the
   // duration to a valid GPU time. Never launch a silently truncated plan.
   const store=plans=>p.evaluate(plans=>localStorage.setItem('bb.tester.scenario.v1',JSON.stringify({plans,restSeconds:60})),plans)
   for(const retired of [{kind:'gpu',seconds:60,combined:true},{kind:'combined',seconds:60},{kind:'ram',seconds:300,level:1},
       {kind:'gpu',seconds:1200,combined:true,gpuMode:1,renderWidth:1920},{kind:'gpu',seconds:1200,gpuMode:1,renderWidth:640}]){
     await store([{kind:'ssd',seconds:60},retired])
     await click('#help');await click('#dialogActions button:has-text("Конструктор")')
     assert.match(await p.innerText('#sb-message'),/Не удалось/)
     assert.equal(await p.inputValue('#sb-preset'),'quick')
     assert(await p.locator('#sb-preset option[value=saved]').evaluate(o=>o.disabled))
     assert(await p.isDisabled('#sb-start'))
     await click('#sb-close')
   }
   await store([{kind:'gpu',seconds:1800,gpuMode:1,renderWidth:1920},{kind:'gpu',seconds:1200,gpuMode:1,renderWidth:2560},
     {kind:'ram',seconds:300},{kind:'mb',seconds:0}])
   await click('#help');await click('#dialogActions button:has-text("Конструктор")')
   assert.equal(await p.inputValue('#sb-preset'),'saved')
   assert.match(await p.innerText('#sb-total'),/60 мин/)
   assert(await p.isEnabled('#sb-allow'))
   await select('pause',120)
   assert(await p.isDisabled('#sb-allow'))
   await click('#sb-close')
   await p.evaluate(()=>localStorage.setItem('bb.tester.scenario.v1',JSON.stringify({plans:[{kind:'ssd',seconds:60,write:true}],restSeconds:60})))
   await click('#help');await click('#dialogActions button:has-text("Конструктор")');await click('#sb-allow');await click('#sb-start')
   assert.deepEqual(await p.evaluate(()=>window.submitted.plans),[{kind:'ssd',seconds:60}])
   await p.evaluate(()=>localStorage.setItem('bb.tester.scenario.v1','bad data'))
   await click('#help');await click('#dialogActions button:has-text("Конструктор")')
   assert.match(await p.innerText('#sb-message'),/Не удалось/)
   await click('#sb-close')
   await init({online:true,kind:'gpu',seconds:1200})
   assert(await p.isHidden('#builder'))
   await p.evaluate(()=>Builder.open())
   assert(await p.isHidden('#scenarioBuilder'))
   await p.goto(url+'#demo')
   assert(await p.isHidden('#builder'))
   await p.evaluate(()=>Builder.open())
   assert(await p.isHidden('#scenarioBuilder'))
   assert.deepEqual(errors,[])
   console.log('Scenario editor passed: presets, stages, limits, consent, storage, local only, 390/800/1200px')
 }finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
