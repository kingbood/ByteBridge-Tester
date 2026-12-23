const assert=require('node:assert/strict')
const {chromium}=require('playwright')
const fs=require('node:fs')
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}: {})
 try{
  const p=await b.newPage({viewport:{width:1366,height:768},reducedMotion:'reduce'})
  const failures=[]
  p.on('pageerror',e=>failures.push(e.message))
  p.setDefaultTimeout(7000)
  await p.addInitScript(()=>{
   localStorage.setItem('bb.tester.presentation.v1','1')
   const bridge=window.chrome.webview=new EventTarget()
   window.calls=[]
   bridge.postMessage=m=>calls.push(m)
   window.packet=data=>bridge.dispatchEvent(new MessageEvent('message',{data}))
  })
  const msg=data=>p.evaluate(m=>packet(m),data)
  const png=process.env.FLOW_FRAME?fs.readFileSync(process.env.FLOW_FRAME).toString('base64'):
    await p.evaluate(()=>document.createElement('canvas').toDataURL().split(',')[1])
  const text=id=>p.textContent('#flow'+id)
  const axis=()=>p.locator('#flowAxis span').allTextContents()
  const labels=()=>p.locator('#flowStats .flowRow:visible span').allTextContents()
  const snap=async label=>{
   if(process.env.FLOW_SHOTS)await p.screenshot({path:process.env.FLOW_SHOTS+'/'+label+'.png'})
  }
  await p.goto(url)
  await p.waitForFunction(()=>window.calls[0]?.action==='ready')
  await msg({type:'init',kind:'gpu',options:{gpu:[1200,1800]},levels:{gpu:[1200,2700,5400]},lowMemory:true})
  await p.check('input[name=testLevel][value="1"]')
  await p.check('#allowTest')
  await p.click('#dialogActions .primary')
  const name='NVIDIA GeForce RTX 2060 SUPER'
  await msg({type:'identified',model:name})
  await p.evaluate(()=>document.fonts.ready)
  const point=(phase,sec,s={},v={})=>msg({type:'sample',sample:{phase,sec,temp:64,load:97,...s},counters:{dualApi:1,gpuRestPlanSec:60,gpuRestSec:sec>=360?60:0,...v}})
  const frames={dxFrames:122,dxErrors:0,dxTrackedCore:1,sceneFrames:244,sceneFps:146.24,sceneMin:88,sceneMax:152,
   sceneAvg:141.22,sceneMs:6.84,gpuUsedMiB:2140,gpuTotalMiB:8192,fan0Pct:68,gpuCorePeakMv:1020,thermalFlags:0,powerFlags:0,
   dxWarmupSec:10,stopC:90,apiDuration:600,apiSec:100}
  const sensor={temp:74,load:100,mhz:1859.68,memoryMhz:7000.32,watts:175,rpm:1625,rate:73,hotspot:86,memoryC:78}
  const tick=['00:00','05:00','10:00','15:00','20:00','25:00','31:00']
  assert.deepEqual(await axis(),tick)
  assert.equal(await p.locator('#flowUsageLine path').count(),0)
  await point('idle',0,{temp:40,load:0})
  await point('vram',1,{temp:42,load:11})
  await point('stress',120,{temp:47,load:64},{vramErrors:0,computeErrors:0,integerErrors:0})
  await point('gpuWarmup',360)
  await msg({type:'preview',png})
  await p.waitForSelector('#flowScene:visible')
  assert.equal(await text('Health'),'Ожидание данных')
  assert.equal(await text('Mode'),'DirectX 11 · 1920 × 1080')
  assert.deepEqual(await labels(),['Загрузка GPU','Температура GPU'])
  assert.deepEqual(await axis(),tick)
  await point('render',370,{load:0,rpm:0,watts:0},{...frames,dxFrames:0,fan0Pct:0,sceneFps:0})
  assert.equal(await text('Health'),'Ожидание данных')
  assert.match(await text('Stats'),/0 Вт/)
  await point('render',371,{load:0,watts:null},{...frames,apiSec:11})
  assert.match(await text('Stats'),/ПотреблениеНет данных/)
  assert.equal(await text('Health'),'Ошибок не обнаружено')
  await point('render',372,sensor,{...frames,apiSec:12})
  assert.deepEqual(await labels(),['Загрузка GPU','Температура GPU','Hotspot','Температура VRAM','Потребление','Частота ядра',
    'Частота памяти','Видеопамять','Вентиляторы','FPS','Ошибки'])
  assert.match(await text('Stats'),/1860 МГц.*7000 МГц.*2140 \/ 8192 МиБ.*146,2/)
  for(const [delta,s,v,expected] of [
    [1,{mhz:360},{},'Ошибок не обнаружено'],
    [2,{},{thermalFlags:1},'Обнаружен троттлинг'],
    [3,{temp:88},{gpuResting:1,thermalFlags:1},'Повышенная температура'],
    [4,{temp:88},{gpuResting:1,thermalFlags:1,dxErrors:1},'Обнаружены ошибки'],
    [5,{temp:90,gpuCooling:true},{thermalFlags:1,dxErrors:1},'Защитная остановка'],
    [6,{temp:null},{},'Нет температуры GPU']
  ]){
   await point('render',372+delta,{...sensor,...s},{...frames,apiSec:12+delta,...v})
   assert.equal(await text('Health'),expected)
   if(delta===4)assert.match(await text('Warnings'),/Повышенная температура.*троттлинг/)
  }
  await p.click('#flowAdvanced')
  assert.match(await text('Extra'),/Проверено пар122.*1020 мВ.*1625 об\/мин.*12 °C|Проверено пар122.*1020 мВ.*1625 об\/мин/)
  await p.click('#flowSimple')
  // Independent, explicitly synthetic preview run. This UI fixture never
  // creates an attachment, calls a driver or counts towards test evidence.
  await p.evaluate(({name,frames,sensor})=>{
   const live=document.getElementById('dxLive')
   FlowHUD.reset(live)
   FlowHUD.begin(live,1200,660)
   for(let t=0;t<851;t++){
    const phase=t===0?'idle':t<120?'vram':t<360?'stress':t<370?'gpuWarmup':'render'
    const load=t<1?0:t<120?32+6*Math.cos(t/5):t<360?58+8*Math.sin(t/12):t<370?(t-360)*10:99+Math.cos(t/2)
    const temp=39+16*(1-Math.exp(-t/85))+19*(1-Math.exp(-Math.max(t-360,0)/80))+Math.sin(t/13)
    FlowHUD.sample(live,{...sensor,phase,sec:t+(t>=360?60:0),temp,load},{dualApi:1,gpuRestPlanSec:60,computeErrors:0,vramErrors:0,integerErrors:0,...frames,apiSec:t-360},1920,name)
   }
   FlowHUD.frame(live)
  },{name,frames,sensor})
  await point('render',851,sensor,{...frames,apiSec:491,dxFrames:35113,sceneFrames:70226})
  assert.equal(await p.locator('#flowSteps .step').count(),7)
  const noCommands=()=>p.evaluate(()=>window.calls.filter(m=>['cancel','flowFullscreen','start'].includes(m.action)).length)
  assert.equal(await noCommands(),1)
  const before=await p.locator('#flowTempLine').innerHTML()
  const checkBoxes=async()=>{
   const errors=await p.evaluate(()=>{
    const box=id=>document.getElementById('flow'+id).getBoundingClientRect()
    const result=[]
    // The preview deliberately extends under the panels. The controls
    // themselves must never overlap, and the checked image stays square.
    const host=box('Frame'),live=document.querySelector('#flowFrame canvas')
    const ring=live.getBoundingClientRect()
    // The studio keeps the system meters above the scene in both modes.
    const header=document.querySelector('body.studio.flowOpen header').getBoundingClientRect()
    const size=Math.min(.74*innerWidth,1.45*innerHeight)
    if(Math.abs(ring.width-size)>.2||Math.abs(ring.height-size)>.2||
       Math.abs(ring.x+ring.width/2-innerWidth/2)>.2||Math.abs(ring.y+ring.height/2-(innerHeight+header.bottom)/2)>.2||
       header.height<=0||host.top!==header.bottom||host.width!==innerWidth||host.bottom!==innerHeight||getComputedStyle(live).objectFit!=='contain')
     result.push('unexpected ring scale or aspect')
    if(getComputedStyle(document.getElementById('flowFrame'),'::after').backgroundImage!=='none')
     result.push('overlay behind indicators')
    const list=['Data','Cycle','Full','Theme','Stop','Chart']
    for(const [i,id] of list.entries()){
     const r=box(id)
     if(r.x<-.2||r.y<-.2||r.right>innerWidth+.2||r.bottom>innerHeight+.2)result.push(id+' offscreen')
     for(const other of list.slice(i+1)){
      const s=box(other)
      if(Math.min(r.right,s.right)-Math.max(r.left,s.left)>.2&&Math.min(r.bottom,s.bottom)-Math.max(r.top,s.top)>.2)
       result.push(id+' overlaps '+other)
     }
    }
    for(const el of document.querySelectorAll('#flowStats b,#flowExtra b,#flowModel,#flowMode,#flowScroll,.flowPanel,#flowSwitch')){
     if(el.clientWidth&&el.scrollWidth>el.clientWidth+1)result.push('overflow '+(el.id||el.textContent))
    }
    if([...document.querySelectorAll('#flowAxis span')].some((e,i,a)=>i&&e.getBoundingClientRect().left<a[i-1].getBoundingClientRect().right))
     result.push('axis collisions')
    return result
   })
   assert.deepEqual(errors,[],JSON.stringify({viewport:p.viewportSize(),errors}))
  }
  for(const [width,height] of [[1366,768],[1920,1080],[2560,1440],[3840,2160],[1280,720],[1192,788],[800,570],[1093,614],[910,512]]){
   await p.setViewportSize({width,height})
   await p.waitForTimeout(70)
   await checkBoxes()
   if([800,1366,1920].includes(width))await snap('dx-'+width)
   await p.click('#flowAdvanced')
   await checkBoxes()
   if(width===1920)await snap('dx-details')
   await p.click('#flowSimple')
  }
  assert.equal(await noCommands(),1)
  assert.equal(await p.locator('#flowTempLine').innerHTML(),before)
  await p.setViewportSize({width:1366,height:768})
  await p.waitForTimeout(100)
  const box=await p.locator('#flowPlot').boundingBox()
  await p.mouse.move(box.x+box.width*.36,box.y+10)
  await p.waitForSelector('#flowHint:visible')
  assert.match(await text('Hint'),/DirectX 11.*\nТемпература.*\nЗагрузка/)
  await snap('dx-hover')
  await p.mouse.move(box.x+box.width*.95,box.y+10)
  assert(!await p.isVisible('#flowHint'))
  await msg({type:'identified',model:'ASUS ROG STRIX NVIDIA GeForce RTX 4090 OC WHITE GAMING 24GB GDDR6X Limited Edition'})
  await point('handoff',971,{temp:75,load:3},{glRunning:1,handoff:1})
  assert.match(await text('Mode'),/→ OpenGL/)
  await point('gpuWarmup',973,{temp:75,load:64},{glRunning:1,apiSec:0,apiDuration:600})
  assert.equal(await text('Health'),'Ожидание данных')
  await point('render',977,sensor,{...frames,glRunning:1,apiSec:4,dxWarmupSec:3})
  assert.equal(await text('Mode'),'OpenGL · 1920 × 1080')
  await checkBoxes()
  assert.deepEqual(await axis(),tick)
  await p.click('#flowTheme')
  await p.waitForTimeout(300)
  await checkBoxes()
  await snap('gl-light')
  await point('afterGl',1576,{load:1},{glRunning:1})
  assert(!await p.isVisible('#flowScene'))
  assert(await p.isVisible('#flowChart'))
  await point('warmVram',970,{load:2},{glExtensionSec:608,dxWarmupSec:10})
  await point('bench',1090,{load:55},{glExtensionSec:608,dxWarmupSec:10})
  assert.deepEqual(await axis(),tick)
  assert.equal(await p.locator('#flowNow').evaluate(e=>e.style.left),'93.5484%')
  await point('bench',1210,{load:55},{glExtensionSec:608,dxWarmupSec:10})
  assert.equal(await p.locator('#flowNow').evaluate(e=>e.style.left),'100%')
  assert.equal(await p.locator('#flowMarks span').last().getAttribute('title'),'Бенчмарк')
  assert.equal(await noCommands(),1)
  await p.evaluate(()=>FlowHUD.end(document.getElementById('dxLive'),{state:'incomplete',severity:'critical',reason:'Потерян датчик GPU.'}))
  assert.equal(await text('Outcome'),'Защитная остановка')
  for(const base of [1200,1800,2700,5400])for(const extra of [0,600,660]){
   const result=await p.evaluate(({base,extra})=>{
    const canvas=document.getElementById('dxLive')
    FlowHUD.begin(canvas,base,extra)
    const line=document.getElementById('flowNow')
    const at=[]
    for(const sec of [0,60,base/10,base*.3]){
     FlowHUD.sample(canvas,{phase:sec?'vram':'idle',sec,load:0,temp:52},{dualApi:extra?1:0,gpuRestPlanSec:extra===660?60:0},1920,'GPU')
     at.push(parseFloat(line.style.left))
    }
    return {at,axis:document.querySelector('#flowAxis span:last-child').textContent,expected:time(base+extra)}
   },{base,extra})
   assert.equal(result.axis,result.expected)
   assert(result.at.every((x,i)=>Math.abs(x-100*[0,60,base/10,base*.3][i]/(base+extra))<.001))
  }
  assert.deepEqual(failures,[])
  console.log('Flow panel, critical priority, gaps, readings, mixed API timeline, all levels and nine layouts passed')
 }finally{await b.close()}
})()
