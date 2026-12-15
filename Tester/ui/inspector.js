'use strict'
// Live telemetry is local to this dialog. During a test use only worker samples.
const InspectorUI=(()=>{
 const el=id=>document.getElementById(id)
 const dlg=el('inspector'),menu=el('insp-menu'),data=el('insp-data'),trend=el('insp-trend')
 const canvas=el('insp-plot'),status=el('insp-status'),range=el('insp-window')
 const capacity=3600,times=new Float64Array(capacity),channels=new Map()
 const numbers=new Intl.NumberFormat('ru-RU',{maximumFractionDigits:2})
 const format=v=>Number.isFinite(v)?numbers.format(v):'—'
 const icons={'Сводка':'file','Система':'mb','Процессор':'cpu','Видеокарты':'gpu','ОЗУ':'ram','BIOS':'shield','Плата':'mb','Накопители':'ssd'}
 let mode='',request=0,active=null,last=-1,count=0,pointer=null
 function clear(){
   active=null;last=-1;count=0;pointer=null;channels.clear()
   menu.replaceChildren();data.replaceChildren();trend.hidden=true;status.textContent=''
   el('insp-main').scrollTop=0
 }
 function close(){
   if(!mode)return
   if(mode!=='test')send('closeInspector')
   mode='';request++;clear()
   dlg.close();render()
 }
 function show(next){
   if(next!=='test'&&(!local()||state==='running'))return
   mode=next;request++;clear()
   const test=next==='test',overview=next==='overview'
   el('inspectorTitle').textContent=test?'Графики проверки':'Мой компьютер'
   el('inspectModes').hidden=test
   el('overviewMode').setAttribute('aria-pressed',String(overview))
   el('sensorsMode').setAttribute('aria-pressed',String(!overview))
   el('insp-reset').hidden=next!=='sensors'
   el('insp-cancel').hidden=!test||state!=='running'
   el('insp-source').textContent=test?'Данные из проверки · до 3 600 замеров':overview?
     'Сведения остаются на этом компьютере.':'До 3 600 замеров · датчики дисков обновляются примерно раз в 5 с'
   range.value='0'
   if(!dlg.open)dlg.showModal()
   scene.update(true,false)
   if(!test){
     status.textContent=overview?'Читаем сведения Windows…':'Ищем доступные датчики…'
     send('inspect',{mode:next,request})
   }
 }
 function overview(facts){
   const groups=new Map()
   for(const [key,value] of Object.entries(facts)){
     const [group,...rest]=key.split(' · ')
     if(!groups.has(group))groups.set(group,[])
     groups.get(group).push([rest.join(' · ')||group,value])
   }
   if(!groups.size){status.textContent='Windows не вернула сведения об оборудовании.';return}
   const buttons=new Map()
   function select(name){
     for(const [k,b] of buttons)b.setAttribute('aria-pressed',String(k===name))
     const showAll=name==='Сводка'
     data.innerHTML=[...groups].filter(([g])=>showAll||name===g).map(([g,rows])=>
       '<h3>'+esc(g)+'</h3><dl>'+rows.map(([k,v])=>'<dt>'+esc(k)+'</dt><dd>'+esc(v)+'</dd>').join('')+'</dl>').join('')
     el('insp-main').scrollTop=0
   }
   for(const group of ['Сводка',...groups.keys()]){
     const b=document.createElement('button')
     b.innerHTML=icon(icons[group]||'file',19)+esc(group)
     b.onclick=()=>select(group);menu.append(b);buttons.set(group,b)
   }
   select('Сводка')
 }
 function packet(p){
   if(p.request!==request||!dlg.open||mode==='test')return
   const error=p.error||p.data?.error
   if(error){
     status.textContent=error
     el('insp-source').textContent='Для повтора нажмите выбранную вкладку.'
     if(last>=0){add(times[last]+1,[]);refresh()}
     return
   }
   status.textContent=''
   if(mode==='overview'){overview(p.data.facts);return}
   if(p.data.partial)status.textContent='Часть датчиков недоступна.'
   add(p.data.sec,p.data.rows)
   if(!channels.size)status.textContent='Доступных показаний пока нет.'
   refresh()
 }
 // Empty points remain NaN. Never carry the previous value over a lost reading.
 function add(sec,rows){
   if(!Number.isFinite(sec)||sec<0||(last>=0&&sec<times[last]))return
   last=(last+1)%capacity;times[last]=sec;count=Math.min(capacity,count+1)
   for(const c of channels.values())c.values[last]=NaN
   for(const row of rows){
     if(!Number.isFinite(row.value))continue
     if(!channels.has(row.id)){
       if(channels.size>=256)continue
       const c={...row,values:new Float64Array(capacity).fill(NaN),button:null}
       channels.set(c.id,c)
       if(!active)active=c
     }
     const c=channels.get(row.id)
     if(c.unit===row.unit)c.values[last]=row.value
   }
 }
 function testSample(s){
   const rows=[],source=profiles[kind][0]
   const row=(id,label,unit,value,group=source)=>rows.push({id,source:group,label,unit,value})
   if(kind==='gpu'&&s.phase==='render'){
     row('dxLoad','Загрузка 3D','%',s.load,'DirectX 11')
     row('pairs','Сверка кадров','пар/с',s.rate,'DirectX 11')
   }
   for(const name of ['temp','load','hotspot','memoryC','mhz','memoryMhz','watts','rpm']){
     let [label,unit]=keys[name]
     if(kind==='ram'&&name==='temp')label='Температура CPU'
     if(name==='memoryC')label=kind==='ram'?'Температура ОЗУ':'Температура VRAM'
     row(name,label,unit,s[name])
   }
   if(kind==='gpu'&&s.phase!=='render')row('opencl','Вычисления OpenCL','GFLOP/s',s.rate)
   if(kind==='ram'||disk())row('rate',disk()?'Чтение':'Обход буфера','МиБ/с',s.rate)
   add(s.sec,rows)
 }
 function history(samples){
   show('test')
   for(const s of samples.slice(-capacity))testSample(s)
   active=channels.get('dxLoad')||active
   refresh()
 }
 function sample(s){
   if(mode==='test'){testSample(s);refresh()}
 }
 const names={'CPU Package':'Процессор','CPU Total':'Весь процессор','GPU Core':'Ядро GPU','GPU Memory':'Видеопамять','GPU Memory Controller':'Контроллер памяти','GPU Fan':'Вентилятор GPU','GPU Hot Spot':'Горячая точка GPU','GPU Memory Used':'Занято видеопамяти','GPU Memory Free':'Свободно видеопамяти','Temperature':'Температура'}
 function refresh(){
   if(!active){if(mode==='test')status.textContent='Пока нет показаний для графика.';return}
   if(mode==='test')status.textContent=''
   trend.hidden=false
   for(const c of channels.values()){
     if(!c.button){
       let group=Array.from(menu.children).find(g=>g.dataset.source===c.source)
       if(!group){
         group=document.createElement('section');group.dataset.source=c.source
         const h=document.createElement('h3');h.textContent=c.source;group.append(h);menu.append(group)
       }
       const b=document.createElement('button')
       c.title=Object.hasOwn(names,c.label)?names[c.label]:c.label
       b.innerHTML='<span>'+esc(c.title)+'</span><b></b>'
       b.title=c.label+' · '+c.unit
       b.onclick=()=>{active=c;pointer=null;refresh()}
       group.append(b);c.button=b
     }
     c.button.setAttribute('aria-pressed',String(c===active))
     c.button.lastElementChild.textContent=format(c.values[last])+' '+c.unit
   }
   el('insp-channel').textContent=active.title+' · '+active.unit
   el('insp-note').textContent=active.id==='dxLoad'&&!probing&&modeRanges[gpuMode]?
     'Полоса на графике показывает цель '+modeTargets[gpuMode]+' в DirectX 11. При нагреве тестер снижает нагрузку.':
     'Пробелы означают, что в это время показаний не было. Среднее рассчитано по доступным замерам.'
   draw()
 }
 function draw(){
   if(!active||trend.hidden||!dlg.open||!canvas.clientWidth)return
   const w=canvas.clientWidth,h=canvas.clientHeight,scale=Math.min(2,window.devicePixelRatio||1)
   const left=64,right=w-9,bottom=h-16,top=16
   canvas.width=Math.round(w*scale);canvas.height=Math.round(h*scale)
   const ctx=canvas.getContext('2d')
   ctx.scale(scale,scale)
   const style=getComputedStyle(canvas),muted=style.getPropertyValue('--muted'),line=style.getPropertyValue('--line'),blue=style.getPropertyValue('--plot')
   const dx=active.id==='dxLoad',end=times[last],seconds=Number(range.value)
   let points=[],sum=0,n=0,min=Infinity,max=-Infinity
   for(let j=count-1;j>=0;j--){
     const i=(last-j+capacity)%capacity,t=times[i],v=active.values[i]
     if(seconds&&t<end-seconds)continue
     points.push({t,v})
     if(Number.isFinite(v)){min=Math.min(min,v);max=Math.max(max,v);sum+=v;n++}
   }
   const start=points[0].t,pad=Math.max(1,(max-min)*.15)
   const low=active.unit==='%'||!n?0:Math.max(0,Math.floor(min-pad))
   const high=active.unit==='%'?100:n?Math.ceil(max+pad):1
   const x=t=>left+(right-left)*(t-start)/Math.max(end-start,.001)
   const y=v=>bottom-(v-low)/(high-low)*(bottom-top)
   el('insp-start').textContent=time(start);el('insp-end').textContent=time(end)
   el('insp-stats').innerHTML=[['Сейчас',active.values[last]],['Минимум',min],['Среднее',sum/n],['Максимум',max]].map(([k,v])=>'<div>'+k+'<strong>'+format(v)+'</strong></div>').join('')
   ctx.font='600 12px Manrope, sans-serif';ctx.textAlign='right';ctx.textBaseline='middle'
   for(let i=0;i<5;i++){
     const v=low+(high-low)*i/4
     ctx.fillStyle=muted;ctx.fillText(format(v),left-10,y(v),left-12)
     ctx.fillStyle=line;ctx.fillRect(left,y(v),right-left,1)
   }
   if(dx&&!probing&&modeRanges[gpuMode]){
     const [lo,hi]=modeRanges[gpuMode]
     ctx.fillStyle=blue;ctx.globalAlpha=.18;ctx.fillRect(left,y(hi),right-left,y(lo)-y(hi));ctx.globalAlpha=1
   }
   const gradient=ctx.createLinearGradient(0,0,0,bottom)
   gradient.addColorStop(0,blue+'55');gradient.addColorStop(1,blue+'00')
   ctx.strokeStyle=blue;ctx.lineWidth=2;ctx.lineJoin='round'
   const dot=(p,r)=>{ctx.beginPath();ctx.arc(x(p.t),y(p.v),r,0,2*Math.PI);ctx.fillStyle=blue;ctx.fill()}
   let from=null,prev=null
   function finish(){
     if(!from)return
     if(from===prev)dot(prev,3)
     else{
       ctx.stroke();ctx.lineTo(x(prev.t),bottom);ctx.lineTo(x(from.t),bottom)
       ctx.closePath();ctx.fillStyle=gradient;ctx.fill()
     }
     from=null
   }
   for(const p of points){
     if(!Number.isFinite(p.v)){finish();continue}
     if(prev&&p.t-prev.t>5)finish()
     if(!from){from=p;ctx.beginPath();ctx.moveTo(x(p.t),y(p.v))}
     else ctx.lineTo(x(p.t),y(p.v))
     prev=p
   }
   finish()
   let hint=n?n.toLocaleString('ru-RU')+' изм.':'Нет замеров за этот период'
   if(pointer!==null){
     const p=points.reduce((a,b)=>Math.abs(x(a.t)-pointer)<Math.abs(x(b.t)-pointer)?a:b)
     ctx.fillStyle=muted;ctx.fillRect(x(p.t),top,1,bottom-top)
     if(Number.isFinite(p.v))dot(p,4)
     hint=time(p.t)+' · '+format(p.v)+' '+active.unit
   }else if(Number.isFinite(active.values[last]))dot(points.at(-1),3)
   el('insp-point').textContent=hint
 }
 let scheduled=false
 canvas.onpointermove=e=>{
   pointer=e.offsetX
   if(scheduled)return
   scheduled=true
   requestAnimationFrame(()=>{scheduled=false;draw()})
 }
 canvas.onpointerleave=()=>{pointer=null;draw()}
 new ResizeObserver(draw).observe(canvas)
 range.onchange=draw
 el('insp-reset').onclick=()=>{clear();status.textContent='Ждём следующий замер…'}
 el('insp-cancel').onclick=()=>{close();if(state==='running')cancel()}
 el('overviewMode').onclick=()=>show('overview')
 el('sensorsMode').onclick=()=>show('sensors')
 el('exitInspector').onclick=close
 dlg.oncancel=e=>{e.preventDefault();close()}
 return {open:()=>show('overview'),close,packet,history,sample}
})()
