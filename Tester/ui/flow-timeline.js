'use strict'
// One plot per GPU run. Time on the axis is measured profile time. Warm-up,
// context changes and the pre-VRAM safety hold are unscored. Retain all of
// their readings at the boundary, with their own real times in the tooltip.
window.flowTimeline=host=>{
 const chart=document.createElement('section')
 chart.id='flowChart'
 chart.hidden=true
 chart.setAttribute('aria-label','Температура и загрузка GPU за всю проверку')
 chart.innerHTML=`
 <div id="flowLegend">
  <strong id="flowOutcome" hidden></strong>
  <div class="flowHeat">Температура <b id="flowCelsius">—</b></div>
  <div class="flowUtil">Загрузка <b id="flowUsage">—</b></div>
 </div>
 <div id="flowPlot" tabindex="0" role="group" aria-label="Время по плану. Стрелки влево и вправо листают замеры, включая прогрев и переходы">
  <div class="flowScale"><span>100</span><span>50</span><span>0</span></div>
  <svg viewBox="0 0 1000 100" preserveAspectRatio="none" aria-hidden="true">
   <path d="M0 0H1000M0 25H1000M0 50H1000M0 75H1000M0 100H1000" class="flowGrid"/>
   <path id="flowTicks" class="flowGrid"/>
   <g id="flowUsageLine" class="flowUtil"></g>
   <g id="flowTempLine" class="flowHeat"></g>
  </svg>
  <div id="flowMarks"></div><div id="flowAxis"></div>
  <div id="flowNow"></div><div id="flowPointer" hidden></div>
  <div id="flowHint" role="tooltip" hidden></div>
 </div>`
 const get=id=>chart.querySelector('#flow'+id)
 const plot=get('Plot'),axis=get('Axis'),marks=get('Marks'),now=get('Now')
 const hint=get('Hint'),pointer=get('Pointer')
 const labels={idle:'Первичная проверка',vram:'VRAM до прогрева',stress:'Вычисления OpenCL',gpuRest:'Отдых перед DirectX 11',
  handoff:'Переход к OpenGL',afterGl:'Подготовка к VRAM',warmVram:'VRAM после прогрева',bench:'Бенчмарк'}
 const readings=[],finite=Number.isFinite
 const format=(x,u)=>finite(x)?Math.round(x)+u:'Нет данных'
 const line=(field,id,legend,unit)=>({field,group:get(id),legend:get(legend),unit})
 const lines=[line('load','UsageLine','Usage','%'),line('temp','TempLine','Celsius',' °C')]
 let planned=0,total=0,dock,selected=-1,step=0,glSeconds=0
 const position=seconds=>100*seconds/total+'%'
 function hideHint(){hint.hidden=pointer.hidden=true;selected=-1}
 function scale(){
  if(!total||chart.hidden)return
  const room=Math.max(2,Math.floor(plot.clientWidth/(total>=3600?68:48)))
  const spacing=[300,600,900,1200,1800,2700,3600].find(x=>total/x<=room)||total
  if(step===spacing)return
  step=spacing
  axis.replaceChildren()
  let grid=''
  function tick(at){
   const el=document.createElement('span')
   el.textContent=time(at)
   el.style.left=position(at)
   axis.append(el)
   const x=1000*at/total
   grid+='M'+x+' 0V100'
  }
  for(let at=0;at<total;at+=step)if(!at||total-at>=total/room*.82)tick(at)
  tick(total)
  get('Ticks').setAttribute('d',grid)
 }
 new ResizeObserver(scale).observe(plot)
 function start(laptop,seconds,extra){
  reset()
  planned=seconds
  glSeconds=Math.min(extra,600)
  total=seconds+extra
  dock=document.querySelector(laptop?'#nb .monitor':'main .monitor')
  dock.before(chart)
  chart.hidden=false
  scale()
 }
 function overlay(on){
  if(!dock)return
  if(on)host.append(chart)
  else dock.before(chart)
  hideHint()
 }
 function reset(){
  readings.length=0
  planned=total=step=glSeconds=0
  dock=null;chart.hidden=true
  hideHint()
  marks.replaceChildren()
  get('Outcome').hidden=true
  now.style.left='0%'
  for(const l of lines){
   l.group.replaceChildren()
   l.legend.textContent='—'
   l.path=null
  }
 }
 function outcome(report){
  // Report.Finish also uses critical for device/driver faults. A generic
  // incomplete report must never be labelled a protective shutdown.
  const v=report.results||{}
  const hardware=report.state==='fault'||finite(v.dxHresult)||v.displayResets>0||v.wheaEvents>0||v.gpuPreflightErrors>0
  const protection=report.severity==='critical'&&report.state==='incomplete'&&!hardware&&!(v.thermalFlags>0)
  const label=hardware?'Обнаружены ошибки':protection?'Защитная остановка':v.thermalFlags>0?'Обнаружен троттлинг':''
  const badge=get('Outcome')
  badge.textContent=label
  badge.title=report.reason||''
  badge.hidden=!label
 }
 function profileTime(s,v){
  const rest=total-planned-glSeconds,gl=v.glRunning===1,dx=planned*.3+rest,afterDx=planned*.8+rest
  if(s.phase==='gpuRest')return s.sec
  if(s.phase==='handoff'||v.handoff)return afterDx
  if(s.phase==='afterGl')return afterDx+glSeconds
  if(s.phase==='gpuWarmup')return gl?afterDx:dx
  const warm=v.profileWarmup??v.dxWarmupSec??0
  if(s.phase==='render'&&finite(v.apiSec))
   return (gl?afterDx:dx)+Math.min(gl?glSeconds:planned*.5,Math.max(0,v.apiSec-(v.dxWarmupSec||0)))
  if(s.phase==='warmVram'||s.phase==='bench')return s.sec-warm-(v.glExtensionSec||0)+glSeconds
  return s.sec-warm
 }
 function add(s,v){
  if(!total||!finite(s.sec)||s.sec<0)return
  const prior=readings.at(-1)
  if(prior&&s.sec<prior.wall)return
  const api=v.glRunning?'OpenGL':'DirectX 11'
  const name=v.handoff?labels.handoff:s.phase==='gpuWarmup'?api+' · подготовка':s.phase==='render'?api:labels[s.phase]||'Проверка GPU'
  const sec=Math.min(total,Math.max(prior?.sec||0,profileTime(s,v)))
  const point={name,sec,wall:s.sec,gap:s.gpuTelemetryGap===true}
  if(prior&&name!==prior.name){
   const mark=document.createElement('span')
   mark.style.left=position(sec)
   mark.title=name
   mark.dataset.index=readings.length
   marks.append(mark)
  }
  const x=(1000*sec/total).toFixed(3)
  for(const l of lines){
   const y=s[l.field]
   const valid=finite(y)&&y>=(l.field==='temp'?5:0)&&y<=(l.field==='temp'?145:100)
   l.legend.textContent=valid?format(y,l.unit):'—'
   if(!valid)continue
   point[l.field]=y
   const cmd=x+' '+(100-Math.min(100,y)).toFixed(2)
   const join=prior&&finite(prior[l.field])&&s.sec-prior.wall<=2&&!point.gap&&!prior.gap
   // Only the last short path is ever re-parsed. SVG scales the completed
   // chunks on resize. No per-frame work or additional sensor polling.
   if(!l.path||l.count>=160){
    l.path=document.createElementNS('http://www.w3.org/2000/svg','path')
    l.group.append(l.path)
    l.d=join?'M'+l.end:''
    l.count=0
   }
   l.d+=join?'L'+cmd:'M'+cmd+'h0'
   l.end=cmd;l.count++
   l.path.setAttribute('d',l.d)
  }
  readings.push(point)
  now.style.left=position(sec)
 }
 function show(index){
  const p=readings[index]
  if(!p)return hideHint()
  selected=index
  hint.textContent=time(p.wall)+'  ·  '+p.name+'\nТемпература  '+format(p.temp,' °C')+'\nЗагрузка  '+format(p.load,'%')+
   (p.gap?'\nПерерыв в телеметрии':'')
  pointer.style.left=position(p.sec)
  hint.hidden=pointer.hidden=false
  const x=plot.clientWidth*p.sec/total
  hint.style.left=Math.max(-28,Math.min(x-16,plot.clientWidth-hint.offsetWidth))+'px'
 }
 plot.onpointermove=e=>{
  const box=plot.getBoundingClientRect()
  const at=(e.clientX-box.left)*total/box.width
  const index=e.target.dataset.index
  if(index!==undefined)return show(+index)
  if(!readings.length||at>readings.at(-1).sec+total/box.width)return hideHint()
  let lo=0,hi=readings.length-1
  while(lo<hi){
   const mid=(lo+hi)>>1
   if(readings[mid].sec<at)lo=mid+1
   else hi=mid
  }
  const near=lo&&at-readings[lo-1].sec<readings[lo].sec-at?lo-1:lo
  if(Math.abs(readings[near].sec-at)>Math.max(1,total*3/box.width))return hideHint()
  if(selected!==near)show(near)
 }
 plot.onpointerleave=plot.onblur=hideHint
 plot.onkeydown=e=>{
  if(!readings.length||!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return
  e.preventDefault()
  const last=readings.length-1
  show(e.key==='Home'?0:e.key==='End'||selected<0?last:Math.max(0,Math.min(last,selected+(e.key==='ArrowLeft'?-1:1))))
 }
 return {start,overlay,reset,add,outcome,
  resolve(laptop,extra){if(!readings.length&&extra!==total-planned)start(laptop,planned,extra)},
  get elapsed(){return readings.at(-1)?.sec??0},get total(){return total},
  get empty(){return !readings.length}}
}
