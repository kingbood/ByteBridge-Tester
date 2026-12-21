'use strict'
// For component snapshots and idle plans only. A live 3D cycle has its own
// shared Flow timeline. This chart never calls a sensor or a native bridge.
window.componentChart=host=>{
 host.classList.add('componentChart')
 host.innerHTML=`
 <div class="ccLegend">
  <div class="ccWarm"><span></span><b></b></div>
  <div class="ccCool"><span></span><b></b></div>
 </div>
 <div class="ccPlot" tabindex="0" role="group" aria-label="Замеры по времени. Листайте стрелками влево и вправо">
  <div class="flowScale ccLeft"></div><div class="flowScale ccRight"></div>
  <svg viewBox="0 0 1000 100" preserveAspectRatio="none" aria-hidden="true">
   <path class="ccGrid" d="M0 0H1000M0 25H1000M0 50H1000M0 75H1000M0 100H1000"/>
   <path class="ccGrid ccTicks"/>
   <path class="ccStages"/>
   <g class="ccWarm"></g><g class="ccCool"></g>
  </svg>
  <div class="ccAxis"></div><div class="ccNow" hidden></div>
  <div class="ccCursor" hidden></div><div class="ccHint" role="tooltip" hidden></div>
 </div>
 <div class="ccBoard" hidden></div>`
 const get=selector=>host.querySelector(selector)
 const legend=get('.ccLegend'),plot=get('.ccPlot'),axis=get('.ccAxis'),now=get('.ccNow'),board=get('.ccBoard')
 const cursor=get('.ccCursor'),hint=get('.ccHint'),stages=get('.ccStages')
 const fmt=new Intl.NumberFormat('ru-RU',{maximumFractionDigits:1})
 const label={idle:'Подготовка',ramp:'Прогрев',stress:'Нагрузка',bench:'Бенчмарк',fill:'Запись шаблонов',verify:'Сверка памяти',
  smart:'SMART',read:'Выборочное чтение',extended:'Последовательное чтение',write:'Запись и сверка',pnp:'Наблюдение PnP',
  vram:'VRAM до прогрева',render:'Рендеринг',warmVram:'VRAM после прогрева'}
 const series=color=>({name:get('.ccLegend .'+color+' span'),value:get('.ccLegend .'+color+' b'),group:get('g.'+color)})
 const heat=series('ccWarm'),activity=series('ccCool')
 const finite=Number.isFinite,points=[]
 const position=t=>100*Math.min(total,Math.max(0,t))/total+'%'
 const set=(el,text)=>{if(el.textContent!==text)el.textContent=text}
 const showNumber=(n,unit)=>finite(n)?fmt.format(n)+unit:'—'
 let kind,total,rate,pnp,interval,selected=-1,step=0,previousArray,index,priorState
 function hide(){cursor.hidden=hint.hidden=true;selected=-1}
 function reset(){
  kind=previousArray=priorState=null
  total=step=index=points.length=0
  axis.replaceChildren()
  get('.ccTicks').removeAttribute('d')
  stages.removeAttribute('d')
  now.hidden=true
  hide()
  for(const s of [heat,activity]){
   s.group.replaceChildren()
   s.path=null
   s.max=0
   set(s.value,'—')
  }
 }
 function scale(){
  if(!total||!plot.clientWidth)return
  const room=Math.max(1,Math.floor(plot.clientWidth/((total>=3600?8.8:6.25)*parseFloat(getComputedStyle(plot).fontSize))))
  const grid=[10,15,30,60,120,300,600,900,1200,1800,2700,3600,7200,10800,14400,21600,43200]
  const intervals=total<300?6:total<900?5:Math.max(total/300,4)
  const next=grid.find(x=>total/x<=Math.min(room,intervals))||total
  if(step===next)return
  step=next
  axis.replaceChildren()
  let lines=''
  function tick(sec){
   const el=document.createElement('span')
   el.textContent=time(sec)
   el.style.left=position(sec)
   axis.append(el)
   lines+='M'+1000*sec/total+' 0V100'
  }
  for(let t=0;t<total;t+=step)if(!t||total-t>=total/room)tick(t)
  tick(total)
  get('.ccTicks').setAttribute('d',lines)
 }
 new ResizeObserver(()=>{scale();hide()}).observe(plot)
 function range(series,value,side){
  if(value===series.max)return
  series.max=value
  series.group.setAttribute('transform','translate(0 100) scale(1 '+(-100/value)+')')
  if(side)get(side).replaceChildren(...[value,value/2,0].map(v=>{
   const el=document.createElement('span')
   el.textContent=fmt.format(v)
   return el
  }))
 }
 function plan(type,seconds){
  reset()
  kind=type
  total=seconds
  rate=['ssd','hdd','ram'].includes(kind)
  pnp=kind==='mb'
  interval=kind==='ssd'||kind==='hdd'?Math.max(3,seconds/1800+1):2
  plot.hidden=legend.hidden=!total
  // The zero-duration DirectX compatibility probe has no profile clock.
  board.hidden=!!total||!pnp
  if(!total)return
  host.classList.toggle('ccRate',rate)
  get('.ccLeft').hidden=pnp
  get('.ccRight').hidden=true
  set(heat.name,pnp?'Прошло':kind==='ram'?'Температура CPU':'Температура')
  set(activity.name,pnp?'Отметки PnP':rate?'Скорость':'Загрузка')
  heat.unit=' °C'
  activity.unit=rate?' МиБ/с':'%'
  range(heat,100,'.ccLeft')
  if(!rate)range(activity,100)
  scale()
 }
 // Keep completed chunks immutable. Only the newest short path changes on
 // each sample. Rate has a separate right-hand scale in MiB/s.
 function line(series,x,y,join){
  if(!finite(y)){series.end=null;return}
  if(!series.path||series.count>=128){
   series.path=document.createElementNS('http://www.w3.org/2000/svg','path')
   series.group.append(series.path)
   series.d=join&&series.end?'M'+series.end:''
   series.count=0
  }
  const end=x+' '+y.toFixed(2)
  series.d+=pnp?'M'+x+' 35V65':join&&series.end?'L'+end:'M'+end+'h0'
  series.end=end
  series.count++
  series.path.setAttribute('d',series.d)
 }
 function add(s){
  const before=points.at(-1)
  if(!finite(s.sec)||s.sec<0||before&&s.sec<before.sec||pnp&&s.phase!=='pnp')return
  const x=(1000*Math.min(s.sec,total)/total).toFixed(3)
  if(before&&before.phase!==s.phase)stages.setAttribute('d',(stages.getAttribute('d')||'')+'M'+x+' 0V100')
  const temp=finite(s.temp)&&s.temp>=0&&s.temp<=150?s.temp:null
  const y=rate?s.rate:s.load
  const value=finite(y)&&y>=0&&(rate||y<=100)?y:null
  if(temp>heat.max){
   range(heat,Math.ceil(temp/20)*20,'.ccLeft')
   if(!rate)range(activity,heat.max)
  }
  if(rate&&finite(value)&&(!activity.max||value>activity.max)){
   const digits=10**Math.floor(Math.log10(Math.max(10,value)))
   const max=[1,2,5,10].find(n=>n*digits>=value)*digits
   get('.ccRight').hidden=false
   range(activity,max,'.ccRight')
  }
  const join=before&&s.sec-before.sec<=interval&&!s.gpuTelemetryGap&&!before.gap
  if(!pnp)line(heat,x,temp,join)
  line(activity,x,pnp?1:value,join&&(!rate||before.phase===s.phase))
  points.push({sec:s.sec,phase:s.phase,temp,value,gap:s.gpuTelemetryGap})
 }
 function render({kind:type,seconds,samples=[],state,elapsed,device}){
  const duration=finite(seconds)&&seconds>0?seconds:0
  const newHistory=previousArray&&samples!==previousArray&&samples[0]!==previousArray[0]
  if(kind!==type||duration!==total||newHistory||state!==priorState&&state!=='running')plan(type,duration)
  priorState=state
  if(!total){
   if(!pnp)return
   const fields=['Ревизия','BIOS','Слоты RAM по SMBIOS','Установлено модулей']
   if(!board.childElementCount)for(const name of fields){
    const row=document.createElement('div')
    row.textContent=name
    row.append(document.createElement('b'));board.append(row)
   }
   fields.forEach((key,i)=>set(board.children[i].lastChild,String(device?.facts?.[key]??'—')))
   return
  }
  // The host periodically compacts its history. Resume from the last real
  // observation instead of losing already plotted points during a long scan.
  if(samples!==previousArray){
   const last=points.at(-1)
   index=last?samples.findIndex(s=>s.sec>last.sec):0
   if(index<0)index=samples.length
   previousArray=samples
  }
  while(index<samples.length)add(samples[index++])
  const p=points.at(-1)
  const sec=Math.max(p?.sec||0,finite(elapsed)?elapsed:0)
  now.hidden=!p
  if(p)now.style.left=position(sec)
  set(heat.value,pnp?time(sec):showNumber(p?.temp,heat.unit))
  set(activity.value,pnp?(p?String(points.length):'—'):showNumber(p?.value,activity.unit))
 }
 function show(i){
  const p=points[i]
  if(!p)return hide()
  if(selected===i)return
  selected=i
  hint.textContent=time(p.sec)+' · '+(label[p.phase]||'Замер')+(pnp?'':'\n'+heat.name.textContent+'  '+showNumber(p.temp,heat.unit)+'\n'+activity.name.textContent+'  '+showNumber(p.value,activity.unit))
  cursor.style.left=position(p.sec)
  hint.hidden=cursor.hidden=false
  hint.style.left=Math.max(-20,Math.min(plot.clientWidth*Math.min(p.sec/total,1)-12,plot.clientWidth-hint.offsetWidth))+'px'
 }
 plot.onpointermove=e=>{
  const box=plot.getBoundingClientRect(),at=(e.clientX-box.left)*total/box.width
  let lo=0,hi=points.length-1
  if(hi<0)return
  while(lo<hi){
   const mid=(lo+hi)>>1
   if(points[mid].sec<at)lo=mid+1
   else hi=mid
  }
  const i=lo&&at-points[lo-1].sec<points[lo].sec-at?lo-1:lo
  if(Math.abs(points[i].sec-at)>Math.max(.5,total*4/box.width))return hide()
  show(i)
 }
 plot.onpointerleave=plot.onblur=hide
 plot.onkeydown=e=>{
  if(!points.length||!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return
  e.preventDefault()
  const last=points.length-1
  show(e.key==='Home'?0:e.key==='End'||selected<0?last:Math.max(0,Math.min(last,selected+(e.key==='ArrowLeft'?-1:1))))
 }
 return {render,reset}
}
