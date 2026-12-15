const {chromium}=require('playwright')
const assert=require('node:assert/strict')
;(async()=>{
 const b=await chromium.launch(process.env.CHROME?{executablePath:process.env.CHROME,args:['--enable-unsafe-swiftshader']}:{})
 const p=await b.newPage({reducedMotion:'reduce'}),errors=[]
 p.on('pageerror',e=>errors.push(e.message))
 p.setDefaultTimeout(18000)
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
    const name=document.querySelector('#dialogTitle b'),header=document.querySelector('header .brand b')
    const logos=[...document.querySelectorAll('header .software,#dialogTitle .software')].map(mark=>{
      const top=mark.querySelector('.passport-hardware'),under=mark.querySelector('.passport-digital')
      const a=top.getBoundingClientRect(),b=under.getBoundingClientRect()
      return [top.textContent,under.textContent,getComputedStyle(top).fontFamily.includes('Anton'),getComputedStyle(under).fontFamily.includes('Pixelify Sans'),a.width>0&&b.x>a.x&&b.y>a.y]
    })
    return [name.innerText,getComputedStyle(name).font===getComputedStyle(header).font,logos,
      document.querySelector('#dialogTitle .software').getBoundingClientRect().right<=document.querySelector('#close').getBoundingClientRect().left]
   })
   const logo=['HARDWARE','Tester',true,true,true]
   assert.deepEqual(info,['ByteBridge',true,[logo,logo],true])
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
 await send({type:'transfer',state:'browser',comparison:{groups:[['Графика',[['Средний FPS','36','+2','38']]]],status:'Экземпляр совпадает',health:'Тест завершён без ошибок',rows:[['Пик GPU','64 °C','+3 °C','67 °C'],['Модель','<img src=x>','Совпадает','GPU']]}})
 assert.equal(await p.textContent('.bc-row .bc-mid >> nth=0'),'+3 °C')
 assert.equal(await p.locator('.bc-card img').count(),0)
 await p.click('.bc-full summary')
 assert.match(await p.innerText('.bc-full'),/Средний FPS/)
 await p.click('.bc-full summary')
 assert.deepEqual(errors,[])
 await p.reload()
 const plan={kind:'gpu',seconds:5400,gpuMode:2,renderWidth:1920,level:3}
 await send({type:'init',levels:{gpu:[1200,2700,5400]},options:{gpu:[1200,1800]},kind:'gpu',online:true,pages:true,buyer:true,listing:'test',sellerPlan:plan})
 assert.equal(await p.locator('#duration,#gpuSize,#gpuMinutes,input[name=gpuMode],input[name=testLevel]').count(),0)
 assert.match(await p.innerText('.fixedLevel'),/Pro · 1 ч 30 мин/)
 await p.check('#allowTest');await p.check('#allowSend')
 await p.click('#dialogActions .primary')
 assert.deepEqual(await p.evaluate(()=>actions.at(-1).plan),plan)
 await send({type:'done',report:{state:'completed',model:'GPU',plan,reason:'Готово',elapsed:5400,results:{},samples:[],errors:0,passes:1}})
 assert.equal(await p.innerText('.passedLevel'),'Pro')
 assert.deepEqual(errors,[])
 console.log('Locked legacy and tiered order profiles, responsive wordmarks and passport comparison passed')
 await b.close();console.log('Update prompts, unified feed, progress, failure recovery passed')
})().catch(e=>{console.error(e);process.exit(1)})
