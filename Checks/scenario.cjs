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
     window.chrome.webview={addEventListener:(type,fn)=>window.dispatchNative=data=>fn({data}),postMessage:m=>window.actions.push(m)}
   })
   const init=async(extra={})=>{
     await p.goto(url);await p.waitForFunction(()=>window.actions?.[0]?.action==='ready')
     await p.evaluate(opts=>window.dispatchNative({type:'init',options:{gpu:[1200,1800],cpu:[900,120],ram:[900,300],ssd:[60],hdd:[120],mb:[0]},online:false,lowMemory:true,maxCpuThreads:4,cpuProfiles:['auto','fpu','avx'],...opts}),extra)
     await p.evaluate(()=>document.fonts.ready)
   }
   const emit=data=>p.evaluate(m=>window.dispatchNative(m),data)
   const last=()=>p.evaluate(()=>window.actions.at(-1))
   await init()
   for(const selector of ['#builder','#sb-allow','#sb-start'])await p.click(selector)
   const {action,plans,share,consent}=await last()
   assert.equal(action,'scenario')
   assert(consent&&!share&&plans.length===2&&plans[0].kind==='mb')
   const step=async index=>emit({type:'scenarioStep',index,plan:plans[index]})
   const result=async index=>emit({type:'scenarioResult',index,passed:true,report:{plan:plans[index],elapsed:plans[index].seconds,
     model:'Test '+index,reason:'Проверено',state:'completed',severity:'ok',results:{},samples:[],facts:{'Датчики платы':'ACPI 35 °C'},missing:[]}})
   await step(0)
   assert(await p.isHidden('#builder'))
   await result(0)
   await emit({type:'scenarioRest',index:1,seconds:60})
   assert.match(await p.innerText('#status'),/охлаждения/)
   await step(1);await result(1)
   await emit({type:'scenarioDone',state:'completed',reason:'OK'})
   assert.equal(await p.locator('.scenarioRow').count(),2)
   await p.click('[data-stage="0"]')
   assert.equal((await last()).index,0)
   assert.match(await p.innerText('#content'),/ACPI 35/)
   await p.click('#dialogActions button:text("К сценарию")')
   await p.click('#dialogActions button:text("Сохранить JSON")')
   assert.equal((await last()).action,'saveScenario')
   await p.click('#close');await p.click('#action')
   assert.equal(await p.locator('.scenarioRow').count(),2)
   await p.click('#dialogActions button:text("Новая проверка")')
   await p.evaluate(ps=>startScenario(ps,60),plans)
   await step(0);await result(0);await emit({type:'scenarioRest',index:1,seconds:60})
   await p.click('#action')
   assert.equal((await last()).action,'cancel')
   await emit({type:'scenarioDone',state:'cancelled',reason:'Отмена'})
   assert(await p.isDisabled('[data-stage="1"]'))
   await p.click('#dialogActions button:text("Новая проверка")')
   await p.evaluate(ps=>startScenario(ps,30),plans)
   assert.deepEqual(await last(),{action:'scenario',plans,restSeconds:30,share:false,consent:true})
   await emit({type:'scenarioDone',state:'incomplete',reason:'Сбой'})
   assert(await p.isDisabled('[data-stage="0"]'))
   const summaries=await p.evaluate(()=>[480,479,0,null].map(t=>gpuEvidence({state:'completed',plan:{kind:'gpu',seconds:1200},
     results:{dxObservedSec:550,dxHighSec:t,dxLongestHighSec:Math.min(60,t)}})))
   assert.match(summaries[0],/нагрузка подтверждена/)
   assert.match(summaries[1],/не подтверждена/)
   assert.match(summaries[2],/не подтверждена/)
   assert.match(summaries[3],/Нет данных/)
   assert.deepEqual(errors,[])
   console.log('Scenario run, rest, reports, export, cancel, interruption and GPU load UI passed')
 }finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
