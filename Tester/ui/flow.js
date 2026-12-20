'use strict'
// The original canvas moves to the overlay. No second decoder, animation
// loop or synthetic FPS. A packaged opening pose covers GPU initialization.
window.FlowHUD=(()=>{
 let canvas,slot,last,focus,active=false,ready=false
 const el=id=>document.getElementById(id)
 const root=document.createElement('section')
 root.id='flowScene'
 root.hidden=true
 root.setAttribute('aria-label','Полноэкранная проверка видеокарты')
 root.innerHTML=`
 <div id="flowSky"></div><div id="flightDepth" aria-hidden="true"></div>
 <div id="flowFrame"></div>
 <section class="flowPanel" id="flowData" tabindex="0" aria-label="Показатели">
  <div class="flowKicker" id="flowBrand">ByteBridge / Flow</div>
  <h2 id="flowModel"></h2>
  <div id="flowMode"></div>
  <div id="flowStats"></div>
 </section>
 <section class="flowPanel" id="flowCycle" tabindex="0" aria-label="Этапы проверки">
  <div class="flowKicker"><span id="flowKind"></span><b id="flowPercent"></b></div>
  <h2 id="flowPhase"></h2>
  <div id="flowMeter"><div></div></div>
  <div id="flowTime"></div><b id="flowRemaining"></b>
  <div id="flowSteps"></div>
  <div id="flowState" role="status"></div>
  <div id="flowIdleWarning" hidden role="alert"></div>
 </section>
 <section id="flowChart" aria-label="График температуры и загрузки GPU">
  <div id="flowLegend">
   <div class="flowHeat">Температура <b id="flowCelsius"></b></div>
   <div class="flowUtil">Загрузка <b id="flowUsage"></b></div>
  </div>
  <div id="flowPlot" aria-hidden="true">
   <div class="flowScale"><span>100</span><span>50</span><span>0</span></div>
   <svg viewBox="0 0 1000 100" preserveAspectRatio="none">
    <path d="M0 0H1000M0 25H1000M0 50H1000M0 75H1000M0 100H1000M0 0V100M125 0V100M250 0V100M375 0V100M500 0V100M625 0V100M750 0V100M875 0V100M1000 0V100" class="flowGrid"/>
    <path id="flowUsageLine" class="flowUtil"/>
    <path id="flowTempLine" class="flowHeat"/>
   </svg>
   <div id="flowAxis"><span></span><span></span><span></span><span></span><span></span></div>
  </div>
 </section>
 <div id="flowActions">
  <button id="flowExit" aria-label="Свернуть без остановки теста" title="Вернуться к проверке без остановки">Свернуть <kbd>Esc</kbd></button>
  <button id="flowTheme" class="icon" aria-label="Сменить тему"></button>
  <button id="flowStop">Остановить</button>
 </div>`
 document.body.append(root)
 const expand=document.createElement('button')
 expand.id='flowExpand'
 expand.textContent='На весь экран'
 // Draw only at telemetry cadence. A repeated UI render is not a new
 // sample. Keep history on Esc, but never join separate stages or tests.
 const history=[]
 let zero=0,transition=null
 function record(s,laptop,warmup){
  if(!Number.isFinite(s.sec))return
  const prior=history.at(-1)
  if(!prior||last?.laptop!==laptop||s.phase!==prior.phase||s.sec<prior.sec){
   history.length=0
   zero=s.phase==='render'&&Number.isFinite(warmup)?warmup:s.sec
  }else if(s.sec===prior.sec)history.pop()
  history.push({sec:s.sec,phase:s.phase,temp:s.temp,load:s.load})
  // The ten-minute trace retains the extrema of each completed second.
  // Never decimate the report, counters or latest reading.
  const second=Math.floor(s.sec-zero)
  if(prior&&history.length>1&&Math.floor(prior.sec-zero)<second){
   const end=history.length-1
   let start=end-1
   while(start>0&&Math.floor(history[start-1].sec-zero)===second-1)start--
   // Leave gaps visible if a sensor reading is missing within the second.
   if(end-start>4&&history.slice(start,end).every(p=>Number.isFinite(p.temp)&&Number.isFinite(p.load))){
    const keep=new Set([start,end-1])
    for(const field of ['temp','load']){
     let low=start,high=start
     for(let i=start+1;i<end;i++){
      if(history[i][field]<history[low][field])low=i
      if(history[i][field]>history[high][field])high=i
     }
     keep.add(low);keep.add(high)
    }
    history.splice(start,end-start,...Array.from(keep).sort((a,b)=>a-b).map(i=>history[i]))
   }
  }
  while(history.length>10000||history[0].sec<s.sec-el('meter').max-1)history.shift()
 }
 function chart(){
  if(!history.length)return
  const current=history.at(-1)
  const span=current.phase==='gpuWarmup'?60:el('meter').max
  const start=current.phase==='gpuWarmup'?Math.max(0,current.sec-zero-span):0
  const axis=el('flowAxis').children
  for(let i=0;i<axis.length;i++)axis[i].textContent=time(start+i*span/4)
  function plot(field,id,label,suffix){
   let d='',prev=-Infinity
   const valid=y=>Number.isFinite(y)&&y>=0&&y<=(field==='load'?100:145)
   for(const p of history){
    if(!valid(p[field])){prev=-Infinity;continue}
    const t=Math.min(span,Math.max(0,p.sec-zero-start))
    const x=(t*1000/span).toFixed(2),y=(100-Math.min(100,p[field])).toFixed(2)
    // An isolated sample is a dot. Skip intervals with missing readings.
    d+=(p.sec-prev<=2?'L':'M')+x+' '+y+(p.sec-prev<=2?'':'h0')
    prev=p.sec
   }
   el(id).setAttribute('d',d)
   el(label).textContent=valid(current[field])?display(current[field])+suffix:'—'
  }
  plot('load','flowUsageLine','flowUsage','%')
  plot('temp','flowTempLine','flowCelsius',' °C')
 }
 // Rasterize sparse radial trails once. Only composite the planes during
 // flight. They never drive the verified preview or its frame counters.
 function depth(){
  const field=el('flightDepth')
  if(field.childElementCount)return
  let seed=3847
  const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
  for(let k=0;k<3;k++){
   const plane=document.createElement('canvas')
   plane.width=1160;plane.height=700
   const c=plane.getContext('2d')
   c.translate(580,350)
   for(let i=0;i<236;i++){
    const a=rand()*Math.PI*2,r=72+rand()**1.4*595
    const l=1+rand()**3*r*.065
    c.save();c.rotate(a)
    const g=c.createLinearGradient(r,0,r+l,0)
    g.addColorStop(0,'transparent')
    g.addColorStop(1,i%12===0?'#ffa859':i%4?'#90caff':'#ffffff')
    c.fillStyle=g;c.fillRect(r,0,l,.55+rand());c.restore()
   }
   plane.style.animationDelay=(-k*2)+'s'
   field.append(plane)
  }
 }
 // The UI composites only the background motes. The ring itself
 // always comes from a successfully compared pair of GPU renders.
 const motes=document.createElement('canvas')
 motes.width=960;motes.height=540
 motes.id='ringMotes'
 el('flowSky').after(motes)
 const field=motes.getContext('2d')
 let dust
 function ringSky(){
  if(!active||last?.v.dxFlightVersion!==2||!field||document.hidden)return
  if(!dust){
   // Same deterministic MT19937 sequence and drift as docs/ring/ring.cpp.
   const state=new Uint32Array(624)
   state[0]=8
   for(let i=1;i<624;i++)state[i]=Math.imul(1812433253,state[i-1]^(state[i-1]>>>30))+i
   let at=624
   function next(){
    if(at===624){
     for(let i=0;i<624;i++){
      const v=(state[i]&0x80000000)|(state[(i+1)%624]&0x7fffffff)
      state[i]=state[(i+397)%624]^(v>>>1)^(v&1?0x9908b0df:0)
     }
     at=0
    }
    let y=state[at++]
    y^=y>>>11;y^=(y<<7)&0x9d2c5680;y^=(y<<15)&0xefc60000;y^=y>>>18
    return (y>>>0)/4294967296
   }
   dust=Array.from({length:2600},()=>[next(),(next()-.5)*(.24+.54*next()),(.35+next()**4*1.1)*960/1080])
  }
  const dark=document.documentElement.classList.contains('dark')
  const t=(last.s.sec%8)/8
  field.clearRect(0,0,960,540)
  for(let i=0;i<dust.length;i++){
   const [start,y,r]=dust[i],x=(start+t)%1
   field.fillStyle=dark?'#8ec3f5':i%9?'#44474a':'#b17036'
   field.globalAlpha=dark?.5+.3*Math.sin(t*4*Math.PI+i):.85
   field.beginPath()
   field.arc(x*960,(.5-.22*Math.sin((x-.5)*5.8)+y)*540,r,0,2*Math.PI)
   field.fill()
  }
 }
 function sky(){
  window.hardwareParticleSky(el('flowSky'),document.documentElement.classList.contains('dark'))
  el('flowTheme').innerHTML=el('theme').innerHTML
  el('flowTheme').title=el('theme').title
 }
 function open(){
  if(!canvas||!last||active||document.hidden||document.querySelector('dialog[open]'))return
  active=true
  focus=document.activeElement
  expand.hidden=true
  el('flowFrame').append(canvas)
  el('flowState').after(el('choices'))
  root.hidden=false
  document.body.classList.add('flowOpen')
  document.querySelector('main').inert=true
  document.querySelector('header').inert=true
  sky()
  refresh()
  ringSky()
  el('flowExit').focus({preventScroll:true})
  if(ready)send('flowFullscreen',{active:true})
 }
 function exit(native=false){
  if(!active)return
  active=false
  root.hidden=true
  document.body.classList.remove('flowOpen')
  document.querySelector('main').inert=false
  document.querySelector('header').inert=false
  slot.after(canvas)
  el('start').before(el('choices'))
  expand.hidden=false
  if(!native)send('flowFullscreen',{active:false})
  if(focus?.isConnected)focus.focus({preventScroll:true})
  focus=null
 }
 expand.onclick=open
 el('flowTheme').onclick=()=>{el('theme').click();sky();ringSky()}
 el('flowExit').onclick=()=>exit()
 el('flowStop').onclick=()=>{
  const laptop=last.laptop
  exit()
  if(laptop)el('nbStop').click()
  else cancel()
 }
 // Existing Escape shortcuts stop tests. Consume repeats while leaving
 // the overlay so a long press can never accidentally end a run.
 let escape=false
 document.addEventListener('keydown',e=>{
  if(e.key!=='Escape'||(!active&&!(escape&&e.repeat))||document.querySelector('dialog[open]'))return
  e.preventDefault();e.stopImmediatePropagation();escape=true;exit()
 },true)
 document.addEventListener('keyup',e=>{if(e.key==='Escape')escape=false},true)
 function tick(){
  if(!active)return
  const p=last.laptop
  const percent=el(p?'nbPercent':'percent').textContent
  el('flowPercent').textContent=percent
  el('flowMeter').firstElementChild.style.width=percent
  el('flowTime').textContent=p?'Этап GPU · '+el('nbElapsed').textContent:el('sceneInfo').textContent
 }
 function fullMeasurement(s,v){
  return s.phase==='render'&&[18,19,20].includes(v.dxGovernorVersion)&&v.dxFullQueue===1
 }
 // The dispatch grant describes the tester, not the utilization sensor.
 function dispatchStatus(s,v){
  if(![17,18,19,20].includes(v.dxGovernorVersion)||s.phase!=='render')return ''
  const duty=s.dispatch?.duty??v.dxDutyNow
  if(fullMeasurement(s,v))return s.gpuCooling||v.gpuResting||duty===0?'Защита остановила тест':'Непрерывная подача кадров'
  if(s.gpuCooling||duty===0)return 'Защитная пауза'
  if(duty>0&&duty<1)return 'Защита ограничила подачу кадров'
  return duty===1?'Непрерывная подача кадров':''
 }
 function probeStatus(s,v){
  if(s.gpuCooling)return 'Защита остановила тест'
  return v.glProbePairs>0?'Проверяем датчики и стабильность подачи. Время замера ещё не идёт.':'Сверяем первые кадры и показания датчиков'
 }
 function handoff(message){
  if(!canvas)return
  transition=message
  history.length=0
  el('flowKind').textContent='Этап 4/7 — OpenGL'
  el('flowPhase').textContent='Смена движка'
  el('flowMode').textContent='DirectX 11 завершён'
  el('flowStats').textContent=''
  el('flowRemaining').textContent=''
  el('flowTime').textContent='OpenGL · 10:00'
  el('flowPercent').textContent=''
  el('flowMeter').firstElementChild.style.width='0%'
  el('flowState').textContent=message
  for(const id of ['flowTempLine','flowUsageLine'])el(id).setAttribute('d','')
  for(const id of ['flowCelsius','flowUsage'])el(id).textContent='—'
 }
 function refresh(){
  if(!active)return
  if(transition)return handoff(transition)
  if(last.preparing){
   root.classList.remove('flight','paused')
   root.classList.add('ring')
   el('flowBrand').textContent='ByteBridge / Flow'
   el('flowModel').textContent=el('model').textContent
   el('flowMode').textContent=last.api+' · '+last.width+' × '+last.width*9/16
   el('flowKind').textContent=el('steps').childElementCount===1?last.api:'Этап 3/7 — DirectX 11'
   el('flowPhase').textContent='Подготовка'
   el('flowTime').textContent='Замер · 10:00'
   el('flowState').textContent=el('status').textContent
   el('flowMeter').firstElementChild.style.width='0%'
   for(const id of ['flowPercent','flowStats','flowRemaining','flowSteps'])el(id).textContent=''
   for(const id of ['flowTempLine','flowUsageLine'])el(id).setAttribute('d','')
   for(const id of ['flowCelsius','flowUsage'])el(id).textContent='—'
   const axis=el('flowAxis').children
   for(let i=0;i<axis.length;i++)axis[i].textContent=time(i*15)
   return
  }
  const {s,v,laptop,width,name}=last
  const n=Number.isFinite,unit=(x,u='')=>n(x)?display(x)+u:'—'
  const warm=s.phase==='gpuWarmup',probe=warm&&v.glProbeSec>0,full=probe||fullMeasurement(s,v)
  const stat=(l,x)=>'<div class="flowRow"><span>'+l+'</span><b>'+x+'</b></div>'
  const temp=(x,limit)=>unit(x,' °C')+(n(x)&&n(limit)?' / '+display(limit):'')
  const fan=k=>[unit(v['fan'+k+'Pct'],'%'),unit(v['fan'+k+'Rpm']??(k===0?s.rpm:null),' об/мин')].filter(x=>x!=='—').join(' · ')||'—'
  const used=n(v.gpuUsedMiB)?unit(v.gpuUsedMiB)+(n(v.gpuTotalMiB)?' / '+unit(v.gpuTotalMiB):'')+' МиБ':'—'
  root.classList.toggle('flight',v.dxFlightVersion===1)
  root.classList.toggle('ring',v.dxFlightVersion===2)
  root.classList.toggle('paused',!!v.gpuResting)
  if(v.dxFlightVersion===1)depth()
  el('flowBrand').textContent=v.dxFlightVersion===1?'ByteBridge / Flight':v.dxFlightVersion===2||v.dxFlowVersion===1?'ByteBridge / Flow':'ByteBridge / GPU'
  el('flowModel').textContent=name||'Видеокарта'
  el('flowMode').textContent=(v.glEngine?'OpenGL':'DirectX 11')+' · '+width+' × '+width*9/16+(v.dxFlow99===1?' · цель '+(v.dxTargetMin===95?'95':'99')+'–100%':'')+
   (v.dxFullQueue===1?' · Полная подача (эксперимент)':'')
  chart()
  el('flowStats').innerHTML=
   stat('Загрузка',unit(s.load,'%'))+stat('GPU',temp(s.temp,probe?v.handoffGuardC:full?v.dxRestC:v.gpuRestC??v.stopC))+
   (n(v.gpuEmergencyC)?stat('Аварийная отсечка',unit(v.gpuEmergencyC,' °C')):'')+
   (v.dxFlow99===1?stat('Сверка ядра',v.dxTrackedCore===1?'Согласовано':'Ожидание'):'')+
   (!full&&v.dxFlow99===1&&n(v.gpuRestC)&&v.gpuRestC!==v.stopC?stat('Пауза / возврат',display(v.gpuRestC)+' / '+display(v.gpuRestC-6)+' °C'):'')+
   (warm?'':stat('FPS',unit(v.sceneFps))+stat('Ошибки сверки',unit(v.dxFrames>0||v.dxErrors>0?v.dxErrors:null))+stat('Сверка',unit(s.rate,' пар/с')))+
   stat('Ядро',unit(s.mhz,' МГц'))+stat('Память',unit(s.memoryMhz,' МГц'))+
   stat('Hotspot',temp(s.hotspot,full?v.dxHotspotGuardC:v.hotspotStopC))+stat('VRAM',temp(s.memoryC,full?v.dxMemoryGuardC:v.vramStopC))+
   stat('Занято',used)+stat('Потребление',unit(s.watts,' Вт'))+
   stat('Вентилятор',fan(0)==='—'?unit(s.rpm,' об/мин'):fan(0))+(fan(1)!=='—'?stat('Вентилятор 2',fan(1)):'')+
   (warm?'':stat('Мин / ср / макс',[v.sceneMin,v.sceneAvg,v.sceneMax].map(x=>unit(x)).join(' / '))+
   stat('Кадры / пары',unit(v.sceneFrames)+' / '+unit(v.dxFrames))+stat('Время кадра',unit(v.sceneMs,' мс')))+
   '<small>°C / порог остановки · — нет данных'+(warm?'':'<br>FPS с учётом сверки и пауз')+'</small>'
  el('flowKind').textContent=laptop?'Проверка ноутбука':el('steps').childElementCount===1?
   (v.glEngine?'OpenGL':'DirectX 11'):(v.glEngine?'Этап 4/7 — OpenGL':'Этап 3/7 — DirectX 11')
  el('flowRemaining').textContent=warm||laptop?'':'Осталось '+time(Math.ceil(Math.max(0,el('meter').max-el('meter').value)))
  el('flowPhase').textContent=probe?'Проверка стабильности':warm?(v.dxGovernorVersion===20?'Прогрев GPU':'Подбор нагрузки'):'Стресс-тест 3D'
  const steps=el(laptop?'nbSteps':'steps')
  el('flowSteps').replaceChildren(...Array.from(steps.children,node=>{
   const copy=node.cloneNode(true)
   copy.querySelector('small')?.remove()
   return copy
  }))
  const state=probe?probeStatus(s,v):full?dispatchStatus(s,v):v.dxTaperNow?'Плавно снижаем нагрузку · проверяем температуру':v.dxCheckingRestart?'Нагрузка снята · проверяем охлаждение':v.dxValidating?'Повторный опрос датчиков · кадр на паузе':v.gpuReconciling?'Сверяем температуру · на экране последний проверенный кадр':v.gpuVerifyingRise?'Проверяем скачок температуры · нагрузка снята':v.gpuResting&&n(v.gpuRestC)?'Пауза охлаждения · ждём '+(v.gpuRestC-6)+' °C':warm?'Прогрев вне зачёта'+(v.dxCooling?' · снижаем нагрузку':''):dispatchStatus(s,v)||(v.dxCooling?'Снижаем нагрузку':v.dxCalReady===0?'При прогреве не удалось удержать нагрузку. Продолжаем замер.':'')
  if(el('flowState').textContent!==state)el('flowState').textContent=state
  tick()
 }
 return {
  tick,dispatchStatus,fullMeasurement,handoff,probeStatus,
  prepare(target,width,api){
   ready=false
   target.width=target.height=640
   target.classList.add('openingRing')
   last={preparing:true,width,api,laptop:false,s:{sec:0},v:{dxFlightVersion:2}}
   this.frame(target)
  },
  ready(){
   ready=true
   if(active)send('flowFullscreen',{active:true})
  },
  preflight(){if(last?.preparing)refresh()},
  sample(target,s,v,width,name){
   if(s.phase!=='gpuWarmup'&&s.phase!=='render')return
   const laptop=target.id==='nbLive'
   transition=null
   record(s,laptop,v?.dxWarmupSec)
   last={s,v:v||{},laptop,width,name}
   refresh()
  },
  frame(target){
   if(canvas===target){ringSky();return}
   if(canvas||!last||last.laptop!==(target.id==='nbLive'))return
   canvas=target
   slot=document.createComment('Flow')
   canvas.before(slot)
   canvas.parentElement.append(expand)
   expand.hidden=false
   open()
  },
  clear(target){
   ready=false
   target.classList.remove('openingRing')
   transition=null
   if(last&&last.laptop===(target.id==='nbLive')){last=null;history.length=0}
   if(!canvas||canvas!==target)return
   exit()
   slot.remove();expand.remove()
   slot=canvas=null
  },
  nativeExit(){exit(true)}
 }
})()
