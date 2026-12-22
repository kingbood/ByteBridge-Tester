'use strict'
// Synthetic WebView packets only. No driver, benchmark or passport is involved.
const assert=require('node:assert/strict')
const {chromium}=require('playwright')
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
;(async()=>{
 const browser=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}: {})
 try{
  const p=await browser.newPage({viewport:{width:1366,height:768},reducedMotion:'reduce'})
  const errors=[]
  p.on('pageerror',e=>errors.push(e.message))
  p.setDefaultTimeout(10000)
  await p.addInitScript(()=>{
   localStorage.setItem('bb.tester.presentation.v1','1')
   const bridge=window.chrome.webview=new EventTarget()
   window.calls=[]
   bridge.postMessage=m=>calls.push(m.action)
   window.packet=data=>bridge.dispatchEvent(new MessageEvent('message',{data}))
  })
  const msg=data=>p.evaluate(m=>window.packet(m),data)
  const point=(phase,sec,s={},v={})=>msg({type:'sample',sample:{phase,sec,temp:62,load:93,...s},
   counters:{dualApi:1,gpuRestPlanSec:60,gpuRestSec:sec>=360?60:0,...v}})
  const mode=async advanced=>{
   assert.equal(await p.getAttribute('#flowAdvanced','aria-pressed'),String(advanced))
   assert.equal(await p.getAttribute('#flowSimple','aria-pressed'),String(!advanced))
   assert.equal(await p.isVisible('#flowDetails'),advanced)
  }
  const layout=async (overlay=false)=>{
   const issues=await p.evaluate(overlay=>{
    const issues=[]
    const ids=overlay?['#flowData','#flowCycle','#flowStop','#flowChart']:['#flowData','.grid .control','#flowChart']
    const nodes=ids.map(s=>document.querySelector(s))
    for(const [i,n] of nodes.entries()){
     const r=n.getBoundingClientRect()
     if(!r.width||!r.height||r.left<-.5||r.top<-.5||r.right>innerWidth+.5||r.bottom>innerHeight+.5)issues.push([ids[i],'outside viewport',r.toJSON()])
     for(let j=i+1;j<nodes.length;j++){
      const b=nodes[j].getBoundingClientRect()
      if(Math.min(r.right,b.right)-Math.max(r.left,b.left)>.5&&Math.min(r.bottom,b.bottom)-Math.max(r.top,b.top)>.5)
       issues.push([ids[i],'overlaps',ids[j]])
     }
    }
    for(const n of document.querySelectorAll('#flowScroll,#flowStats b,#flowExtra b,#flowSwitch,#steps .step')){
     if(n.clientWidth&&n.scrollWidth>n.clientWidth+1)issues.push(['overflow',n.id||n.textContent])
    }
    return issues
   },overlay)
   assert.deepEqual(issues,[],JSON.stringify({viewport:p.viewportSize(),issues}))
  }
  await p.goto(url)
  await p.waitForFunction(()=>window.calls[0]==='ready')
  await msg({type:'init',options:{gpu:[1200,1800],cpu:[900]},levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400]},lowMemory:true})
  const panel=await p.waitForSelector('#flowScene #flowData',{state:'attached'})
  assert(!await panel.isVisible())
  await p.click('#action')
    if(await p.isVisible('#gpuFull'))await p.click('#gpuFull')
  await p.check('input[name=testLevel][value="1"]')
  await p.check('#allowTest')
  await p.click('#dialogActions .primary')
  await msg({type:'identified',model:'GeForce GT 720M'})
  await point('idle',0,{temp:40,load:0})
  await point('vram',1,{load:0,mhz:624})
  await p.evaluate(()=>document.fonts.ready)
  const chart=await p.waitForSelector('main > #flowChart')
  const history=await p.getAttribute('#flowTempLine path','d')
  const docked=async overlay=>{
   const target=overlay?'#flowScene':'body.studio .grid'
   assert.equal(await p.locator('#flowData').count(),1)
   assert(await panel.evaluate((node,target)=>node===document.querySelector(target+' #flowData'),target))
   assert(await panel.isVisible())
   assert(await chart.evaluate((node,overlay)=>node===document.querySelector((overlay?'#flowScene':'main')+' > #flowChart'),overlay))
   assert.equal(await p.textContent('#flowAxis span:last-child'),'31:00')
   assert((await p.getAttribute('#flowTempLine path','d')).startsWith(history),'first readings disappeared')
  }
  await docked(false)
  await mode(false)
  assert.equal(await p.locator('#steps .step').count(),7)
  assert(await p.isVisible('#picture canvas'))
  assert.match(await p.textContent('#flowModel'),/720M/)
  assert.match(await p.innerText('#flowStats'),/0%/)
  assert.doesNotMatch(await p.innerText('#flowStats'),/Hotspot|Потребление|Нет данных/)
  await point('stress',120,{watts:0,mhz:624})
  assert.match(await p.innerText('#flowStats'),/0 Вт/)
  await point('stress',121,{watts:null,mhz:624})
  assert.match(await p.innerText('#flowStats'),/Потребление\s*Нет данных/)
  for(const [width,height] of [[800,550],[1366,768]]){
   await p.setViewportSize({width,height})
   await p.waitForTimeout(100)
   await layout()
   await p.click('#flowAdvanced')
   await mode(true)
   await layout()
   await p.click('#theme')
   assert.equal(await p.evaluate(()=>document.documentElement.classList.contains('dark')),width===1366)
   await mode(true)
   await p.click('#flowSimple')
   await mode(false)
  }
  await p.click('#flowAdvanced')
  await point('gpuRest',360,{load:0},{gpuRestSec:0})
  await point('gpuWarmup',360)
  const png=await p.evaluate(()=>document.createElement('canvas').toDataURL().split(',')[1])
  await msg({type:'preview',png})
  await p.waitForSelector('#flowScene:visible')
  const frames={dxFrames:122,dxErrors:0,sceneFps:23.1,dxWarmupSec:3,apiSec:4,apiDuration:600}
  await point('render',364,{rate:11.5},frames)
  await docked(true)
  await mode(true)
  assert.match(await p.textContent('#flowMode'),/DirectX 11/)
  assert.match(await p.textContent('#flowExtra'),/Проверено пар122/)
  await p.keyboard.press('Escape')
  await docked(false)
  await mode(true)
  await p.click('#flowExpand')
  await docked(true)
  await mode(true)
  await p.click('#flowSimple')
  await point('handoff',964,{load:1},{glRunning:1,handoff:1})
  await point('gpuWarmup',966,{load:88},{glRunning:1,apiSec:0,apiDuration:600})
  await point('render',970,{load:99},{...frames,glRunning:1})
  await docked(true)
  await mode(false)
  assert.match(await p.textContent('#flowMode'),/OpenGL/)
  await layout(true)
  await point('render',971,{temp:null},{...frames,apiSec:5,glRunning:1})
  assert.match(await p.textContent('#flowHealth'),/Нет температуры GPU/)
  await point('afterGl',1570,{load:2},{glRunning:1})
  await point('warmVram',964,{load:63},{glExtensionSec:608,dxWarmupSec:3})
  await docked(false)
  await mode(false)
  assert(!await p.isVisible('#flowScene'))
  await point('bench',1203,{load:78},{glExtensionSec:608,dxWarmupSec:3})
  assert.equal(await p.locator('#flowNow').evaluate(e=>e.style.left),'100%')
  assert.deepEqual(await p.evaluate(()=>calls.filter(x=>['start','cancel','flowFullscreen'].includes(x))),['start'])
  await p.click('#action')
  assert.equal(await p.evaluate(()=>calls.filter(x=>x==='cancel').length),1)
  await msg({type:'cancelled'})
  await p.click('#tabs [data-kind=cpu]')
  assert(await p.isVisible('body.studio #partPanel'))
  assert.equal(await p.locator('body.gpuDashboard').count(),0)
  assert(await panel.evaluate(node=>node===document.querySelector('#flowScene #flowData')))
  assert(!await panel.isVisible())
  assert.deepEqual(errors,[])
  console.log('GPU studio panel, modes, theme, missing readings, sizes, Esc, DX11 to OpenGL, shared history and cleanup passed')
 }finally{await browser.close()}
})()
