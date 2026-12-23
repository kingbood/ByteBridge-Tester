'use strict'
// These counters describe observations. Only the worker decides whether a
// run must stop. No rule here changes the load or estimates missing values.
window.gpuNotices=(()=>{
 const fields=['gpuLoadZeroDrops','gpuLoadMissing','gpuClockMissing','gpuSensorDisagreement','gpuPerformanceDrops','gpuThrottleWarnings','gpuPowerLost',
  'gpuTemperatureRise','gpuTemperatureRetries','gpuTemperatureRecoveries','gpuIncompleteStages']
 const checks=['gpuPreflightErrors','computeErrors','integerErrors','vramErrors','dxErrors','dx12Errors','glErrors','gfxErrors']
 const failed=v=>checks.some(key=>v?.[key]>0)
 function list(v,s){
  const messages=[]
  if(v.thermalFlags>0)messages.push('Обнаружен троттлинг')
  if(v.gpuTemperatureRise>0)messages.push('Быстрый рост температуры GPU')
  if(v.gpuTemperatureRecoveries>0)messages.push('Контроль температуры восстановлен')
  else if(v.gpuTemperatureRetries>0)messages.push('Повторная проверка температуры')
  if(v.slowdownFlags>0)messages.push('Аппаратное замедление')
  if(v.gpuThrottleWarnings>0&&!v.thermalFlags&&!v.slowdownFlags)messages.push('Контроль троттлинга неполный')
  if(v.gpuIncompleteStages>0)messages.push('Не все этапы подтверждены')
  if(v.gpuPowerLost>0)messages.push('Пропадало питание от сети')
  if(v.gpuSensorDisagreement>0)messages.push('Расхождение показаний датчиков')
  const when=sec=>Number.isFinite(sec)?' (впервые на '+sec.toLocaleString('ru-RU')+' с)':''
  if(v.gpuLoadZeroDrops>0)messages.push('Загрузка GPU падала до 0%'+when(v.gpuFirstZeroSec))
  if(v.gpuPerformanceDrops>0)messages.push('Падение частоты под нагрузкой'+when(v.gpuFirstClockDropSec))
  if(v.rateChangePct<=-5)messages.push('Снижение скорости вычислений')
  if(v.powerFlags>0)messages.push('Был достигнут лимит мощности')
  if(v.gpuLoadMissing>0&&(!s||Number.isFinite(s.load)))messages.push('Пропуски замеров загрузки GPU')
  if(v.gpuClockMissing>0&&(!s||Number.isFinite(s.mhz)))messages.push('Пропуски замеров частоты GPU')
  return messages
 }
 function result(report){
  const v=report.results||{}
  const hardware=report.state==='fault'||report.errors>0||failed(v)||Number.isFinite(v.dxHresult)||v.displayResets>0||v.wheaEvents>0
  // Older reports used critical for multiple outcomes, including faults.
  const protection=v.gpuProtectionStop===1||v.gpuProtectionStop==null&&report.severity==='critical'&&
    report.state==='incomplete'&&!hardware&&!(v.thermalFlags>0)
  const messages=list(v)
  const review=report.severity==='review'
  const label=protection?'Защитная остановка':review?'Нужна диагностика':hardware?'Обнаружены ошибки':messages[0]||''
  return {hardware,protection,messages,label,review}
 }
 return {fields,checks,failed,list,result}
})()
// Both APIs supply the same checked preview and immutable telemetry snapshots.
// Moving the canvas between views never changes its backing size or the worker.
window.FlowHUD=(()=>{
 const el=id=>document.getElementById(id)
 const finite=Number.isFinite
 const root=document.createElement('section')
 root.id='flowScene'
 root.hidden=true
 root.setAttribute('aria-label','Стресс-тест видеокарты')
 root.innerHTML=`
 <div id="flowSky"></div>
 <div id="flowFrame"></div>
 <section class="flowPanel" id="flowData" aria-label="Показатели">
  <h2 id="flowModel"></h2>
  <div id="flowMode"></div>
  <div id="flowHealth" role="status"></div>
  <div id="flowSwitch" role="group" aria-label="Показатели">
   <button id="flowSimple" aria-pressed="true">Простой</button>
   <button id="flowAdvanced" aria-pressed="false">Расширенный</button>
  </div>
  <div id="flowScroll" tabindex="0">
   <div id="flowStats"></div>
   <div id="flowDetails" hidden>
    <div id="flowWarnings"></div>
    <div id="flowExtra"></div>
    <small>FPS учитывает сверку и паузы. Пара — два проверенных кадра. Пропуски датчиков не считаются нулями.</small>
   </div>
  </div>
 </section>
 <section class="flowPanel" id="flowCycle" tabindex="0" aria-label="Этапы проверки">
  <div class="flowKicker"><span id="flowKind"></span><b id="flowPercent"></b></div>
  <h2 id="flowPhase"></h2>
  <div id="flowMeter"><div></div></div>
  <div id="flowTime"></div>
  <div id="flowSteps"></div>
  <div id="flowState" role="status"></div>
 </section>
 <div id="flowActions">
  <button id="flowFull" title="На весь экран (F11)" aria-label="На весь экран" aria-pressed="false"><svg width="16" height="16" viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="1.8"><path/></svg><kbd>F11</kbd></button>
  <button id="flowTheme" class="icon" aria-label="Сменить тему"></button>
  <button id="flowStop">Остановить тест</button>
 </div>`
 document.body.append(root)
 const timeline=window.flowTimeline(root)
 // Move the existing panel with the inspected frame. Both views keep one
 // sensor history, one set of warnings and the user's current detail mode.
 const panel=el('flowData'),grid=document.querySelector('main>.grid')
 const links=document.querySelector('#partPanel .historyLinks'),linkSlot=links.parentElement
 let dashboard=null
 function dock(on){
  if(on){
   grid.prepend(panel)
   panel.append(links)
  }else{
   linkSlot.append(links)
   el('flowCycle').before(panel)
  }
 }
 function overview(){
  if(!dashboard||active)return
  const {s,v,name,width}=dashboard
  const stage={vram:'VRAM до прогрева',stress:'Вычисления OpenCL',gpuRest:'Отдых перед DirectX 11',
   afterGl:'Подготовка к VRAM',warmVram:'VRAM после прогрева',bench:'Бенчмарк'}
  const api=v.handoff?'Переход к OpenGL':v.soloApi||(v.glRunning?'OpenGL':'DirectX 11')
  text('flowModel',name||'Видеокарта')
  text('flowMode',last?api+' · '+width+' × '+width*9/16:stage[s.phase]||'Первичная проверка')
  telemetry(dashboard)
 }
 const expand=document.createElement('button')
 expand.id='flowExpand'
 expand.textContent='Открыть сцену'
 const full=el('flowFull')
 let canvas,slot,last,target,focus,active=false,fullscreen=false,extended=false,running=false
 const seen=new Set(),rows=new Map()
 const counts=new Map()
 let seenApi=''
 const observed=new Set()
 const put=(node,text)=>{if(node.textContent!==text)node.textContent=text}
 const text=(id,value)=>put(el(id),value)
 const unit=(x,u='',digits=0)=>finite(x)?String(digits?Math.round(x*10)/10:Math.round(x)).replace('.',',')+u:null
 const flag=value=>finite(value)?value>0?'Да':'Нет':null
 const celsius=x=>unit(x,' °C'),fps=x=>unit(x,'',1)
 function row(label,value,extra=false,important=false){
  let r=rows.get(label)
  if(!r){
   const node=document.createElement('div')
   node.className='flowRow'+(important?' primaryStat':'')
   const key=document.createElement('span'),number=document.createElement('b')
   key.textContent=label
   node.append(key,number)
   el(extra?'flowExtra':'flowStats').append(node)
   rows.set(label,r={node,number})
  }
  if(value!=null)seen.add(label)
  // Latch capabilities for the run, never a stale sensor value.
  const hide=!extra&&!extended&&!seen.has(label)&&label!=='Температура GPU'
  if(r.node.hidden!==hide)r.node.hidden=hide
  put(r.number,value??'Нет данных')
  r.number.classList.toggle('absent',value==null)
 }
 function remember(s,v){
  const api=v.handoff?'transition':v.glRunning?'gl':s.phase==='render'||s.phase==='gpuWarmup'?'dx':'cl'
  if(seenApi!==api){observed.clear();seenApi=api}
  for(const key of ['temp','hotspot','memoryC','load','mhz'])if(finite(s[key]))observed.add(key)
  // The host carries error totals across APIs. Missing counters don't clear prior errors.
  for(const key of gpuNotices.checks){
   if(finite(v[key]))counts.set(key,Math.max(counts.get(key)||0,v[key]))
  }
 }
 function health(s,v,errors){
  const warnings=[]
  const warn=(tone,label)=>warnings.push({tone,label})
  const reached=(x,limit)=>finite(x)&&finite(limit)&&x>=limit
  const stop=v.dxFullQueue===1?(v.gpuRestC??v.stopC):v.stopC
  const hot=v.dxHotspotGuardC??v.hotspotStopC,mem=v.dxMemoryGuardC??v.vramStopC
  const limit=reached(s.temp,stop)||reached(s.hotspot,hot)||reached(s.memoryC,mem)
  const checking=v.gpuVerifyingRise||v.dxValidating||v.dxCheckingRestart||v.gpuReconciling
  const gone=key=>observed.has(key)&&!finite(s[key])
  if(limit&&s.gpuCooling&&!v.gpuResting)warn('error','Защитная остановка')
  if(!finite(s.temp))warn('error','Нет температуры GPU')
  else if(gone('hotspot')||gone('memoryC'))warn('error','Нет данных термодатчика')
  if(errors>0||v.displayResets>0)warn('error','Обнаружены ошибки')
  // In the full queue the monitor publishes both auxiliary limits and
  // their guard bands. Never infer heat from a clock drop or a polling gap.
  const reserve=v.hotspotStopC-v.dxHotspotGuardC
  const near=reserve>0&&[[s.temp,stop],[s.hotspot,hot],[s.memoryC,mem]].some(([x,c])=>finite(x)&&finite(c)&&c-x<=reserve)
  if(limit||near||v.gpuResting&&!checking)warn('heat','Повышенная температура')
  if(!finite(s.load)&&(gone('load')||v.dxFullQueue===1||v.gpuLoadMissing>0))warn('throttle','Нет данных о загрузке GPU')
  if(!finite(s.mhz)&&(gone('mhz')||v.gpuClockMissing>0))warn('throttle','Нет данных о частоте GPU')
  for(const label of gpuNotices.list(v,s))warn('throttle',label)
  if(v.sensorLosses>0)warn('throttle','Были пропуски показаний датчиков')
  if(checking)warn('wait','Сверка температуры')
  // A late sample says nothing about utilisation between observations.
  if(s.phase==='gpuRest')warn('wait','Плановый отдых без нагрузки')
  else if(s.gpuCooling&&!checking)warn('wait','Пауза в подаче нагрузки')
  if(s.gpuTelemetryGap&&!checking)warn('wait','Задержка показаний датчиков')
  const verified=s.phase==='render'&&v.dxFrames>0&&(v.glRunning?v.glErrors:v.dxErrors)===0&&finite(s.load)
  const main=warnings[0]??(verified?{tone:'good',label:'Ошибок не обнаружено'}:{tone:'wait',label:'Ожидание данных'})
  if(target?.id==='nbLive'){
   const nb=el('nbWarning')
   nb.hidden=!warnings.length
   nb.dataset.tone=main.tone
   put(nb,warnings.length?main.label:'')
   text('nbWarnings',warnings.slice(1).map(w=>w.label).join(' · '))
  }
  const status=el('flowHealth')
  status.dataset.tone=main.tone
  put(status,main.label)
  text('flowWarnings',warnings.slice(1).map(w=>w.label).join(' · '))
 }
 function telemetry({s,v}=last){
  const measuring=s.phase==='render'
  const pairs=measuring?v.dxFrames:null
  const frameErrors=v.glRunning?v.glErrors:v.dxErrors
  const checked=measuring&&(pairs>0||frameErrors>0)
  const total=[...counts.values()].reduce((a,b)=>a+b,0)
  const used=finite(v.gpuUsedMiB)?unit(v.gpuUsedMiB)+(finite(v.gpuTotalMiB)?' / '+unit(v.gpuTotalMiB):'')+' МиБ':null
  const fan=(x,y,u)=>[unit(x,u),unit(y,u)].filter(Boolean).join(' / ')||null
  const rpm=fan(v.fan0Rpm??s.rpm,v.fan1Rpm,' об/мин')
  const pct=fan(v.fan0Pct,v.fan1Pct,'%')
  if(!s.phase){
   el('flowHealth').dataset.tone='wait'
   text('flowHealth','Ожидание данных')
   text('flowWarnings','')
  }else health(s,v,total)
  row('Загрузка GPU',unit(s.load,'%'),false,true)
  row('Температура GPU',celsius(s.temp),false,true)
  row('Hotspot',celsius(s.hotspot))
  row('Температура VRAM',celsius(s.memoryC))
  row('Потребление',unit(s.watts,' Вт'))
  row('Частота ядра',unit(s.mhz,' МГц'))
  row('Частота памяти',unit(s.memoryMhz,' МГц'))
  row('Видеопамять',used)
  row('Вентиляторы',pct??rpm)
  row('FPS',measuring?fps(v.sceneFps):null)
  row('Ошибки',checked||total>0?unit(total):null)
  if(!extended)return
  row('Сверка ядра',v.gpuReconciling?'Сверяем':v.dxTrackedCore===1?'Согласовано':v.dxTrackedCore===0?'Ожидание':null,true)
  row('Сверка пар',measuring?unit(s.rate,' пар/с',1):null,true)
  row('Минимальный FPS',measuring?fps(v.sceneMin):null,true)
  row('Средний FPS',measuring?fps(v.sceneAvg):null,true)
  row('Максимальный FPS',measuring?fps(v.sceneMax):null,true)
  row('Кадры',measuring?unit(v.sceneFrames):null,true)
  row('Проверено пар',unit(pairs),true)
  row('Время кадра',measuring?unit(v.sceneMs,' мс',1):null,true)
  row('Пиковое напряжение',unit(v.gpuCorePeakMv,' мВ'),true)
  row('Обороты',rpm,true)
  row('Hotspot − GPU',finite(s.temp)&&finite(s.hotspot)?celsius(s.hotspot-s.temp):null,true)
  row('Троттлинг по температуре',flag(v.thermalFlags),true)
  row('Лимит мощности',flag(v.powerFlags),true)
  row('Замедление GPU',flag(v.slowdownFlags),true)
  // Standalone engines publish frame mismatches under dxErrors, including GL.
  // DX12 has an additional, independent CPU reference comparison.
  for(const api of ['DirectX 11','DirectX 12','OpenGL']){
   const label='Ошибки '+api
   const key=!v.soloApi&&api==='OpenGL'?'glErrors':'dxErrors'
   row(label,unit(counts.get(key)),true)
   rows.get(label).node.hidden=v.soloApi?api!==v.soloApi:api==='DirectX 12'
  }
  row('Ошибки сверки с CPU',unit(counts.get('dx12Errors')),true)
  rows.get('Ошибки сверки с CPU').node.hidden=v.soloApi!=='DirectX 12'
  row('Ошибки пробы OpenCL',unit(counts.get('gpuPreflightErrors')),true)
  row('Ошибки бенчмарка 3D',unit(counts.get('gfxErrors')),true)
  row('Ошибки вычислений',counts.has('computeErrors')||counts.has('integerErrors')?
   unit((counts.get('computeErrors')??0)+(counts.get('integerErrors')??0)):null,true)
  row('Ошибки VRAM',unit(counts.get('vramErrors')),true)
  row('Порог GPU',celsius(v.dxFullQueue===1?v.gpuRestC??v.stopC:v.stopC),true)
  row('Порог Hotspot',celsius(v.dxHotspotGuardC??v.hotspotStopC),true)
  row('Порог VRAM',celsius(v.dxMemoryGuardC??v.vramStopC),true)
  row('Пауза / возврат',!v.dualApi&&finite(v.gpuRestC)?unit(v.gpuRestC)+' / '+celsius(v.gpuRestC-6):null,true)
  rows.get('Пауза / возврат').node.hidden=!!(v.dualApi||v.soloApi)||!finite(v.gpuRestC)
  row('Предел мощности',unit(v.gpuLimitW,' Вт'),true)
 }
 function mode(value){
  extended=value
  el('flowAdvanced').setAttribute('aria-pressed',String(value))
  el('flowSimple').setAttribute('aria-pressed',String(!value))
  el('flowDetails').hidden=!value
  el('flowScroll').scrollTop=0
  if(active)telemetry()
  else overview()
 }
 el('flowAdvanced').onclick=()=>mode(true)
 el('flowSimple').onclick=()=>mode(false)
 function sky(){
  window.hardwareParticleSky(el('flowSky'),document.documentElement.classList.contains('dark'))
  el('flowTheme').innerHTML=el('theme').innerHTML
  el('flowTheme').title=el('theme').title
 }
 function open(){
  if(!canvas||!last||active||document.querySelector('dialog[open]'))return
  active=true
  focus=document.activeElement
  if(dashboard)dock(false)
  expand.hidden=true
  el('flowFrame').append(canvas)
  root.hidden=false
  timeline.overlay(true)
  document.body.classList.add('flowOpen')
  document.querySelector('main').inert=true
  document.querySelector('header').inert=true
  sky()
  refresh()
 }
 function exit(){
  if(!active)return
  active=false
  root.hidden=true
  document.body.classList.remove('flowOpen')
  document.querySelector('main').inert=false
  document.querySelector('header').inert=false
  slot.after(canvas)
  expand.hidden=false
  timeline.overlay(false)
  if(dashboard){dock(true);overview()}
  if(focus?.isConnected&&document.hasFocus())focus.focus({preventScroll:true})
  focus=null
 }
 function release(){
  if(!canvas)return
  exit()
  slot.remove();expand.remove()
  slot=canvas=null
 }
 function windowMode(value){
  fullscreen=value
  full.setAttribute('aria-pressed',String(value))
  const label=value?'Выйти из полноэкранного режима':'На весь экран'
  full.setAttribute('aria-label',label)
  full.title=label+' (F11)'
  full.querySelector('path').setAttribute('d',value?'M8 2V8H2M12 2V8H18M2 12H8V18M18 12H12V18':'M8 3H3V8M12 3H17V8M3 12V17H8M17 12V17H12')
 }
 const toggle=()=>send('flowFullscreen',{active:!fullscreen})
 windowMode(false)
 full.onclick=toggle
 expand.onclick=open
 el('flowTheme').onclick=()=>{el('theme').click();sky()}
 el('flowStop').onclick=()=>{
  const laptop=target?.id==='nbLive'
  exit()
  if(laptop)el('nbStop').click()
  else cancel()
 }
 let escape=false
 document.addEventListener('keydown',e=>{
  if(e.key==='Escape'&&escape&&e.repeat){e.preventDefault();e.stopImmediatePropagation();return}
  if(!running||document.querySelector('dialog[open]')||e.ctrlKey||e.altKey||e.metaKey)return
  if(e.key==='F11'){
   e.preventDefault();e.stopImmediatePropagation()
   if(!e.repeat)toggle()
  }else if(e.key==='Escape'&&(fullscreen||active)){
   e.preventDefault();e.stopImmediatePropagation();escape=true
   if(fullscreen)toggle()
   else exit()
  }
 },true)
 document.addEventListener('keyup',e=>{if(e.key==='Escape')escape=false},true)
 function tick(){
  if(!active||!last)return
  if((last.v.dualApi||last.v.soloApi)&&last.v.apiDuration){
   const {apiSec,apiDuration,dxWarmupSec}=last.v
   const warm=last.s.phase==='gpuWarmup'
   const elapsed=Math.max(0,apiSec-(dxWarmupSec||0))
   const label=warm?'Подготовка · '+time(apiSec):'Осталось '+time(Math.ceil(Math.max(0,apiDuration-elapsed)))
   const pct=warm?'—':Math.floor(Math.min(100,elapsed*100/apiDuration))+'%'
   text('flowPercent',pct)
   el('flowMeter').firstElementChild.style.width=warm?'0%':pct
   text('flowTime',label)
   return
  }
  const p=last.laptop
  const percent=el(p?'nbPercent':'percent').textContent
  text('flowPercent',percent)
  el('flowMeter').firstElementChild.style.width=percent
  text('flowTime',p?'Этап GPU · '+el('nbElapsed').textContent:el('sceneInfo').textContent)
 }
 let stepKey=''
 function refresh(){
  if(!active||!last)return
  const {s,v,laptop,width,name}=last
  const warm=s.phase==='gpuWarmup'
  const api=v.handoff?'DirectX 11 → OpenGL':v.soloApi||(v.glRunning?'OpenGL':'DirectX 11')
  text('flowModel',name||'Видеокарта')
  text('flowMode',api+' · '+width+' × '+width*9/16)
  canvas.setAttribute('aria-label','Проверенный кадр · '+api)
  telemetry()
  text('flowKind',laptop?'Проверка ноутбука':'Проверка GPU')
  const phase=warm?(api==='OpenGL'?'Проверка стабильности OpenGL':'Прогрев '+api):api+' · замер'
  text('flowPhase',v.handoff?'Переход к OpenGL':v.dualApi||v.soloApi?phase:warm?'Подбор нагрузки':'Стресс-тест 3D')
  const steps=el(laptop?'nbSteps':'steps')
  const key=laptop+':'+steps.querySelectorAll('.failed').length+':'+steps.querySelector('.live')?.textContent.replace(/[0-9:]+$/,'')+':'+el('flowPhase').textContent
  if(key!==stepKey){
   stepKey=key
   el('flowSteps').replaceChildren(...Array.from(steps.children,node=>{
    const copy=node.cloneNode(true)
    copy.querySelector('small')?.remove()
    return copy
   }))
  }
  const frameErrors=v.glRunning?v.glErrors:v.dxErrors
  const state=v.dualApi||v.soloApi?(warm?'Подготовка · в замер не входит':'Ошибки кадров · '+(v.dxFrames>0||frameErrors>0?unit(frameErrors)??'нет данных':'ожидание')):v.gpuVerifyingRise?'Проверяем скачок температуры · нагрузка снята':v.gpuResting&&finite(v.gpuRestC)?'Пауза охлаждения · ждём '+(v.gpuRestC-6)+' °C':warm?'Прогрев вне зачёта'+(v.dxCooling?' · снижаем нагрузку':''):v.dxCooling?'Снижаем нагрузку':v.dxCalReady===0?'При прогреве не удалось удержать нагрузку. Продолжаем замер.':''
  text('flowState',state)
  tick()
 }
 function finish(){
  if(dashboard){
   dashboard=null
   dock(false)
   document.body.classList.remove('gpuDashboard')
  }
  release()
  running=false
  windowMode(false)
  last=null
 }
 function reset(){
  finish()
  timeline.reset()
  target=null
  stepKey=seenApi=''
  seen.clear();counts.clear();observed.clear()
  mode(false)
 }
 return {
  tick,windowMode,refresh,
  identify(name){if(dashboard){dashboard.name=name;overview()}},
  begin(node,seconds,extra){
   reset()
   target=node;running=true
   if(node.id==='dxLive'){
    document.body.classList.add('gpuDashboard')
    dashboard={s:{},v:{}}
    dock(true)
    overview()
   }
   timeline.start(node.id==='nbLive',seconds,extra)
  },
  sample(node,s,v,width,name){
   if(!running||node!==target)return
   const laptop=node.id==='nbLive'
   // The automatic mode and resume point are known at the first worker
   // packet. Resolve the real plan before plotting a single coordinate.
   if(timeline.empty)timeline.resolve(laptop,v.dualApi===1?glWindowSeconds+(v.gpuRestPlanSec||0):0)
   remember(s,v)
   timeline.add(s,v)
   const packet={s,v,laptop,width,name}
   last=s.phase==='gpuWarmup'||s.phase==='render'?packet:null
   if(dashboard){dashboard=packet;overview()}
   else if(laptop&&!active)health(s,v,[...counts.values()].reduce((a,b)=>a+b,0))
  },
  frame(node){
   if(canvas||!last||node!==target)return
   canvas=node
   slot=document.createComment('Flow')
   canvas.before(slot)
   canvas.parentElement.append(expand)
   expand.hidden=false
   open()
  },
  clear(node){if(node===target)release()},
  end(node,report){
   if(node!==target)return
   finish()
   if(report)timeline.outcome(report)
  },
  reset(node){if(node===target)reset()},
  progress(node){return running&&node===target&&!timeline.empty?timeline.elapsed/timeline.total:null}
 }
})()
