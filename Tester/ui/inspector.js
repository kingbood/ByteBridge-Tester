'use strict'
// Live telemetry is local to this dialog. During a test use only worker samples.
const InspectorUI=(()=>{
 const el=id=>document.getElementById(id)
 const dlg=el('inspector'),menu=el('insp-menu'),data=el('insp-data'),trend=el('insp-trend')
 const status=el('insp-status'),range=el('insp-window')
 const capacity=3600,times=new Float64Array(capacity),channels=new Map()
 const numbers=new Intl.NumberFormat('ru-RU',{maximumFractionDigits:2})
 const format=v=>Number.isFinite(v)?numbers.format(v):'—'
 const icons={'Сводка':'file','Система':'mb','Процессор':'cpu','Видеокарты':'gpu','ОЗУ':'ram','BIOS':'shield','Плата':'mb','Накопители':'ssd'}
 const grid=document.createElement('div'),limit=4
 grid.className='insp-grid'
 const original=document.createElement('article')
 original.className='insp-card'
 original.innerHTML='<div class="line"><h3></h3><button type="button" class="insp-remove">×</button></div><div class="insp-origin"></div>'
 original.append(el('insp-stats'),el('insp-plot'),el('insp-start').parentNode)
 trend.insertBefore(grid,el('insp-note'))
 const hint=document.createElement('p')
 hint.id='insp-hint';hint.setAttribute('role','status')
 trend.insertBefore(hint,grid)
 const template=original.cloneNode(true)
 const panels=Array.from({length:limit},(_,i)=>{
   const card=i?template.cloneNode(true):original
   if(i)for(const e of card.querySelectorAll('[id]'))e.removeAttribute('id')
   const [header,origin,stats,canvas,key]=card.children
   const [title,remove]=header.children,[start,point,end]=key.children
   const cursor=document.createElement('div')
   cursor.className='insp-cursor';cursor.hidden=true
   stats.className='insp-stats'
   stats.innerHTML=['Сейчас','Мин.','Среднее','Макс.'].map(k=>'<div>'+k+'<strong></strong></div>').join('')
   const values=stats.querySelectorAll('strong')
   const graph=document.createElement('div')
   graph.className='insp-graph';graph.append(canvas,cursor);key.before(graph)
   card.hidden=true;grid.append(card)
   const panel={card,title,origin,remove,values,canvas,cursor,start,point,end}
   remove.onclick=()=>toggle(selected[i])
   canvas.onpointermove=e=>hover((e.offsetX-panel.left)/panel.width)
   canvas.onpointerleave=()=>hover(null)
   return panel
 })
 let mode='',request=0,last=-1,count=0,pointer=null,selected=[],manual=false,windowIndices=[]

 function clear(){
   selected=[];manual=false;last=-1;count=0;pointer=null;channels.clear();windowIndices=[]
   for(const p of panels){p.card.hidden=true;p.canvas.width=0;p.cursor.hidden=true}
   menu.scrollTop=0;hint.textContent=''
   menu.replaceChildren();data.replaceChildren();trend.hidden=true;status.textContent=''
   el('insp-main').scrollTop=0
 }
 function close(){
   if(!mode)return
   if(mode!=='test')send('closeInspector')
   mode='';request++;clear()
   dlg.close();render()
 }
 let preferredGroup=null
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
   select(groups.has(preferredGroup)?preferredGroup:'Сводка');preferredGroup=null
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
     }
     const c=channels.get(row.id)
     if(c.unit===row.unit)c.values[last]=row.value
   }
 }
 function testSample(s){
   const rows=[],source=profiles[kind][0]
   const row=(id,label,unit,value,group=source)=>rows.push({id,source:group,label,unit,value})
   if(kind==='gpu'&&s.phase==='render'){
     row('dxLoad','Загрузка 3D','%',s.load,renderApi())
     row('pairs','Сверка кадров','пар/с',s.rate,renderApi())
   }
   for(const name of ['temp','load','hotspot','memoryC','mhz','memoryMhz','watts','rpm']){
     let [label,unit]=keys[name]
     if(kind==='ram'&&name==='temp')label='Температура CPU'
     if(name==='memoryC')label=kind==='ram'?'Температура ОЗУ':'Температура VRAM'
     row(name,label,unit,s[name])
   }
   if(kind==='gpu'&&s.phase==='combined'){
     row('cpuC','Температура CPU','°C',s.cpuC,'Процессор')
     row('cpuLoad','Загрузка CPU','%',s.cpuLoad,'Процессор')
   }
   if(kind==='gpu'&&s.phase!=='gpuWarmup'&&s.phase!=='render'&&s.phase!=='combined')row('opencl','Вычисления OpenCL','GFLOP/s',s.rate)
   if(kind==='ram'||disk())row('rate',disk()?'Чтение':'Обход буфера','МиБ/с',s.rate)
   add(s.sec,rows)
 }
 function history(samples){
   show('test')
   for(const s of samples.slice(-capacity))testSample(s)
   refresh()
 }
 function sample(s){
   if(mode==='test'){testSample(s);refresh()}
 }
 const names={'CPU Package':'Процессор','CPU Total':'Весь процессор','GPU Core':'Ядро GPU','GPU Memory':'Видеопамять','GPU Memory Controller':'Контроллер памяти','GPU Fan':'Вентилятор GPU','GPU Hot Spot':'Горячая точка GPU','GPU Memory Used':'Занято видеопамяти','GPU Memory Free':'Свободно видеопамяти','Temperature':'Температура'}
 // Prefer total CPU/GPU sensors over a list of individual cores.
 function defaults(){
   const all=[...channels.values()]
   if(mode==='test'){
     const ids=channels.has('cpuC')||channels.has('cpuLoad')?
       ['temp','cpuC','load','cpuLoad']:['dxLoad','temp','load','rate','watts','mhz','memoryC','pairs']
     return [...new Set([...ids.map(id=>channels.get(id)),...all])]
       .filter(c=>c&&!(c.id==='load'&&channels.has('dxLoad'))).slice(0,limit)
   }
   const priority=c=>c.label==='CPU Package'&&c.unit==='°C'?0:
     c.label==='CPU Total'&&c.unit==='%'?1:
     c.label==='GPU Core'&&c.unit==='%'?2:c.label==='GPU Core'&&c.unit==='°C'?3:
     c.id==='ram-used'?4:c.unit==='°C'?5:6
   return all.sort((a,b)=>priority(a)-priority(b)).slice(0,limit)
 }
 function toggle(c){
   if(!c)return
   if(selected.includes(c))selected=selected.filter(v=>v!==c)
   else if(selected.length===limit){
     hint.textContent='Уже открыты четыре графика. Закройте один кнопкой × или снимите выбор в списке.'
     return
   }else selected.push(c)
   manual=true;pointer=null;hint.textContent=''
   refresh()
 }
 function refresh(){
   if(!channels.size){if(mode==='test')status.textContent='Пока нет показаний для графика.';return}
   if(mode==='test')status.textContent=''
   trend.hidden=false
   if(!manual&&(mode==='test'||selected.length<limit))selected=defaults()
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
       b.onclick=()=>toggle(c)
       group.append(b);c.button=b
     }
     const index=selected.indexOf(c)
     c.button.setAttribute('aria-pressed',String(index>=0))
     c.button.dataset.slot=index+1
     c.button.lastElementChild.textContent=format(c.values[last])+' '+c.unit
   }
   el('insp-channel').textContent='Графики · '+selected.length+' / '+limit
   grid.dataset.count=selected.length
   panels.forEach((p,i)=>{
     const c=selected[i]
     p.card.hidden=!c
     if(!c)return
     p.title.textContent=c.title+' · '+c.unit
     p.origin.textContent=c.source;p.origin.title=c.source
     p.canvas.setAttribute('aria-label',c.source+' · '+p.title.textContent)
     p.remove.setAttribute('aria-label','Убрать график «'+p.title.textContent+'»')
   })
   el('insp-note').textContent=selected.some(c=>c.id==='dxLoad')&&!probing&&modeRanges[gpuMode]?
     ringTest(singleTest)?renderApi()+' · цель 100%. На графике показаны замеры. Нагрузка подаётся без регулирования.':
     'Полоса на графике показывает цель '+gpuTargetLabel()+' в '+renderApi()+'.':
     'Выберите до четырёх датчиков в списке. Пробелы означают, что в это время показаний не было.'
   draw()
 }
 function draw(){
   if(!selected.length||trend.hidden||!dlg.open)return
   const seconds=Number(range.value)
   windowIndices=[]
   for(let j=count-1;j>=0;j--){
     const i=(last-j+capacity)%capacity
     if(!seconds||times[i]>=times[last]-seconds)windowIndices.push(i)
   }
   selected.forEach((c,i)=>plot(c,panels[i]))
   hover(pointer)
 }
 function plot(active,panel){
   const {canvas}=panel
   const w=canvas.clientWidth,h=canvas.clientHeight,scale=Math.min(2,window.devicePixelRatio||1)
   if(!w||!h)return
   const left=w<380?48:64,right=w-7,bottom=h-11,top=11
   panel.left=left;panel.width=right-left
   const width=Math.round(w*scale),height=Math.round(h*scale)
   if(canvas.width!==width||canvas.height!==height){canvas.width=width;canvas.height=height}
   const ctx=canvas.getContext('2d')
   ctx.setTransform(scale,0,0,scale,0,0);ctx.clearRect(0,0,w,h)
   const style=getComputedStyle(canvas),muted=style.getPropertyValue('--muted'),line=style.getPropertyValue('--line'),blue=style.getPropertyValue('--plot').trim()
   const dx=active.id==='dxLoad',end=times[last]
   let sum=0,n=0,min=Infinity,max=-Infinity
   for(const i of windowIndices){
     const v=active.values[i]
     if(Number.isFinite(v)){min=Math.min(min,v);max=Math.max(max,v);sum+=v;n++}
   }
   const start=times[windowIndices[0]],pad=Math.max(1,(max-min)*.15)
   const low=active.unit==='%'||!n?0:Math.max(0,Math.floor(min-pad))
   const high=active.unit==='%'?100:n?Math.ceil(max+pad):1
   const x=i=>left+(right-left)*(times[i]-start)/Math.max(end-start,.001)
   const y=v=>bottom-(v-low)/(high-low)*(bottom-top)
   panel.start.textContent=time(start);panel.end.textContent=time(end)
   panel.summary=n?n.toLocaleString('ru-RU')+' изм.':'Нет замеров'
   ;[active.values[last],min,sum/n,max].forEach((v,i)=>panel.values[i].textContent=format(v))
   ctx.font='600 12px Manrope, sans-serif';ctx.textAlign='right';ctx.textBaseline='middle'
   const divisions=h<136?2:4
   for(let i=0;i<=divisions;i++){
     const v=low+(high-low)*i/divisions
     ctx.fillStyle=muted;ctx.fillText(format(v),left-10,y(v),left-12)
     ctx.fillStyle=line;ctx.fillRect(left,y(v),right-left,1)
   }
   if(dx&&!probing&&modeRanges[gpuMode]){
     const [lo,hi]=[100,100]
     ctx.fillStyle=blue;ctx.globalAlpha=.18;ctx.fillRect(left,y(hi),right-left,Math.max(1,y(lo)-y(hi)));ctx.globalAlpha=1
   }
   const gradient=ctx.createLinearGradient(0,0,0,bottom)
   gradient.addColorStop(0,blue+'55');gradient.addColorStop(1,blue+'00')
   ctx.strokeStyle=blue;ctx.lineWidth=2;ctx.lineJoin='round'
   const dot=(p,r)=>{ctx.beginPath();ctx.arc(x(p),y(active.values[p]),r,0,2*Math.PI);ctx.fillStyle=blue;ctx.fill()}
   let from=null,prev=null
   function finish(){
     if(from===null)return
     if(from===prev)dot(prev,3)
     else{
       ctx.stroke();ctx.lineTo(x(prev),bottom);ctx.lineTo(x(from),bottom)
       ctx.closePath();ctx.fillStyle=gradient;ctx.fill()
     }
     from=null
   }
   for(const i of windowIndices){
     const value=active.values[i]
     if(!Number.isFinite(value)){finish();continue}
     if(prev!==null&&times[i]-times[prev]>5)finish()
     if(from===null){from=i;ctx.beginPath();ctx.moveTo(x(i),y(value))}
     else ctx.lineTo(x(i),y(value))
     prev=i
   }
   finish()
   if(Number.isFinite(active.values[last]))dot(last,3)
 }
 // Synchronise the timestamp, even when a particular sensor has no value.
 // Move only the cursor while hovering, without re-drawing thousands of samples.
 function hover(fraction){
   pointer=fraction
   if(!windowIndices.length)return
   const start=times[windowIndices[0]],duration=times[last]-start
   let index=last
   if(fraction!==null){
     const target=start+Math.min(1,Math.max(0,fraction))*duration
     let lo=0,hi=windowIndices.length-1
     while(lo<hi){
       const mid=(lo+hi)>>1
       if(times[windowIndices[mid]]<target)lo=mid+1
       else hi=mid
     }
     index=windowIndices[lo]
     const before=windowIndices[lo-1]
     if(lo>0&&target-times[before]<times[index]-target)index=before
   }
   selected.forEach((c,i)=>{
     const p=panels[i]
     p.cursor.hidden=fraction===null
     if(fraction!==null)p.cursor.style.left=p.left+p.width*(times[index]-start)/Math.max(.001,duration)+'px'
     p.point.textContent=fraction===null?p.summary:time(times[index])+' · '+format(c.values[index])+' '+c.unit
   })
 }
 new ResizeObserver(draw).observe(grid)
 range.onchange=()=>{pointer=null;draw()}
 el('insp-reset').onclick=()=>{clear();status.textContent='Ждём следующий замер…'}
 el('insp-cancel').onclick=()=>{close();if(state==='running')cancel()}
 el('overviewMode').onclick=()=>show('overview')
 el('sensorsMode').onclick=()=>show('sensors')
 el('exitInspector').onclick=close
 dlg.oncancel=e=>{e.preventDefault();close()}
 return {open:group=>{preferredGroup=group;show('overview')},sensors:()=>show('sensors'),close,packet,history,sample}
})()
