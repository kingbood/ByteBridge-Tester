// Standalone I/O wizard checks, using only the source UI and a synthetic host.
// CHROME may point at an installed browser; set BB_BOARD_SHOTS to save two previews.
const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const path=require('node:path')
const fs=require('node:fs')
const ui=path.resolve(__dirname,'../Tester/ui'),origin='http://127.0.0.1:3100'
const out=process.env.BB_BOARD_SHOTS
const allTypes=[
 ['UsbA','UsbC','Card','Ps2'],['Hdmi','Dp','Vga','Dvi'],['Audio','Mic'],
 ['Lan','Wifi','Bt'],['Sata','M2','Pcie','Dimm','Fan','Front','Power']
]
const before={format:2,channels:{usb:['prior','mouse'],display:['screen'],card:[],audio:[],lan:[]}}
const after={...before,channels:{...before.channels,usb:['mouse','prior','second']}}
const display={...after,channels:{...after.channels,display:['screen','monitor']}}
;(async()=>{
 const b=await chromium.launch({executablePath:process.env.CHROME||undefined,
  args:['--disable-background-networking']})
 try{
  const p=await b.newPage({viewport:{width:1028,height:602},reducedMotion:'reduce',serviceWorkers:'block'})
  const errors=[]
  p.setDefaultTimeout(7500)
  p.on('pageerror',err=>{errors.push(err.message);console.error(err.message)})
  // Fulfil requests from a fixed directory without opening a listening socket.
  await p.route('**/*',async r=>{
   const url=new URL(r.request().url()),name=url.pathname.slice(1)
   if(url.origin!==origin||!/^[a-zA-Z0-9._-]+$/.test(name)||name.includes('..'))return r.abort()
   const file=path.join(ui,name)
   if(!fs.existsSync(file))return r.abort()
   return r.fulfill({path:file})
  })
  await p.addInitScript(()=>{
   localStorage.setItem('bb.tester.presentation.v1','1')
   window.actions=[]
   const host=window.chrome.webview=new EventTarget()
   window.dispatchNative=data=>host.dispatchEvent(new MessageEvent('message',{data}))
   host.postMessage=data=>window.actions.push(data)
  })
  await p.goto(origin+'/index.html')
  await p.waitForFunction(()=>window.actions?.[0]?.action==='ready'&&window.BoardPorts)
  await p.evaluate(()=>window.dispatchNative({type:'init',portable:true,lowMemory:true,maxCpuThreads:4,
   cpuProfiles:['auto','fpu','sse2','avx'],options:{gpu:[1200],cpu:[900],ram:[900],mb:[0],ssd:[60],hdd:[120]},
   levels:{gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],
    hdd:[900,3600,86400],mb:[300,1800,3600]}}))
  const el=id=>p.locator('#bp-'+id)
  const field=(k,v)=>p.locator('[data-bp-'+k+'="'+v+'"]')
  const hit=(k,v)=>field(k,v).click()
  const go=id=>el(id).click()
  const pressed=(k,v)=>field(k,v).getAttribute('aria-pressed')
  const result=()=>p.evaluate(()=>window.completed)
  const open=async({snapshots=[],initial=null,full=false}={})=>{
   await p.evaluate(options=>{
    window.completed=window.BoardPorts.open({...options,probe:async()=>{
     const next=options.snapshots.shift()
     if(next==='error')throw new Error('test: no sensor')
     if(next==='delay')return new Promise(resolve=>{window.finishProbe=resolve})
     return next
    }})
   },{snapshots,initial,full})
   await el('probe').waitFor({state:'attached'})
   await p.waitForFunction(()=>document.querySelector('#bp-probe')?.getAttribute('aria-busy')==='false')
   await p.evaluate(()=>document.fonts.ready)
  }
  const screen=async(width,height,dark)=>{
   await p.setViewportSize({width,height})
   await p.evaluate(d=>document.documentElement.classList.toggle('dark',d),dark)
   await p.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>r()))))
   const overflows=await p.evaluate(()=>{
    const failures=[]
    const dialog=document.querySelector('#boardPorts')
    for(const node of dialog.querySelectorAll('.bp-body,.bp-head,.bp-footer,.bp-answer,.bp-stage,#bp-choices button')){
     if(node.clientWidth+1<node.scrollWidth)failures.push([node.id||node.className,node.clientWidth,node.scrollWidth])
     if(innerHeight>=602&&innerWidth>=1028&&node.clientHeight+1<node.scrollHeight)
      failures.push([node.id||node.className,node.clientHeight,node.scrollHeight])
    }
    const box=dialog.getBoundingClientRect()
    if(box.x<0||box.y<0||box.right>innerWidth||box.bottom>innerHeight)failures.push('viewport')
    return failures
   })
   assert.deepEqual(overflows,[],[width,height,dark,JSON.stringify(overflows)].join(' '))
  }
  const shot=async name=>{
   if(!out)return
   fs.mkdirSync(out,{recursive:true})
   await p.mouse.move(0,0)
   await p.screenshot({path:path.join(out,'ports-'+name+'.png'),animations:'disabled'})
  }
  const pixels=()=>p.evaluate(()=>{
   const c=document.querySelector('#boardPorts canvas')
   const data=c.getContext('2d').getImageData(0,0,c.width,c.height).data
   let hash=0
   for(let i=3;i<data.length;i+=4)hash=(Math.imul(hash,31)+data[i])>>>0
   return hash
  })
  await p.click('#tabs [data-kind=mb]')
  await open({snapshots:[before,before,{...before,channels:{usb:['mouse','prior']}},after,after,display],full:true})
  assert.equal(await pressed('format',2),'true')
  assert(await el('done').isDisabled())
  assert(await field('status',3).isDisabled())
  await go('snap')
  await go('snap')
  assert.equal(await el('probe').getAttribute('data-phase'),'same')
  assert(await field('status',3).isDisabled())
  await go('snap')
  assert.equal(await el('probe').getAttribute('data-phase'),'detected')
  assert(await el('done').isDisabled())
  await hit('status',3)
  await hit('status',4)
  await go('add')
  assert(await field('status',3).isDisabled())
  assert.equal(await pressed('number',2),'true')
  await screen(1028,602,false)
  await screen(1028,602,true)
  await shot('laptop')
  const usb=await pixels()
  assert(usb)
  assert.equal(usb,await pixels())
  await hit('group',1)
  await hit('format',1)
  await go('snap')
  await go('snap')
  await hit('status',3)
  assert.notEqual(usb,await pixels())
  await screen(1028,602,true)
  await screen(1366,720,true)
  await screen(1366,720,false)
  await shot('desktop')
  await hit('status',5)
  assert(await el('confirm').isDisabled())
  await p.keyboard.press('Escape')
  assert.equal(await pressed('status',3),'true')
  await hit('status',5)
  await el('verified').check()
  await go('confirm')
  assert.equal(await pressed('status',5),'true')
  await go('overview')
  await hit('goto','UsbA1')
  await hit('number',2)
  await hit('status',2)
  await go('done')
  assert.deepEqual(await result(),{ports:{UsbA1:4,UsbA2:2,Hdmi1:5},format:1})

  await open({snapshots:[before,'delay'],full:true})
  await go('snap')
  await hit('type','UsbC')
  await p.evaluate(data=>window.finishProbe(data),after)
  assert(await field('status',3).isDisabled())
  await go('skip')
  assert.deepEqual(await result(),{ports:{},format:2})

  await open({snapshots:['error'],initial:{format:2,ports:{M21:4,UsbA0:1,UsbA32:6,Hdmi1:8,UsbA33:3,Pcie1:3}}})
  assert.equal(await pressed('type','M2'),'true')
  assert(await field('status',3).isHidden())
  assert.match(await el('hint').innerText(),/отключённом питании/)
  await screen(1028,602,true)
  for(const [g,group] of allTypes.entries()){
   await hit('group',g)
   for(const t of group){
    await hit('type',t)
    assert(await pixels(),t)
    assert(await field('status',3).isHidden())
    if(g===4)assert(await el('snap').isHidden())
   }
  }
  await screen(790,480,false)
  await screen(365,540,true)
  await go('done')
  assert.deepEqual(await result(),{ports:{M21:4,UsbA32:6},format:2})
  await p.setViewportSize({width:1028,height:602})
  const ports={}
  for(const prefix of ['UsbA','Hdmi','Lan'])for(let i=1;i<=32;i++)ports[prefix+i]=4
  await open({initial:{format:1,ports},snapshots:[before]})
  assert(await el('add').isDisabled())
  await hit('group',3)
  assert(await field('status',4).isDisabled())
  await go('done')
  const cap=await result()
  assert.equal(Object.keys(cap.ports).length,64)
  assert.equal(cap.format,1)
  await open({initial:{format:1,ports:{Bt1:6}},full:true})
  await go('skip')
  await go('back')
  assert.equal(await pressed('status',6),'true')
  await go('skip')
  await go('confirm')
  assert.deepEqual(await result(),{ports:{},format:1})
  await p.emulateMedia({reducedMotion:'no-preference'})
  await open({snapshots:[before]})
  const first=await pixels()
  await p.waitForTimeout(300)
  assert.notEqual(await pixels(),first)
  await p.keyboard.press('Escape')
  assert.equal(await result(),null)
  assert.deepEqual(errors,[])
  console.log('Board ports OK: all 20 types, manual and Windows snapshots, cancellation, confirmation, 64-result limit, motion and responsive layout.')
 }finally{await b.close()}
})().catch(err=>{console.error(err);process.exitCode=1})
