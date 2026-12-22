'use strict'
// Synthetic WebView packets only. No driver, benchmark or passport is involved.
const assert=require('node:assert/strict')
const {chromium}=require('playwright')
const url=process.env.TEST_UI||'http://127.0.0.1:3100/index.html'
;(async()=>{
 const browser=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}: {})
 try{
  const p=await browser.newPage({viewport:{width:1366,height:768},reducedMotion:'no-preference'})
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
  p.on('console',m=>{if(m.type()==='error')errors.push(m.text())})
  for(const nb of [false,true]){
   await p.goto(url)
   await p.waitForFunction(()=>window.calls[0]==='ready')
   await msg({type:'init',notebookDetected:true,options:{gpu:[1200,1800],cpu:[900]},levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],hdd:[900,3600,86400],mb:[300,1800,3600]},lowMemory:true})
   if(nb){
    await p.click('#notebook')
    const info={maker:'ASUS',model:'X550CC',batteries:[],online:true,disk:'ssd'}
    await msg({type:'laptopInfo',info})
    await msg({type:'gpuModes',name:'GT 720M',blocks:[null,null,'Нет данных']})
    await p.selectOption('#nbLevel','1')
    await p.selectOption('#nb-charger','ok')
    await p.check('#nbConsent')
    await p.click('#nbStart')
    await msg({type:'laptopStep',index:4,plan:{kind:'gpu',seconds:1200,level:1,gpuMode:2,renderWidth:1920},at:0,dxWarmupSec:0})
   }else{
    await p.click('#action')
    if(await p.isVisible('#gpuFull'))await p.click('#gpuFull')
    await p.check('input[name=testLevel][value="1"]')
    await p.check('#allowTest')
    await p.click('#dialogActions .primary')
    await msg({type:'identified',model:'GeForce GT 720M'})
    await point('idle',0,{temp:40,load:0})
    await point('vram',1,{load:0,mhz:624})
   }
   await p.evaluate(()=>document.fonts.ready)
   const sample=at=>msg({type:nb?'laptopSample':'sample',sample:{phase:'gpuRest',sec:360+at,temp:60,load:0},counters:{dualApi:1,gpuRestPlanSec:60,gpuRestSec:at}})
   await sample(47)
   assert.equal(await p.locator('.bb-noise').count(),0)
   await p.waitForTimeout(250)
   await sample(58) // Jump to assembled type within the ten-second window.
   const cue=p.locator('.bb-noise.particles')
   await cue.waitFor()
   assert.match(await cue.textContent(),/Щас будет шумно!/)
   const check=async()=>{
    await p.waitForTimeout(320)
    const area=await cue.boundingBox(),timer=await cue.locator('span').boundingBox()
    const frame=await p.screenshot({clip:{...area,height:timer.y-area.y}})
    // Count dense columns of the rendered letters, ignoring sparse background
    // stars. A DOM-only check would miss an off-centre or empty WebGL scene.
    const [left,right]=await p.evaluate(async bytes=>{
     const image=new Image()
     image.src='data:image/png;base64,'+bytes
     await image.decode()
     const c=document.createElement('canvas'),ctx=c.getContext('2d')
     const w=c.width=image.width,h=c.height=image.height
     ctx.drawImage(image,0,0)
     const pixels=ctx.getImageData(0,0,w,h).data
     const dark=document.documentElement.classList.contains('dark')
     let first=w,last=-1
     for(let x=0;x<w;x++){
      let count=0
      for(let y=0;y<h;y++){
       const i=4*(y*w+x)
       if(dark?pixels[i+2]>155:pixels[i]<165)count++
      }
      if(count>h*.04){first=Math.min(first,x);last=x}
     }
     return [first/w,last/w]
    },frame.toString('base64'))
    const scene=await p.locator('.scene').filter({has:cue}).boundingBox()
    assert(Math.abs(area.x+area.width/2-scene.x-scene.width/2)<3,'cue centred over model')
    assert(left>.005&&right<.995&&Math.abs(left+right-1)<.05,'centred, unclipped type')
    assert(right-left>.76,'type spans the model area')
   }
   await check()
   await p.click('#theme')
   await check()
   await p.setViewportSize({width:800,height:550})
   await check()
   await p.setViewportSize({width:1366,height:768})
  }
  assert.deepEqual(errors,[])
  console.log('GPU and notebook particle lettering, both palettes, resize and countdown passed')
 }finally{await browser.close()}
})()
