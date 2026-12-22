'use strict'
// Exercise the local WebView with synthetic host packets. No hardware work.
const assert=require('node:assert/strict')
const {chromium}=require('playwright')
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
const levels={gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],hdd:[900,3600,86400],mb:[300,1800,3600]}
const options={gpu:[1200,1800],cpu:[900,120],ram:[900,300],ssd:[60],hdd:[120],mb:[0]}
const cases=[
 ['cpu','AMD Ryzen 7 7700','stress',{temp:52,load:84,mhz:4100,watts:76},'84%','15:00'],
 ['ram','DDR4 16 ГиБ','verify',{temp:41,rate:4096},'4 096 МиБ/с','30:00'],
 ['ssd','NVMe SSD 1 ТБ','read',{temp:39,rate:820},'820 МиБ/с','05:00'],
 ['hdd','HDD 2 ТБ','read',{temp:36,rate:112},'112 МиБ/с','15:00'],
 ['mb','B650','pnp',{},'2','05:00']
]
;(async()=>{
 const browser=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}: {})
 try{
  const p=await browser.newPage({viewport:{width:1366,height:768},reducedMotion:'reduce'})
  const errors=[]
  p.on('pageerror',e=>errors.push(e.message))
  p.setDefaultTimeout(10000)
  await p.addInitScript(()=>{
   const bridge=window.chrome.webview=new EventTarget()
   window.calls=[]
   bridge.postMessage=m=>calls.push(m)
   window.packet=data=>bridge.dispatchEvent(new MessageEvent('message',{data}))
  })
  const msg=data=>p.evaluate(m=>window.packet(m),data)
  const chart=p.locator('.componentChart#componentChart')
  const plot=chart.locator('.ccPlot')
  const panel=p.locator('.grid > #partPanel')
  const reading=async()=>(await chart.locator('.ccLegend .ccCool b').textContent()).replace(/\s/g,' ')
  const dark=()=>p.evaluate(()=>document.documentElement.classList.contains('dark'))
  async function theme(){
   const before=await dark()
   await p.click('#theme')
   assert.equal(await dark(),!before)
  }
  async function mode(advanced){
   await p.click(advanced?'#partAdvanced':'#partSimple')
   assert.equal(await p.getAttribute('#partAdvanced','aria-pressed'),String(advanced))
   assert.equal(await p.getAttribute('#partSimple','aria-pressed'),String(!advanced))
   assert.equal(await p.isVisible('#partExtra'),advanced)
  }
  async function visible(kind){
   assert.equal(await p.getAttribute('#tabs .active','data-kind'),kind)
   for(const selector of ['#picture canvas','#action','#theme','.grid > #partPanel','#componentChart']){
    assert(await p.isVisible(selector),kind+' missing '+selector)
   }
   assert(!await p.isVisible('#flowData'))
   assert(!await p.isVisible('#flowChart'))
   assert.equal(await panel.count(),1)
   assert.equal(await chart.count(),1)
   assert.deepEqual(errors,[])
  }
  async function choose(kind){
   await p.click('#tabs [data-kind="'+kind+'"]')
   await visible(kind)
   assert.match(await p.innerText('#action'),kind==='gpu'?/Выбрать тест/:/Начать проверку/)
   assert.equal(await p.getAttribute('#partState','data-tone'),'idle')
   assert.equal(await chart.locator('g path').count(),0,'previous chart survived tab change')
   assert(!await chart.locator('.ccNow').isVisible())
  }
  async function start(kind){
   await p.click('#action')
    if(await p.isVisible('#gpuFull'))await p.click('#gpuFull')
   await p.check('input[name=testLevel][value="1"]')
   await p.check('#allowTest')
   await p.click('#dialogActions .primary')
   const plan=await p.evaluate(()=>calls.filter(m=>m.action==='start').at(-1)?.plan)
   assert.equal(plan.kind,kind)
   assert.equal(plan.seconds,levels[kind][0])
   assert.match(await p.innerText('#action'),/Остановить/)
   return plan
  }
  await p.goto(url)
  await p.waitForFunction(()=>window.calls[0]?.action==='ready')
  assert.equal(await p.evaluate(()=>localStorage.getItem('bb.tester.presentation.v1')),null)
  await msg({type:'init',options,levels,lowMemory:true,online:false})
  assert(!await p.isVisible('#tour'))
  await panel.waitFor()
  await p.evaluate(()=>document.fonts.ready)
  await visible('gpu')
  assert.equal(await p.getAttribute('#partSimple','aria-pressed'),'true')
  assert.match(await p.textContent('#partRows'),/OpenGL/)
  // The rotated halo under the model must not intercept clicks on the tabs.
  await p.setViewportSize({width:800,height:550})
  await p.click('#tabs [data-kind=hdd]',{trial:true})
  await p.setViewportSize({width:1366,height:768})
  await plot.hover()
  assert(!await chart.locator('.ccHint').isVisible())
  await mode(true)
  await theme()
  await visible('gpu')
  await mode(false)
  for(const [kind,model,phase,values,value,limit] of cases){
   await choose(kind)
   await mode(true)
   await theme()
   await mode(false)
   const plan=await start(kind)
   const facts=kind==='mb'?{BIOS:'1.03'}:{}
   await msg({type:'identified',model,facts})
   const samples=[0,1].map(sec=>({sec,phase,...values}))
   for(const sample of samples)await msg({type:'sample',sample})
   await visible(kind)
   assert.equal(await p.textContent('#partTitle'),model)
   assert.equal(await p.getAttribute('#partState','data-tone'),'live')
   const rows=(await p.textContent('#partRows')).replace(/\s/g,' ')
   assert(rows.includes(kind==='mb'?'1.03':value),kind+' rows: '+rows)
   assert(await p.isDisabled('#tabs [data-kind=gpu]'))
   assert.equal(await chart.locator('.ccAxis span:last-child').textContent(),limit)
   assert.equal(await reading(),value)
   assert.equal(await chart.locator('g.ccCool path').count(),1)
   assert.equal(await chart.locator('g.ccWarm path').count(),kind==='mb'?0:1)
   await mode(true)
   await theme()
   await visible(kind)
   assert.equal(await p.getAttribute('#partAdvanced','aria-pressed'),'true')
   await mode(false)
   await plot.press('End')
   assert.match(await chart.locator('.ccHint').innerText(),/00:01/)
   await plot.press('Home')
   assert.match(await chart.locator('.ccHint').innerText(),/00:00/)
   await msg({type:'done',report:{state:'completed',reason:'OK',plan,samples,model,elapsed:plan.seconds,errors:0,results:{},facts}})
   await p.waitForSelector('#dialog.report[open]')
   await p.click('#close')
   await visible(kind)
   assert.equal(await p.getAttribute('#partState','data-tone'),'ok')
   assert(await p.isEnabled('#tabs [data-kind=gpu]'))
   assert.match(await p.innerText('#action'),/Открыть отчёт/)
   assert.equal(await reading(),value)
   assert.equal(await chart.locator('.ccNow').evaluate(e=>e.style.left),'100%')
   await mode(true)
   await theme()
   await mode(false)
  }
  await choose('gpu')
  await start('gpu')
  await msg({type:'identified',model:'GeForce GT 720M'})
  await msg({type:'sample',sample:{phase:'vram',sec:1,temp:50,load:0},counters:{dualApi:1,gpuRestPlanSec:60}})
  assert(await p.isVisible('.grid > #flowData'))
  assert(await p.isVisible('#flowChart'))
  assert(!await chart.isVisible())
  assert(!await panel.isVisible())
  await p.click('#action')
  await msg({type:'cancelled'})
  await visible('gpu')
  assert.deepEqual(await p.evaluate(()=>calls.filter(m=>m.action==='start').map(m=>m.plan.kind)),cases.map(([kind])=>kind).concat('gpu'))
  assert.deepEqual(errors,[])
  console.log('First local launch, six component tabs, both themes, telemetry modes, charts, reports and GPU handoff passed')
 }finally{await browser.close()}
})()
