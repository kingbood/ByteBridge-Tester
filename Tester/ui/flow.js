'use strict'
// The original canvas moves to the overlay. No second decoder, animation
// loop or synthetic FPS. Native activation follows the first verified frame.
window.FlowHUD=(()=>{
 let canvas,slot,last,focus,active=false
 const el=id=>document.getElementById(id)
 const root=document.createElement('section')
 root.id='flowScene'
 root.hidden=true
 root.setAttribute('aria-label','Полноэкранная проверка видеокарты')
 root.innerHTML=`
 <div id="flowSky"></div>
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
  <div id="flowTime"></div>
  <div id="flowSteps"></div>
  <div id="flowState" role="status"></div>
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
   <div id="flowMarks"></div>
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
 let zero=0
 function record(s,laptop,v){
  const dual=v?.dualApi===1
  if(!Number.isFinite(s.sec))return
  const prior=history.at(-1)
  if(!prior||last?.laptop!==laptop||(!dual&&s.phase!==prior.phase)||s.sec<prior.sec){
   history.length=0
   zero=s.sec
  }else if(s.sec===prior.sec)history.pop()
  history.push({dual,gl:!!v?.glRunning,gap:s.gpuTelemetryGap,sec:s.sec,phase:s.phase,temp:s.temp,load:s.load})
  if(!dual)while(history.length>512||history[0].sec<s.sec-120)history.shift()
 }
 function chart(){
  if(!history.length)return
  const current=history.at(-1)
  const span=current.dual?Math.max(30,Math.ceil((current.sec-zero)/30)*30):current.phase==='gpuWarmup'?60:120
  const marks=el('flowMarks')
  marks.replaceChildren()
  if(current.dual){
   for(const [name,match] of [['DX11',p=>!p.gl&&p.phase==='render'],['OpenGL',p=>p.gl]]){
    const first=history.find(match)
    if(!first)continue
    const mark=document.createElement('span')
    const x=(first.sec-zero)*100/span
    mark.textContent=name
    mark.style.left=x+'%'
    if(x>85)mark.className='nearEnd'
    marks.append(mark)
   }
  }
  const start=Math.max(0,current.sec-zero-span)
  const axis=el('flowAxis').children
  for(let i=0;i<axis.length;i++)axis[i].textContent=time(start+i*span/4)
  function plot(field,id,label,suffix){
   let d='',prev=-Infinity
   const valid=y=>Number.isFinite(y)&&y>=0&&y<=(field==='load'?100:145)
   for(const p of history){
    const t=p.sec-zero-start
    if(t<0||!valid(p[field])){prev=-Infinity;continue}
    if(p.gap)prev=-Infinity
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
  root.hidden=false
  document.body.classList.add('flowOpen')
  document.querySelector('main').inert=true
  document.querySelector('header').inert=true
  sky()
  refresh()
  el('flowExit').focus({preventScroll:true})
  send('flowFullscreen',{active:true})
 }
 function exit(native=false){
  if(!active)return
  active=false
  root.hidden=true
  document.body.classList.remove('flowOpen')
  document.querySelector('main').inert=false
  document.querySelector('header').inert=false
  slot.after(canvas)
  expand.hidden=false
  if(!native)send('flowFullscreen',{active:false})
  if(focus?.isConnected)focus.focus({preventScroll:true})
  focus=null
 }
 expand.onclick=open
 el('flowTheme').onclick=()=>{el('theme').click();sky()}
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
  if(last.v?.dualApi&&last.v.apiDuration){
   const {apiSec,apiDuration,dxWarmupSec}=last.v
   const warm=last.s.phase==='gpuWarmup'
   const elapsed=Math.max(0,apiSec-(dxWarmupSec||0))
   const text=warm?'Подготовка · '+time(apiSec):'Осталось '+time(Math.ceil(Math.max(0,apiDuration-elapsed)))
   const pct=warm?'—':Math.floor(Math.min(100,elapsed*100/apiDuration))+'%'
   el('flowPercent').textContent=pct
   el('flowMeter').firstElementChild.style.width=warm?'0%':pct
   el('flowTime').textContent=text
   return
  }
  const p=last.laptop
  const percent=el(p?'nbPercent':'percent').textContent
  el('flowPercent').textContent=percent
  el('flowMeter').firstElementChild.style.width=percent
  el('flowTime').textContent=p?'Этап GPU · '+el('nbElapsed').textContent:el('sceneInfo').textContent
 }
 function refresh(){
  if(!active)return
  const {s,v,laptop,width,name}=last
  const n=Number.isFinite,unit=(x,u='')=>n(x)?display(x)+u:'—'
  const warm=s.phase==='gpuWarmup'
  const stat=(l,x)=>'<div class="flowRow"><span>'+l+'</span><b>'+x+'</b></div>'
  const temp=(x,limit)=>unit(x,' °C')+(n(x)&&n(limit)?' / '+display(limit):'')
  const fan=k=>[unit(v['fan'+k+'Pct'],'%'),unit(v['fan'+k+'Rpm']??(k===0?s.rpm:null),' об/мин')].filter(x=>x!=='—').join(' · ')||'—'
  const used=n(v.gpuUsedMiB)?unit(v.gpuUsedMiB)+(n(v.gpuTotalMiB)?' / '+unit(v.gpuTotalMiB):'')+' МиБ':'—'
  el('flowBrand').textContent=v.dxFlowVersion===1?'ByteBridge / Flow':'ByteBridge / GPU'
  el('flowModel').textContent=name||'Видеокарта'
  el('flowMode').textContent=(v.handoff?'DirectX 11 → OpenGL':v.glRunning?'OpenGL':'DirectX 11')+' · '+width+' × '+width*9/16+(v.dxFlow99===1?' · цель 99–100%':'')
  chart()
  el('flowStats').innerHTML=
   stat('Загрузка',unit(s.load,'%'))+stat('GPU',temp(s.temp,v.stopC))+
   (v.dxFlow99===1?stat('Сверка ядра',v.dxTrackedCore===1?'Согласовано':'Ожидание'):'')+
   (!v.dualApi&&v.dxFlow99===1&&n(v.gpuRestC)?stat('Пауза / возврат',display(v.gpuRestC)+' / '+display(v.gpuRestC-6)+' °C'):'')+
   (warm?'':stat('FPS',unit(v.sceneFps))+stat('Сверка',unit(s.rate,' пар/с')))+
   stat('Ядро',unit(s.mhz,' МГц'))+stat('Память',unit(s.memoryMhz,' МГц'))+
   stat('Hotspot',temp(s.hotspot,v.hotspotStopC))+stat('VRAM',temp(s.memoryC,v.vramStopC))+
   stat('Занято',used)+stat('Питание',unit(s.watts,' Вт'))+
   stat('Вентилятор',fan(0))+(fan(1)!=='—'?stat('Вентилятор 2',fan(1)):'')+
   (warm?'':stat('Мин / ср / макс',[v.sceneMin,v.sceneAvg,v.sceneMax].map(x=>unit(x)).join(' / '))+
   stat('Кадры / пары',unit(v.sceneFrames)+' / '+unit(v.dxFrames))+stat('Время кадра',unit(v.sceneMs,' мс')))+
   '<small>°C / порог остановки · — нет данных'+(warm?'':'<br>FPS с учётом сверки и пауз')+'</small>'
  el('flowKind').textContent=laptop?'Проверка ноутбука':'Проверка GPU'
  el('flowPhase').textContent=v.handoff?'Переход к OpenGL':v.dualApi?(warm?(v.glRunning?'Проверка стабильности OpenGL':'Прогрев DirectX 11'):(v.glRunning?'OpenGL · замер':'DirectX 11 · замер')):warm?'Подбор нагрузки':'Стресс-тест 3D'
  const steps=el(laptop?'nbSteps':'steps')
  el('flowSteps').replaceChildren(...Array.from(steps.children,node=>{
   const copy=node.cloneNode(true)
   copy.querySelector('small')?.remove()
   return copy
  }))
  const state=v.dualApi?(warm?'Подготовка · в замер не входит':'Ошибки кадров · '+unit(v.dxErrors)):v.gpuVerifyingRise?'Проверяем скачок температуры · нагрузка снята':v.gpuResting&&n(v.gpuRestC)?'Пауза охлаждения · ждём '+(v.gpuRestC-6)+' °C':warm?'Прогрев вне зачёта'+(v.dxCooling?' · снижаем нагрузку':''):v.dxCooling?'Снижаем нагрузку':v.dxCalReady===0?'При прогреве не удалось удержать нагрузку. Продолжаем замер.':''
  if(el('flowState').textContent!==state)el('flowState').textContent=state
  tick()
 }
 return {
  tick,
  sample(target,s,v,width,name){
   if(s.phase!=='gpuWarmup'&&s.phase!=='render')return
   const laptop=target.id==='nbLive'
   record(s,laptop,v)
   last={s,v:v||{},laptop,width,name}
   refresh()
  },
  frame(target){
   if(canvas||!last||last.laptop!==(target.id==='nbLive'))return
   canvas=target
   slot=document.createComment('Flow')
   canvas.before(slot)
   canvas.parentElement.append(expand)
   expand.hidden=false
   open()
  },
  clear(target){
   if(last&&last.laptop===(target.id==='nbLive')){last=null;history.length=0}
   if(!canvas||canvas!==target)return
   exit()
   slot.remove();expand.remove()
   slot=canvas=null
  },
  nativeExit(){exit(true)}
 }
})()
