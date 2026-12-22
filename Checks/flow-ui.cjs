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

  const plan={kind:'gpu',seconds:1200,level:1,gpuMode:2,renderWidth:1920}
  const fixture=process.env.FLOW_FRAME
  const png=fixture?require('node:fs').readFileSync(fixture).toString('base64'):await p.evaluate(()=>{
   const c=document.createElement('canvas');c.width=c.height=320
   const ctx=c.getContext('2d')
   ctx.strokeStyle='#89bfee';ctx.lineWidth=28
   ctx.beginPath();ctx.arc(160,160,103,0,Math.PI*2);ctx.stroke()
   return c.toDataURL().split(',')[1]
  })
  const frame=async()=>{
   const before=await p.evaluate(()=>window.actions.filter(m=>m.action==='previewRead').length)
   await msg({type:'preview',png})
   await p.waitForFunction(n=>window.actions.filter(m=>m.action==='previewRead').length>n,before)
  }
  async function checkFlow(nb=false,resumeCycle=false){
   const type=nb?'laptopSample':'sample'
   const counters={dxFlowVersion:1,stopC:73,dxWarmupSec:30,dxCalReady:0,dxFrames:122,sceneFrames:244,sceneFps:23,sceneMs:42,sceneAvg:22,sceneMin:21,sceneMax:23,gpuUsedMiB:720,gpuTotalMiB:2048}
   await msg({type,sample:sample('gpuWarmup',390),counters})
   const canvas=nb?'#nbLive':'#dxLive'
   await frame()
   const visible=()=>p.isVisible('#flowScene')
   assert(await visible())
   assert(await p.isVisible('#flowScene '+canvas))
   assert.match(await p.innerText('#flowPhase'),/Подбор нагрузки/i)
   assert.doesNotMatch(await p.innerText('#flowStats'),/FPS/)
   await msg({type,sample:{...sample('render',423),mhz:924,memoryMhz:800,rate:11,watts:20,rpm:1600},counters})
   assert.match(await p.innerText('#flowStats'),/74%/)
   assert.match(await p.innerText('#flowStats'),/FPS/)
   assert.match(await p.innerText('#flowState'),/не удалось удержать/)
   assert.match(await p.innerText('#flowSteps'),nb?/Видеокарта|Графика/:/DirectX 11/)
   assert.equal(await p.textContent('#flowUsage'),'74%')
   assert.equal(await p.textContent('#flowCelsius'),'58 °C')
   const path=field=>p.locator('#flow'+field+'Line path').evaluateAll(nodes=>nodes.map(n=>n.getAttribute('d')).join(''))
   assert.equal((await path('Usage')).match(/M/g).length,nb&&!resumeCycle?3:2,'retain warm-up, break gaps')
   await msg({type,sample:{...sample('render',424),load:null},counters})
   assert.equal(await p.textContent('#flowUsage'),'—')
   await msg({type,sample:sample('render',425),counters})
   const breaks=nb&&!resumeCycle?1:0
   assert.equal((await path('Usage')).match(/M/g).length,3+breaks)
   assert.equal((await path('Temp')).match(/M/g).length,2+breaks)
   await msg({type,sample:sample('render',429),counters})
   assert.equal((await path('Temp')).match(/M/g).length,3+breaks)
   assert.equal((await path('Usage')).match(/M/g).length,4+breaks)
   await p.evaluate(({nb,v})=>{
    const canvas=document.getElementById(nb?'nbLive':'dxLive')
    for(let i=0;i<164;i++){
     const sample={phase:'render',sec:430+i*.75,load:Math.round(75+6*Math.cos(i/15)+5*Math.sin(i/4)+2*Math.cos(i*3)),temp:Math.round(53+.03*i+Math.sin(i/8)),mhz:924,memoryMhz:800,rate:11,watts:20,rpm:1600}
     FlowHUD.sample(canvas,sample,v,2560,'Пример показателей')
    }
   },{nb,v:counters})
   assert.equal((await path('Temp')).match(/L/g).length,166)
   assert.equal(await p.textContent('#flowAxis span:last-child'),'20:00')
   for(const [width,height] of [[1440,900],[360,720],[800,610],[1366,768]]){
    await p.setViewportSize({width,height})
    const data=await p.locator('#flowData').boundingBox(),cycle=await p.locator('#flowCycle').boundingBox(),stop=await p.locator('#flowStop').boundingBox()
    assert(data.x+data.width<=cycle.x&&cycle.x+cycle.width<=width)
    assert(data.y+data.height<=stop.y&&stop.y+stop.height<=height)
    const chart=await p.locator('#flowChart').boundingBox()
    const plot=await p.locator('#flowPlot').boundingBox()
    assert(plot.width>120&&plot.height>15)
    assert(chart.y+chart.height<=height&&chart.x>=0&&chart.x+chart.width<=width)
    for(const id of ['#flowFull','#flowStop','#flowTheme','#flowCycle','#flowData']){
     const box=await p.locator(id).boundingBox()
     assert(chart.x>=box.x+box.width||chart.x+chart.width<=box.x||chart.y>=box.y+box.height||chart.y+chart.height<=box.y,'chart overlaps '+id+' at '+width)
    }
    for(const theme of ['night','day']){
     assert.equal(await p.locator('#flowBrand').count(),0)
     const palette=await p.evaluate(()=>{
      const style=selector=>getComputedStyle(document.querySelector(selector))
      return {dark:document.documentElement.classList.contains('dark'),tone:style('#flowMeter>div').backgroundColor,
       plot:style('#flowScene .flowUtil').color,panels:['#flowCycle','#flowData'].map(s=>style(s).backgroundColor)}
     })
     assert.equal(palette.tone,palette.dark?'rgb(105, 181, 255)':'rgb(31, 115, 194)')
     assert.equal(palette.plot,palette.tone)
     assert.deepEqual(palette.panels,Array(2).fill('rgba(0, 0, 0, 0)'))
     if(fixture)await p.waitForTimeout(280)
     if(fixture)await p.screenshot({path:'../flow-'+theme+'-'+width+'-'+nb+'.png'})
     await p.click('#flowTheme')
    }
   }
   if(!nb) {
    await msg({type,sample:sample('render',554),counters:{...counters,dxFlow99:1,gpuRestC:75,gpuResting:1,stopC:100}})
    await p.click('#flowAdvanced')
    assert.match(await p.innerText('#flowExtra'),/75 \/ 69 °C/)
    assert.match(await p.innerText('#flowState'),/Пауза охлаждения.*69 °C/)
   }
   assert.equal(await p.evaluate(()=>window.actions.filter(m=>m.action==='flowFullscreen').length),0)
   await p.keyboard.press('F11')
   assert.deepEqual(await action(),{action:'flowFullscreen',active:true})
   await msg({type:'flowWindow',fullscreen:true})
   await p.keyboard.press('Escape')
   assert.deepEqual(await action(),{action:'flowFullscreen',active:false})
   await msg({type:'flowWindow',fullscreen:false})
   assert(await visible())
   const beforeExit=await path('Temp')
   await p.keyboard.down('Escape');await p.keyboard.down('Escape');await p.keyboard.up('Escape')
   assert(!(await visible()))
   assert.equal(await p.evaluate(()=>window.actions.filter(m=>m.action==='cancel').length),0)
   await frame()
   assert(!(await visible()))
   await p.click('#flowExpand')
   assert(await visible())
   assert.equal(beforeExit,await path('Temp'))
   await p.click('#flowFull')
   assert.deepEqual(await action(),{action:'flowFullscreen',active:true})
   await msg({type:'flowWindow',fullscreen:false})
   assert(await visible(),'refused fullscreen must leave the windowed scene running')
   if(nb){
    await p.click('#flowStop')
    assert.equal((await action()).action,'cancel')
   }else{
    await msg({type,sample:sample('warmVram',1021),counters})
   }
   assert(!(await visible()))
   assert(!(await p.locator('main').evaluate(el=>el.inert)))
  }
  await init({kind:'gpu'})
  assert.equal(await p.inputValue('#gpuSize'),'1920')
  await p.check('input[name=testLevel][value="1"]')
  await p.selectOption('#gpuSize','2560')
  await approve()
  assert.deepEqual((await action()).plan,{...plan,renderWidth:2560,gpuMode:1})
  const sample=(phase,sec)=>({phase,sec,temp:58,load:74})
  await msg({type:'identified',model:'Пример показателей'})
  await checkFlow()
  await init({kind:'gpu'})
  await p.check('input[name=testLevel][value="1"]')
  await approve()
  const sendPoint=(phase,sec,more={})=>msg({type:'sample',sample:{...sample(phase,sec),load:phase==='handoff'?7:98},
    counters:{dualApi:1,gpuRestPlanSec:60,gpuRestSec:phase==="stress"?0:60,apiDuration:600,apiSec:sec-360,glRunning:sec>=971?1:0,dxWarmupSec:10,...more}})
  const cue=p.locator('.bb-noise')
  await sendPoint('stress',350,{dxWarmupSec:0})
  assert.equal(await cue.count(),0)
  await sendPoint('gpuRest',360,{gpuRestSec:0,dxWarmupSec:0})
  assert.match(await p.innerText('.step.live'),/Отдых перед DirectX/)
  assert.match(await p.innerText('#sceneStatus'),/01:00/)
  assert.equal(await p.textContent('#flowAxis span:last-child'),'31:00')
  assert.equal(await cue.count(),0)
  await sendPoint('gpuRest',410,{gpuRestSec:50,dxWarmupSec:0})
  assert.match(await p.innerText('#sceneStatus'),/00:10/)
  assert.match(await cue.innerText(),/щас будет шумно!/i)
  assert(!await cue.evaluate(el=>el.classList.contains('particles')),'reduced motion')
  await sendPoint('gpuWarmup',360)
  await frame()
  assert.equal(await cue.count(),0)
  await sendPoint('gpuWarmup',361)
  await sendPoint('render',362)
  assert.match(await p.getAttribute('#flowUsageLine path','d'),/L/)
  await sendPoint('render',970)
  await sendPoint('handoff',971,{handoff:1})
  assert.equal(await p.textContent('#flowUsage'),'7%')
  assert.match(await p.textContent('#flowPhase'),/Переход/)
  await sendPoint('gpuWarmup',972)
  assert.equal(await cue.count(),0)
  await sendPoint('render',973)
  assert.equal(await p.textContent('#flowAxis span:first-child'),'00:00')
  assert.deepEqual(await p.locator('#flowMarks span').evaluateAll(ns=>ns.map(n=>n.title).slice(-4)),['DirectX 11','Переход к OpenGL','OpenGL · подготовка','OpenGL'])
  assert.equal((await p.getAttribute('#flowUsageLine path','d')).match(/L/g).length,5)
  await sendPoint('render',1573)
  assert.equal(await p.textContent('#flowAxis span:first-child'),'00:00')
  assert.match(await p.textContent('#flowMode'),/OpenGL/)
  await p.keyboard.press('Escape')
  const [fresh,legacy,memory]=await p.evaluate(()=>{
   const card={dxLoad:49,dxMode:2,dxFlowVersion:1,dxCalLoad:35,dxCalReady:0}
   const buffer={vramLimit:1,vramPlannedMiB:1024,vramProbeMiB:1024,vramRequiredMiB:1024,vramBufferMiB:1024}
   return [directXLoadSummary({results:card}),directXLoadSummary({results:{dxLoad:26,dxMode:2}}),gpuMemorySummary(buffer)]
  })
  assert.match(fresh,/Подбор нагрузки.*35%.*ByteBridge Flow 1/)
  assert.doesNotMatch(legacy,/Flow|Подбор/)
  assert.match(memory,/Проверенный объём не подтверждён/)
  assert.doesNotMatch(memory,/Проверено 1/)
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
    await msg({type:'laptopSample',sample:sample('stress',355),counters:{}})
    assert.match(await cue.innerText(),/щас будет шумно!/i)
   }
   await checkFlow(true,resume)
   assert.equal(await cue.count(),0)
  }
  assert.deepEqual(failures,[])
  console.log('Flow UI passed on desktop and laptop, including stop, escape, both palettes, warm-up, checked frame, exit and resume')
 }finally{await b.close()}
})()
