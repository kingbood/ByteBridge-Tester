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
 <div id="flowActions">
  <button id="flowExit" aria-label="Свернуть без остановки теста" title="Вернуться к проверке без остановки">Свернуть <kbd>Esc</kbd></button>
  <button id="flowTheme" class="icon" aria-label="Сменить тему"></button>
  <button id="flowStop">Остановить</button>
 </div>`
 document.body.append(root)
 const expand=document.createElement('button')
 expand.id='flowExpand'
 expand.textContent='На весь экран'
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
  el('flowMode').textContent='DirectX 11 · '+width+' × '+width*9/16
  el('flowStats').innerHTML=
   stat('Загрузка',unit(s.load,'%'))+stat('GPU',temp(s.temp,v.stopC))+
   (warm?'':stat('FPS',unit(v.sceneFps))+stat('Сверка',unit(s.rate,' пар/с')))+
   stat('Ядро',unit(s.mhz,' МГц'))+stat('Память',unit(s.memoryMhz,' МГц'))+
   stat('Hotspot',temp(s.hotspot,v.hotspotStopC))+stat('VRAM',temp(s.memoryC,v.vramStopC))+
   stat('Занято',used)+stat('Питание',unit(s.watts,' Вт'))+
   stat('Вентилятор',fan(0))+(fan(1)!=='—'?stat('Вентилятор 2',fan(1)):'')+
   (warm?'':stat('Мин / ср / макс',[v.sceneMin,v.sceneAvg,v.sceneMax].map(x=>unit(x)).join(' / '))+
   stat('Кадры / пары',unit(v.sceneFrames)+' / '+unit(v.dxFrames))+stat('Время кадра',unit(v.sceneMs,' мс')))+
   '<small>°C / порог остановки · — нет данных'+(warm?'':'<br>FPS с учётом сверки и пауз')+'</small>'
  el('flowKind').textContent=laptop?'Проверка ноутбука':'Проверка GPU'
  el('flowPhase').textContent=warm?'Подбор нагрузки':'Стресс-тест 3D'
  const steps=el(laptop?'nbSteps':'steps')
  el('flowSteps').replaceChildren(...Array.from(steps.children,node=>{
   const copy=node.cloneNode(true)
   copy.querySelector('small')?.remove()
   return copy
  }))
  const state=warm?'Прогрев вне зачёта'+(v.dxCooling?' · снижаем нагрузку':''):v.dxCooling?'Снижаем нагрузку':v.dxCalReady===0?'При прогреве не удалось удержать нагрузку. Продолжаем замер.':''
  if(el('flowState').textContent!==state)el('flowState').textContent=state
  tick()
 }
 return {
  tick,
  sample(target,s,v,width,name){
   if(s.phase!=='gpuWarmup'&&s.phase!=='render')return
   last={s,v:v||{},laptop:target.id==='nbLive',width,name}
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
   if(last&&last.laptop===(target.id==='nbLive'))last=null
   if(!canvas||canvas!==target)return
   exit()
   slot.remove();expand.remove()
   slot=canvas=null
  },
  nativeExit(){exit(true)}
 }
})()
