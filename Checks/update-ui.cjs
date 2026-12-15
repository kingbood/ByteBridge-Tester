const {chromium}=require('playwright')
const assert=require('node:assert/strict')
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}:{})
 const p=await b.newPage(),errors=[]
 p.on('pageerror',e=>errors.push(e.message))
 p.setDefaultTimeout(6000)
 await p.addInitScript(()=>{
   localStorage.setItem('bb.tester.presentation.v1','1')
   window.actions=[]
   window.chrome.webview={addEventListener:(type,fn)=>window.dispatchNative=data=>fn({data}),postMessage:m=>window.actions.push(m)}
 })
 await p.goto(process.env.TEST_UI||'http://127.0.0.1:3100/index.html')
 const send=m=>p.evaluate(m=>window.dispatchNative(m),m)
 const offer={type:'offer',channel:'dev',current:'0.11.0',version:'0.11.1',notes:'<b>Тест</b>'}
 await send(offer)
 assert((await p.innerText('#content')).includes(offer.notes))
 await p.click('#dialogActions .secondary')
 assert.deepEqual(await p.evaluate(()=>actions.at(-1)),{action:'updateChoice',accept:false})
 await send({type:'updateEnd',manual:false})
 await send({type:'init',options:{gpu:[1200,1800]},build:'0.11.0',installed:'stable',channel:'stable'})
 for(const dark of [true,false]){
  for(const width of [1192,800,400]){
   await p.setViewportSize({width,height:760})
   await p.evaluate(d=>document.documentElement.classList.toggle('dark',d),dark)
   await p.click('#help')
   const info=await p.evaluate(async()=>{
    await document.fonts.ready
    const name=document.querySelector('#dialogTitle b'),label=document.querySelector('#dialogTitle .software')
    return [name.innerText,getComputedStyle(name).font===getComputedStyle(document.querySelector('header .brand b')).font,
     label.innerText,getComputedStyle(label).fontFamily.includes('Pixelify Sans'),label.getBoundingClientRect().right<=document.querySelector('#close').getBoundingClientRect().left]
   })
   assert.deepEqual(info,['ByteBridge',true,'Hardware Tester',true,true])
   await p.click('#close')
  }
 }
 await p.setViewportSize({width:1192,height:760})
 await p.click('#help')
 await p.getByText('Обновления',{exact:true}).click()
 assert.equal(await p.locator('#updateChannel').count(),0)
 await p.check('#automatic')
 await p.click('#dialogActions .primary')
 assert.deepEqual(await p.evaluate(()=>actions.at(-1)),{action:'updateCheck',automatic:true})
 await send(offer)
 await p.click('#dialogActions .primary')
 assert.deepEqual(await p.evaluate(()=>actions.at(-1)),{action:'updateChoice',accept:true})
 await send({type:'updating',percent:51})
 assert.equal(await p.innerText('#dialogTitle b'),'ByteBridge')
 assert.equal(await p.locator('#dialogTitle .software').count(),0)
 await p.keyboard.press('Escape')
 assert(await p.locator('#updateProgress').isVisible())
 await send({type:'updateEnd',manual:true,status:'Сохранена текущая версия.',channel:'dev',automatic:true})
 assert((await p.innerText('#content')).includes('Сохранена текущая версия.'))
 await p.uncheck('#automatic')
 await p.click('#dialogActions .primary')
 assert.deepEqual(await p.evaluate(()=>actions.at(-1)),{action:'updateCheck',automatic:false})
 assert.deepEqual(errors,[])
 await p.reload()
 await send({type:'init',options:{gpu:[1200,1800]},kind:'gpu',online:true,pages:true,buyer:true,listing:'test',sellerPlan:{seconds:1800,gpuMode:2,renderWidth:1920}})
 if(!await p.locator('#dialog').isVisible())await p.click('#action')
 assert.equal(await p.locator('#gpuSize,#gpuMinutes,input[name=gpuMode]').count(),0)
 assert.match(await p.innerText('#content'),/1920 × 1080/)
 await p.check('#allowTest');await p.check('#allowSend')
 await p.click('#dialogActions .primary')
 assert.deepEqual(await p.evaluate(()=>actions.at(-1).plan),{kind:'gpu',seconds:1800,gpuMode:2,renderWidth:1920,write:false})
 await send({type:'done',report:{state:'completed',model:'GPU',reason:'Завершено',elapsed:1800,results:{},samples:[],errors:0,passes:1}})
 await send({type:'transfer',state:'browser',comparison:{status:'Экземпляр совпадает',health:'Тест завершён без ошибок',rows:[['Пик GPU','64 °C','+3 °C','67 °C'],['Модель','<img src=x>','Совпадает','GPU']]}})
 assert.equal(await p.textContent('.bc-row .bc-mid >> nth=0'),'+3 °C')
 assert.equal(await p.locator('.bc-card img').count(),0)
 assert.deepEqual(errors,[])
 console.log('Locked order profile and passport comparison passed')
 await b.close();console.log('Update prompts, unified feed, progress, failure recovery passed')
})().catch(e=>{console.error(e);process.exit(1)})
