// Source-only browser test. No native test, camera, microphone, audio output or network.
const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const path=require('node:path')
const fs=require('node:fs')
const ui=path.resolve(__dirname,'../Tester/ui'),origin='http://127.0.0.1:3100'
const out=process.env.BB_NOTEBOOK_SHOTS
const parts=['screen','keyboard','touchpad','speakers','camera','mic','wifi','bluetooth','hinges','charger']
const zero={colors:0,keys:0,clicks:0,movement:0,audio:0}
const manual=Object.fromEntries([...parts,'ports'].map(k=>[k,'unknown']))
;(async()=>{
 const b=await chromium.launch({executablePath:process.env.CHROME||undefined,
  args:['--disable-background-networking','--mute-audio']})
 try{
  const p=await b.newPage({viewport:{width:1028,height:602},reducedMotion:'reduce',serviceWorkers:'block'})
  const errors=[]
  p.setDefaultTimeout(13000)
  p.on('pageerror',err=>{errors.push(err.message);console.error(err.message)})
  // Fulfil requests from a fixed directory without opening a listening socket.
  await p.route('**/*',async r=>{
   const url=new URL(r.request().url()),name=url.pathname.slice(1)
   if(url.origin!==origin||!/^[a-zA-Z0-9._-]+$/.test(name)||name.includes('..'))return r.abort()
   const file=path.join(ui,name)
   if(!fs.existsSync(file))return r.abort()
   if(name==='index.html'){
    let html=fs.readFileSync(file,'utf8')
    // Allow testing the two source assets before wiring up the main entry point.
    if(!html.includes('notebook-inspect.js'))html=html.replace('</head>','<script defer src="notebook-inspect.js"></script></head>')
    if(!html.includes('notebook-inspect.css'))html=html.replace('</head>','<link rel="stylesheet" href="notebook-inspect.css"></head>')
    return r.fulfill({body:html,contentType:'text/html; charset=utf-8'})
   }
   return r.fulfill({path:file})
  })
  await p.addInitScript(()=>{
   localStorage.setItem('bb.tester.presentation.v1','1')
   window.actions=[]
   window.recordingAttempts=0
   const blocked=()=>{window.recordingAttempts++;return Promise.reject(new Error('Real media disabled in tests'))}
   if(navigator.mediaDevices)navigator.mediaDevices.getUserMedia=blocked
   HTMLMediaElement.prototype.play=blocked
   window.tones=[]
   const node=props=>({...props,connect(){}})
   window.AudioContext=window.webkitAudioContext=class{
    currentTime=0
    destination={maxChannelCount:2}
    constructor(){
     this.data={closed:false,gain:0}
     window.tones.push(this.data)
    }
    resume(){return window.audioFailure?Promise.reject(new Error('Mock failure')):Promise.resolve()}
    close(){this.data.closed=true;return Promise.resolve()}
    createOscillator(){
     const osc=node({frequency:{},start(){},stop(end){
      if(end&&!window.holdTone)queueMicrotask(()=>osc.onended?.())
     }})
     return osc
    }
    createGain(){
     const record=v=>{this.data.gain=Math.max(this.data.gain,v)}
     return node({gain:{setValueAtTime:record,linearRampToValueAtTime:record}})
    }
    createStereoPanner(){
     const data=this.data
     return node({pan:{set value(v){data.side=v}}})
    }
   }
   const host=window.chrome.webview=new EventTarget()
   window.dispatchNative=data=>host.dispatchEvent(new MessageEvent('message',{data}))
   host.postMessage=data=>window.actions.push(data)
  })
  await p.goto(origin+'/index.html')
  await p.waitForFunction(()=>window.actions?.[0]?.action==='ready'&&window.NotebookInspect)
  await p.evaluate(()=>window.dispatchNative({type:'init',notebookDetected:true,portable:true,lowMemory:true,maxCpuThreads:4,
   cpuProfiles:['auto','fpu','sse2','avx'],options:{gpu:[1200],cpu:[900],ram:[900],mb:[0],ssd:[60],hdd:[120]},
   levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],
    hdd:[900,3600,86400],mb:[300,1800,3600]}}))

  const get=id=>p.locator('#ni-'+id)
  const field=(k,v)=>p.locator('[data-ni-'+k+'="'+v+'"]')
  const go=id=>get(id).click()
  const select=part=>field('part',part).click()
  const mark=value=>field('value',value).click()
  const pressed=async value=>assert.equal(await field('value',value).getAttribute('aria-pressed'),'true')
  const end=()=>p.evaluate(()=>window.complete)
  const open=async options=>{
   await p.evaluate(opts=>{window.complete=window.NotebookInspect.open(opts)},options)
   await get('menu').waitFor()
   await p.evaluate(()=>document.fonts.ready)
  }
  async function size(width,height,dark){
   await p.setViewportSize({width,height})
   await p.evaluate(d=>document.documentElement.classList.toggle('dark',d),dark)
   await frames()
  }
  const frames=()=>p.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>r()))))
  async function shot(name){
   if(!out)return
   fs.mkdirSync(out,{recursive:true})
   await p.mouse.move(0,0)
   await frames()
   await p.screenshot({path:path.join(out,'notebook-'+name+'.png'),animations:'disabled'})
  }
  const layout=async()=>{
   const fails=await p.evaluate(()=>{
    const dialog=document.querySelector('#notebookInspect')
    const list=[dialog,...dialog.querySelectorAll('.ni-body,#ni-menu,.ni-content,#ni-work,.ni-feedback,.ni-footer,#ni-keyboard')]
    return list.filter(n=>n.clientWidth&&
     (n.scrollHeight>n.clientHeight+1||n.scrollWidth>n.clientWidth+1))
     .map(n=>[n.id||n.className,n.clientWidth,n.scrollWidth,n.clientHeight,n.scrollHeight])
   })
   assert.deepEqual(fails,[],(await get('name').textContent())+' '+JSON.stringify(p.viewportSize())+' '+JSON.stringify(fails))
  }
  if(await p.locator('#notebook').isVisible())await p.click('#notebook')
  const initialManual={...manual,ports:'issue'}
  await open({manual:initialManual,full:true})
  await pressed('unknown')
  await size(1028,602,true)
  await shot('screen')
  await layout()
  await go('colors')
  await frames()
  const fill=p.locator('#notebookColors')
  const box=await fill.boundingBox()
  assert.equal(box.width,1028);assert.equal(box.height,602)
  const oldY=(await get('stop').boundingBox()).y
  await go('move')
  assert((await get('stop').boundingBox()).y<oldY)
  const fills=new Set()
  for(let i=0;i<5;i++){
   await frames()
   fills.add(await fill.evaluate(e=>e.style.background))
   assert(await get('stop').isVisible())
   await go('forward')
  }
  assert.equal(fills.size,5)
  await p.keyboard.press('Escape')
  assert(await fill.isHidden())
  assert.match(await get('counter').innerText(),/5 из 5/)
  await pressed('unknown')
  await field('color',2).click()
  await go('stop')
  await mark('ok')
  await go('next')
  await p.keyboard.press('x')
  assert.match(await get('counter').innerText(),/ 0$/)
  await get('keyboard').click()
  for(const key of ['a','b','a','Space','ArrowLeft','Enter','ArrowLeft'])await p.keyboard.press(key)
  assert.match(await get('counter').innerText(),/ 5$/)
  await pressed('unknown')
  await size(1366,720,false)
  await layout()
  await shot('keyboard')
  await p.keyboard.press('Escape')
  await p.keyboard.press('z')
  assert.match(await get('counter').innerText(),/ 5$/)
  await mark('issue')
  await select('touchpad')
  const pad=get('pad'),rect=await pad.boundingBox()
  await p.mouse.move(rect.x+15,rect.y+10)
  await p.mouse.move(rect.x+75,rect.y+40)
  await pad.click()
  await pad.click({button:'right'})
  await pad.click()
  assert.match(await get('counter').innerText(),/3 из 3/)
  await pressed('unknown')
  await select('speakers')
  assert.deepEqual(await p.evaluate(()=>window.tones),[])
  for(const side of [0,0,1])await field('channel',side).click()
  assert.match(await get('counter').innerText(),/2 из 2/)
  const mock=await p.evaluate(()=>window.tones)
  assert.deepEqual(mock.map(t=>t.side),[-1,-1,1])
  assert(mock.every(t=>t.closed&&t.gain>0&&t.gain<=.03))
  await pressed('unknown')
  await select('camera')
  await select('mic')
  await pressed('unknown')
  await go('save')
  assert.deepEqual(await end(),{manual:{...initialManual,screen:'ok',keyboard:'issue'},
   tests:{colors:5,keys:5,movement:1,clicks:2,audio:2}})
  await open({part:'speakers',initial:{tests:{...zero,audio:3,clicks:-1,keys:1.2,colors:'5'}}})
  assert.equal(await get('name').innerText().then(s=>s.toLowerCase()),'динамики')
  await p.evaluate(()=>{window.audioFailure=true})
  await field('channel',0).click()
  assert.match(await get('audio-note').innerText(),/не завершён/)
  await p.evaluate(()=>{window.audioFailure=false;window.holdTone=true})
  await field('channel',1).click()
  await select('charger')
  await go('save')
  assert.deepEqual(await end(),{manual,tests:zero})
  assert(await p.evaluate(()=>window.tones.every(t=>t.closed)))
  await open({part:'keyboard',manual:{camera:'invalid',screen:'issue'},initial:{...zero,keys:23}})
  await get('keyboard').click()
  await p.keyboard.press('q')
  assert.match(await get('counter').innerText(),/ 23$/)
  await go('reset')
  assert.match(await get('counter').innerText(),/ 0$/)
  await select('screen')
  await pressed('issue')
  await mark('unknown')
  await go('save')
  assert.deepEqual(await end(),{manual,tests:zero})
  await open({full:true})
  for(const [w,h,dark] of [[800,540,false],[800,540,true],[1028,602,false],[1366,720,true]]){
   await size(w,h,dark)
   for(const k of parts){
    await field('part',k).evaluate(b=>b.click())
    await layout()
    if(k==='wifi'&&w===800&&!dark)await shot('compact')
   }
  }
  await go('close')
  assert.equal(await end(),null)
  await open({part:'camera'})
  await p.keyboard.press('Escape')
  assert.equal(await end(),null)
  assert.equal(await p.evaluate(()=>window.recordingAttempts),0)
  assert.deepEqual(errors,[])
  console.log('Notebook inspection OK: five solid fills, scoped physical keys, pad movement, distinct clicks, mock stereo, explicit manual answers, compact layout and both themes.')
 }finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
