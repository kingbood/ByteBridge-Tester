// The PC cannot identify an external socket from a Windows device list.
// Device identities stay in this dialog. Save only explicit user choices.
;(()=>{
'use strict'
const groups=[
 ['USB и карты','M3 6h18v12H3z M7 9h10v2H7z',['UsbA','UsbC','Card','Ps2']],
 ['Видео','M2 4h20v13H2z M12 17v4 M7 21h10',['Hdmi','Dp','Vga','Dvi']],
 ['Звук','M3 16v-4a9 9 0 0 1 18 0v4 M3 13h4v7H5a2 2 0 0 1-2-2z M21 13h-4v7h2a2 2 0 0 0 2-2z',['Audio','Mic']],
 ['Сеть и связь','M2 9a15 15 0 0 1 20 0 M5 13a10 10 0 0 1 14 0 M9 17a5 5 0 0 1 6 0 M12 20h.1',['Lan','Wifi','Bt']],
 ['На плате','M4 3h16v18H4z M8 7h5v5H8z M16 7v5 M8 16h8',['Sata','M2','Pcie','Dimm','Fan','Front','Power']]
]
// Name, optional observation channel, functional test cue.
const types={
 UsbA:['USB-A','usb','Подключите исправную мышь и проверьте движение курсора и щелчок. Одного питания недостаточно.'],
 UsbC:['USB-C','usb','Проверьте передачу данных с исправным устройством и кабелем. Зарядка сама по себе этого не подтверждает.'],
 Card:['Картридер','card','Вставьте подходящую карту памяти. Откройте знакомый файл, затем безопасно извлеките карту.'],
 Ps2:['PS/2',null,'Мышь или клавиатуру подключают только к обесточенному компьютеру. Отметьте результат предыдущей проверки.'],
 Hdmi:['HDMI','display','Проверьте изображение на мониторе с выбранным входом HDMI.'],
 Dp:['DisplayPort','display','Выберите на мониторе вход DisplayPort и проверьте изображение.'],
 Vga:['VGA','display','Выберите вход VGA и проверьте чёткость картинки и цвета.'],
 Dvi:['DVI','display','Выберите вход DVI и проверьте изображение.'],
 Audio:['Наушники','audio','Включите звук на небольшой громкости. Проверьте левый и правый каналы в наушниках.'],
 Mic:['Микрофон','audio','Выберите микрофон в настройках звука Windows. Произнесите пару слов и проверьте индикатор входа.'],
 Lan:['Ethernet','lan','Подключите исправный сетевой кабель к роутеру. Проверьте доступ к локальной сети по кабелю.'],
 Wifi:['Wi-Fi',null,'Подключитесь к знакомой сети Wi-Fi. Проверьте, что через неё открывается доступный сетевой ресурс.'],
 Bt:['Bluetooth',null,'Выполните сопряжение и проверьте действие, например щелчок мыши или звук в наушниках.'],
 Sata:['SATA',null,'Для SATA проверяют обнаружение накопителя и чтение данных.'],
 M2:['M.2',null,'Для M.2 проверяют работу совместимого модуля с подходящим интерфейсом.'],
 Pcie:['PCI Express',null,'Для PCIe проверяют определение совместимой карты и её работу в выбранном слоте.'],
 Dimm:['Слот ОЗУ',null,'Для слота проверяют распознавание совместимой планки и результат теста памяти.'],
 Fan:['Вентилятор',null,'Для разъёма проверяют вращение вентилятора и показания оборотов, если они доступны.'],
 Front:['Передняя панель',null,'Проверяют кнопки и индикаторы корпуса по схеме конкретной платы.'],
 Power:['Питание',null,'Проверку разъёмов питания и совместимости кабелей выполняет специалист.']
}
const states=['Без отметки','Нет такого разъёма','Нечем проверить','Windows увидела подключение','Работу проверил пользователь','Неисправность подтвердил пользователь','Результат неясен']
const titles=['','Нет такого разъёма','Нечем проверить','Windows увидела подключение','Проверил, работает','Есть неисправность','Результат неясен']
const icons=['','M5 12h14','M3 7h18v10H3z M9 10h6 M4 3l16 18','M3 4h18v13H3z M8 21h8 M12 17v4','M4 12l5 5L20 6','M12 3 2 20h20z M12 9v4 M12 16v.2','M8 8a4 4 0 1 1 6 3.5q-2 1-2 2.5 M12 18v.1']
const svg=(d,n=17)=>`<svg aria-hidden="true" width="${n}" height="${n}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round"><path d="${d}"/></svg>`
const parse=key=>{
 if(typeof key!=='string')return null
 // Some type names end with a digit. Match the complete prefix before parsing the index.
 for(const type of Object.keys(types)){
  if(key.startsWith(type)&&/^(?:[1-9]|[12]\d|3[0-2])$/.test(key.slice(type.length)))return [type,Number(key.slice(type.length))]
 }
 return null
}
function label(key){
 const item=parse(key)
 return item?types[item[0]][0]+' №'+item[1]:'Неизвестный разъём'
}
const state=value=>Number.isInteger(Number(value))&&Number(value)>=1&&Number(value)<=6?states[Number(value)]:states[0]
const internal=type=>groups[4][2].includes(type)
const category=type=>groups.findIndex(g=>g[2].includes(type))

// Point clouds are sampled from three-dimensional rims, contacts and housings.
// Units are local to the illustration, not measurements of the user's hardware.
function socketModel(type){
 const points=[]
 let seed=127
 const rnd=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
 function line(a,b,tone=0,z=0,end=z){
  const n=Math.max(1,Math.ceil(Math.hypot(b[0]-a[0],b[1]-a[1],end-z)*1.6))
  for(let i=0;i<n;i++){
   const t=(i+rnd())/n,j=rnd()<.07?2.8:.83
   points.push([a[0]+(b[0]-a[0])*t+(rnd()-.5)*j,a[1]+(b[1]-a[1])*t+(rnd()-.5)*j,z+(end-z)*t,tone])
  }
 }
 function path(p,tone=0,z=0,loop=true){
  for(let i=0;i<p.length-(loop?0:1);i++)line(p[i],p[(i+1)%p.length],tone,z)
 }
 function arc(x,y,r,start=0,end=2*Math.PI){
  const n=Math.ceil((end-start)*r/3),out=[]
  for(let i=0;i<=n;i++){
   const a=start+i*(end-start)/n
   out.push([x+r*Math.cos(a),y+r*Math.sin(a)])
  }
  return out
 }
 function rect(x,y,w,h,r=0){
  const a=w/2-r,b=h/2-r,ps=[[x+a,y-b],[x+a,y+b],[x-a,y+b],[x-a,y-b]]
  return r?ps.flatMap(([u,v],i)=>arc(u,v,r,(i-1)*Math.PI/2,i*Math.PI/2)):ps
 }
 function rim(p,depth=21){
  path(p,2,-depth)
  const stride=Math.max(1,Math.ceil(p.length/12))
  for(let i=0;i<p.length;i+=stride)line(p[i],p[i],1,0,-depth)
  path(p,0)
 }
 function pins(count,x,y,step,h,z=-2){
  for(let i=0;i<count;i++)line([x+i*step,y],[x+i*step,y+h],3,z)
 }
 const slot=(w,h,r)=>{rim(rect(0,0,w,h,r));path(rect(0,0,w-8,h-8,Math.max(0,r-4)),1,-1)}
 switch(type){
  case 'UsbA':
   slot(142,62,5)
   path(rect(0,-8,116,15,2),1,-5)
   for(const x of [-41,-14,14,41])path(rect(x,-5,12,5),3,-4)
   for(const x of [-31,31])path(rect(x,24,16,3),0,-5)
   break
  case 'UsbC':
   slot(168,55,27)
   path(rect(0,0,124,10,5),0,-4)
   pins(12,-44,0,8,4)
   break
  case 'Hdmi':
   rim([[-80,-25],[80,-25],[80,10],[60,26],[-60,26],[-80,10]])
   path([[-75,-20],[75,-20],[75,8],[58,21],[-58,21],[-75,8]],1,-1)
   path(rect(0,0,113,10),0,-4)
   pins(19,-45,-4,5,8)
   break
  case 'Dp':
   rim([[-74,-24],[74,-24],[74,8],[57,25],[-74,25]])
   path([[-70,-20],[70,-20],[70,7],[56,20],[-70,20]],1,-2)
   path(rect(-4,1,118,10),0,-4)
   pins(20,-53,-3,5,8)
   break
  case 'Vga':case 'Dvi':{
   const w=type==='Vga'?54:76
   rim([[-w,-25],[w,-25],[w-10,25],[-w+10,25]])
   for(const side of [-1,1]){
    path(arc(side*(w+19),0,11),1)
    path(arc(side*(w+19),0,6),0)
   }
   for(let j=0;j<3;j++){
    const vga=type==='Vga'
    for(let i=0;i<(vga?5:8);i++)path(arc((vga?-31+(j%2)*7:-53)+i*(vga?14:11),j*12-12,3),3,-5)
   }
   if(type==='Dvi')path(rect(49,0,20,3),0)
   break
  }
  case 'Lan':
   slot(94,77,5)
   path([[-35,-15],[-19,-15],[-19,-25],[-10,-25],[-10,-31],[10,-31],[10,-25],[19,-25],[19,-15],[35,-15],[35,26],[-35,26]],0,-2)
   for(const x of [-31,31])path(rect(x,-26,13,6),3)
   pins(8,-24,8,7,17)
   break
  case 'Audio':case 'Mic':case 'Ps2':
   rim(arc(0,0,40),15)
   path(arc(0,0,35),type==='Mic'?3:1)
   if(type==='Ps2'){
    for(const s of [-1,1])for(const [x,y] of [[11,-13],[19,1],[9,15]])path(arc(x*s,y,3),3,-4)
    path(rect(0,1,5,15),1,-5)
   }else{
    path(arc(0,0,24),0,-3)
    path(arc(0,0,19),1,-10)
    path(arc(0,0,19,-1.3,-.4),3,-8,false)
   }
   break
  case 'Card':
   slot(180,26,3)
   path([[-58,1],[-58,42],[41,42],[58,26],[58,1]],1,11,false)
   pins(9,-43,2,10,13,12)
   break
  case 'Wifi':
   for(const r of [30,51,72])for(const t of [0,4])path(arc(0,34,r+t,-2.36,-.78),t?1:0,0,false)
   path(arc(0,34,8),3)
   break
  case 'Bt':
   for(const z of [-4,0])path([[-21,-20],[0,0],[22,20],[0,39],[0,-39],[22,-20],[0,0],[-21,20]],z?1:0,z,false)
   path(arc(0,0,45),2,-9)
   break
  case 'Sata':
   slot(122,42,3)
   path([[-48,-6],[43,-6],[43,2],[-38,2],[-38,13],[-48,13]],1,-5)
   pins(7,-32,-6,11,8)
   break
  case 'M2':
   rim(rect(0,0,146,34,3))
   path(rect(0,0,130,11),0,-3)
   path(rect(-42,0,8,11),1)
   pins(4,-61,-6,4,11);pins(25,-35,-6,4,11)
   for(const x of [-80,80])path(arc(x,0,5),1)
   break
  case 'Pcie':case 'Dimm':
   slot(215,20,2)
   for(const x of type==='Dimm'?[-113,113]:[113])path(rect(x,0,10,28),0)
   for(let x=-97;x<100;x+=3)if(Math.abs(x-(type==='Dimm'?8:-59))>5)pins(1,x,-5,0,10)
   break
  case 'Power':
   rim(rect(0,0,176,35,3))
   for(let i=0;i<12;i++)for(const y of [-7,7])path(rect(i*14-77,y,12,12,i%2?2:0),1)
   path(rect(0,-21,29,6),0)
   break
  case 'Fan':case 'Front':{
   const fan=type==='Fan'
   rim(rect(0,0,117,fan?32:55,3))
   for(const y of fan?[0]:[-13,13])for(let i=0;i<(fan?4:5);i++){
    if(i===4&&y===13)continue
    const x=(i-(fan?1.5:2))*23
    line([x,y],[x,y],3,0,26);path(rect(x,y,5,5),3,26)
   }
   break
  }
 }
 return points
}

function drawing(canvas){
 const ctx=canvas.getContext('2d',{alpha:true})
 if(!ctx)return {show(){},dispose(){}}
 const reduced=matchMedia('(prefers-reduced-motion: reduce)')
 const count=navigator.hardwareConcurrency<=4?1080:1550
 const palette=['#eaf6ff','#7ac8ff','#3389df','#ffbc66']
 const from=new Float32Array(count*3),pos=from.slice(),to=from.slice()
 const fired=new Uint8Array(count),indices=palette.map(()=>[])
 const drift=Float32Array.from({length:count},()=>Math.random()-.5)
 let start=-1,previous='',timer=0,frame=0
 function stop(){
  clearTimeout(timer);cancelAnimationFrame(frame);frame=timer=0
 }
 function paint(now){
  frame=0
  if(!previous||document.hidden)return
  const w=canvas.width,h=canvas.height,still=reduced.matches
  const t=still?1:Math.min(1,Math.max(0,(now-start)/650)),u=1-(1-t)**3
  const motion=still?0:now/1000
  const yaw=.38+.1*Math.sin(motion*.84),pitch=.26+.045*Math.cos(motion*.91)
  const cy=Math.cos(yaw),sy=Math.sin(yaw),cp=Math.cos(pitch),sp=Math.sin(pitch)
  const scale=Math.min(w,h*2),size=Math.max(1.05,Math.min(2.1,scale/170))
  const wave=Math.sin(motion*1.7),burst=(1-u)*u
  ctx.clearRect(0,0,w,h)
  ctx.setTransform(1,-.078,.078,1,w*.5,h*.51)
  for(let col=0;col<4;col++){
   ctx.fillStyle=palette[col]
   for(const i of indices[col]){
    const j=i*3,scatter=drift[i]*burst
    const x=pos[j]=from[j]+(to[j]-from[j])*u+scatter
    const y=pos[j+1]=from[j+1]+(to[j+1]-from[j+1])*u+drift[(i+57)%count]*burst*.8
    const z=pos[j+2]=from[j+2]+(to[j+2]-from[j+2])*u
    const px=x*cy-z*sy,py=y*cp+sp*(z*cy+x*sy)
    const bright=fired[i]&&((i+Math.floor(motion*90))%311<35)
    ctx.globalAlpha=bright?1:Math.min(1,.75+drift[i]*.47+wave*drift[(i+1)%count]*.24)
    const r=bright?size*1.45:size
    ctx.fillRect(px*scale,py*scale,r,r)
   }
  }
  ctx.resetTransform()
  // Keep the idle preview cheap on older integrated GPUs. No background loop
  // while the window is hidden or the OS requests reduced motion.
  if(!still){
   const elapsed=performance.now()-now
   const gap=t<1?42:Math.max(83,Math.min(330,elapsed*10))
   timer=setTimeout(()=>{timer=0;frame=requestAnimationFrame(paint)},Math.max(12,gap-elapsed))
  }
 }
 function refresh(){stop();paint(performance.now())}
 function resize(){
  const ratio=Math.min(1.4,devicePixelRatio||1)
  canvas.width=Math.max(1,Math.min(720,Math.round(canvas.clientWidth*ratio)))
  canvas.height=Math.max(1,Math.min(380,Math.round(canvas.clientHeight*ratio)))
  refresh()
 }
 function show(type){
  if(previous===type)return
  const cloud=socketModel(type)
  let extent=0
  for(const [x,y,z] of cloud)extent=Math.max(extent,Math.abs(x)*2.12+Math.abs(z),Math.abs(y)*4.27+Math.abs(z)*1.6+Math.abs(x)*.68)
  from.set(pos)
  indices.forEach(group=>group.length=0)
  for(let i=0;i<count;i++){
   const j=i*3
   const [x,y,z,col]=cloud[Math.floor(i*cloud.length/count)]
   const dust=i%23===0
   to[j]=dust?drift[i]*1.3:x/extent
   to[j+1]=dust?drift[(i+15)%count]*.5:y/extent
   to[j+2]=dust?0:z/extent
   if(!previous){
    from[j]=drift[i]*1.5
    from[j+1]=drift[(i+38)%count]*.7
   }
   indices[dust?2:col].push(i)
   fired[i]=i%4===0
  }
  previous=type;start=performance.now()
  refresh()
 }
 const observer=new ResizeObserver(resize)
 observer.observe(canvas)
 document.addEventListener('visibilitychange',refresh)
 reduced.addEventListener('change',refresh)
 resize()
 return {show,dispose(){
  stop();observer.disconnect()
  document.removeEventListener('visibilitychange',refresh)
  reduced.removeEventListener('change',refresh)
 }}
}

let active
function open({probe,initial,full=false}={}){
 if(active)return active
 const dlg=document.createElement('dialog')
 dlg.id='boardPorts'
 dlg.setAttribute('aria-labelledby','bp-title')
 const results=new Map(),numbers=new Map(),last=new Map()
 const available=type=>{
  if(!numbers.has(type))numbers.set(type,new Set([1]))
  return numbers.get(type)
 }
 for(const [id,value] of Object.entries(initial?.ports||{})){
  const pair=parse(id)
  if(!pair||!Number.isInteger(value)||value<1||value>6||results.size>=64)continue
  if(value===3&&!types[pair[0]][1])continue
  available(pair[0]).add(pair[1])
  results.set(id,value)
 }
 let [type,number]=parse(results.keys().next().value)||['UsbA',1]
 let format=[1,2].includes(initial?.format)?initial.format:0
 let baseline=null,phase='idle',busy=false,finished=false,epoch=0,mode='',returnFocus
 let channels=null,started=false,timeout=0
 const key=()=>type+number
 const byId=id=>dlg.querySelector('#bp-'+id)
 const pressed=v=>`aria-pressed="${v?'true':'false'}"`
 const marked=id=>results.get(id)||0
 const records=()=>Array.from(results.keys())
 const icon=(value,n=16)=>svg(icons[value],n)
 const checkCode='M4 12l5 5L20 6'
 const closeCode='M5 5l14 14M19 5 5 19'
 const addCode='M4 12h16M12 4v16'
 const clearCode='M4 10a8 8 0 1 1 1 7 M4 4v6h6'
 const downCode='M6 9l6 6 6-6'
 const nextCode='M9 5l7 7-7 7'
 dlg.innerHTML=`
 <div class="bp-head">
  <h2 id="bp-title">Проверка разъёмов</h2>
  <div class="bp-format" role="group" aria-label="Тип компьютера">
   <button data-bp-format="1">${svg('M2 4h20v12H2z M12 16v4 M7 20h10')}ПК</button>
   <button data-bp-format="2">${svg('M4 5h16v12H4z M4 17l-2 2h20l-2-2')}Ноутбук</button>
  </div>
  <button id="bp-close" aria-label="Закрыть без сохранения" title="Закрыть без сохранения">${svg(closeCode,20)}</button>
 </div>
 <div id="bp-groups" role="group" aria-label="Категории разъёмов">
  ${groups.map(([name,path],i)=>`<button data-bp-group="${i}">${svg(path,18)}${name}<span></span></button>`).join('')}
 </div>
 <div class="bp-body">
  <div class="bp-side">
   <span class="bp-cap">Выберите тип</span>
   <div id="bp-types" role="group" aria-label="Тип разъёма"></div>
  </div>
  <div class="bp-stage">
   <div class="bp-drawing">
    <div><h3 id="bp-name"></h3><span id="bp-index"></span></div>
    <canvas aria-hidden="true"></canvas>
   </div>
   <div class="bp-select">
    <div role="group" aria-label="Номер разъёма" id="bp-ports"></div>
    <button id="bp-add">${svg(addCode,15)} Ещё</button>
   </div>
   <p id="bp-how"></p>
   <div id="bp-probe" aria-busy="false">
    <p id="bp-hint" role="status"></p>
    <div class="bp-buttons"><button id="bp-snap"></button><button id="bp-retry">Сначала</button></div>
   </div>
  </div>
  <div class="bp-answer">
   <div class="bp-row"><b>Ваш результат</b><button id="bp-clear">${svg(clearCode,14)} Сбросить</button></div>
   <div id="bp-choices" role="group" aria-label="Результат проверки">
    ${[4,3,6,2,1,5].map(s=>`<button data-bp-status="${s}" aria-pressed="false">
     ${icon(s,18)}<span>${titles[s]}</span>${svg(checkCode,16)}</button>`).join('')}
   </div>
   <p id="bp-note"></p>
  </div>
 </div>
 <div class="bp-footer">
  <div class="bp-summary">
   <button id="bp-overview"><span id="bp-count"></span>${svg(downCode,14)}</button>
   <span id="bp-score"></span>
  </div>
  ${full?'<button id="bp-skip">Пропустить</button>':''}
  <button id="bp-done">${full?'Продолжить':'Готово'}${svg(nextCode,16)}</button>
 </div>
 <div class="bp-overlay" id="bp-overlay" hidden>
  <section role="dialog" aria-modal="true" aria-labelledby="bp-question" tabindex="-1">
   <h3 id="bp-question"></h3>
   <div id="bp-content"></div>
   <div class="bp-buttons">
    <button id="bp-back">Назад</button>
    <button id="bp-confirm"></button>
   </div>
  </section>
 </div>
 <div class="bp-announce" role="status" id="bp-live"></div>`
 document.body.appendChild(dlg)
 dlg.showModal()
 const art=drawing(dlg.querySelector('canvas'))
 function paintMenu(){
  const ids=records().map(parse)
  const group=category(type)
  for(const button of byId('groups').children){
   const n=Number(button.dataset.bpGroup)
   button.setAttribute('aria-pressed',String(group===n))
   const count=ids.filter(([t])=>groups[n][2].includes(t)).length
   button.querySelector('span').textContent=count||''
  }
  const typeList=byId('types')
  if(typeList.dataset.group!==String(group)){
   typeList.dataset.group=group
   typeList.innerHTML=groups[group][2].map(t=>`<button data-bp-type="${t}">${types[t][0]}<span></span>${svg(nextCode,13)}</button>`).join('')
  }
  for(const button of typeList.children){
   const t=button.dataset.bpType
   button.setAttribute('aria-pressed',String(t===type))
   const count=ids.filter(([k])=>k===t).length
   button.querySelector('span').textContent=count||''
  }
  for(const button of dlg.querySelectorAll('[data-bp-format]')){
   button.setAttribute('aria-pressed',String(+button.dataset.bpFormat===(format||1)))
  }
 }
 function paintNumbers(){
  const nums=Array.from(available(type)).sort((a,b)=>a-b)
  const list=byId('ports')
  const focused=list.contains(document.activeElement)
  list.innerHTML=nums.map(n=>{
   const k=type+n,s=marked(k)
   return `<button data-bp-number="${n}" data-s="${s}" ${pressed(n===number)}
      aria-label="${label(k)}, ${state(s)}" title="${label(k)} · ${state(s)}">№${n}${s?icon(s,13):''}</button>`
  }).join('')
  const current=list.querySelector('[aria-pressed=true]')
  if(focused)current.focus({preventScroll:true})
  const a=current.getBoundingClientRect(),b=list.getBoundingClientRect()
  if(a.right>b.right||a.left<b.left)list.scrollLeft+=a.left-b.left
  const add=byId('add')
  add.disabled=nums.length===32||results.size>=64
  add.title=nums.length===32?'Максимум 32 этого типа':results.size>=64?'Максимум 64 отметки':'Добавить ещё один разъём · '+types[type][0]
  add.setAttribute('aria-label',add.title)
 }
 function paintProbe(){
  const channel=types[type][1]
  const supported=channel&&Array.isArray(channels?.[channel])
  const ready=phase==='detected'
  const snap=byId('snap')
  byId('probe').setAttribute('aria-busy',String(busy))
  byId('probe').dataset.phase=phase
  let hint='',action='',retry=false
  if(internal(type)){
   hint=(format===2?'Не разбирайте ноутбук. ':'')+'Подключения меняет только специалист при отключённом питании. Отметьте прежний результат или пропустите.'
  }else if(type==='Ps2'){
   hint='Не подключайте и не отключайте PS/2 при работающем компьютере.'
  }else if(!channel){
   hint='Проверьте работу вручную и выберите результат.'
  }else if(!started){
   hint='Уточняем, какие подключения видит Windows…'
  }else if(!supported||phase==='failed'){
   hint='Сравнение в Windows недоступно. Проверьте вручную или повторите попытку.'
   if(typeof probe==='function')action='Повторить'
  }else if(busy){
   hint='Получаем список устройств от Windows…'
  }else if(ready){
   hint='Windows увидела новое подключение. Номер гнезда и исправность определяете вы.'
   retry=true
  }else if(baseline){
   hint=phase==='same'?'Новых подключений пока не видно. Проверьте работу вручную или сравните ещё раз.':'Теперь подключите устройство. Подождите несколько секунд и сравните.'
   action=phase==='same'?'Сравнить ещё раз':'Сравнить после подключения'
   retry=true
  }else{
   hint='Пока проверочное устройство отключено, нажмите «До подключения».'
   action='До подключения'
  }
  byId('hint').textContent=hint
  snap.hidden=!action
  snap.disabled=busy
  snap.textContent=action
  byId('retry').hidden=!retry
  const detection=dlg.querySelector('[data-bp-status="3"]')
  detection.hidden=!channel||(!supported&&marked(key())!==3)
  detection.title=ready?'Отметить только обнаружение устройства':'Сначала сравните подключения до и после'
  detection.disabled=!ready||(!marked(key())&&results.size>=64)
 }
 function paint(){
  paintMenu();paintNumbers()
  const [name,channel,how]=types[type],id=key()
  byId('name').textContent=name
  byId('index').textContent='№'+number
  art.show(type)
  byId('how').textContent=how+(channel==='display'&&format!==2?' Для выхода на плате нужна поддержка встроенной графики.':'')
  const atLimit=results.size>=64&&!marked(id)
  for(const button of byId('choices').children){
   const s=+button.dataset.bpStatus
   button.setAttribute('aria-pressed',String(s===marked(id)))
   button.disabled=atLimit
  }
  byId('clear').disabled=!marked(id)&&available(type).size===1
  byId('clear').title=marked(id)?'Снять отметку':'Убрать пустой номер'
  byId('note').textContent=atLimit?'Уже 64 отметки. Сбросьте одну из них, чтобы добавить другую.':
    'Для каждого гнезда выберите свой номер. Нажмите «+ Ещё», чтобы добавить следующее.'
  const bad=[...results.values()].filter(s=>s===5).length
  byId('count').textContent='Отметок '+results.size+' / 64'+(bad?' · Неисправно '+bad:'')
  byId('overview').disabled=!results.size
  byId('score').textContent=full?'При оценке платы −10 за подтверждённый дефект, всего до −50. Пропуск без штрафа.':'Результаты сохранятся в локальном паспорте без оценки для продажи.'
  byId('done').disabled=results.size===0
  paintProbe()
 }

 function resetSnapshots(){
  epoch++;baseline=null;phase='idle'
 }
 function select(t,n){
  last.set(type,number)
  type=t;number=n||last.get(type)||1
  available(type).add(number)
  resetSnapshots()
  paint()
  byId('live').textContent=label(key())+' · '+state(marked(key()))
 }
 function mark(s){
  if(!marked(key())&&results.size>=64)return
  if(s===3&&phase!=='detected')return
  results.set(key(),s)
  paint()
  byId('live').textContent=label(key())+' · '+state(s)
 }
 function clear(){
  const numbersHere=available(type)
  if(results.delete(key())||numbersHere.size===1){
   resetSnapshots();paint()
   byId('live').textContent='Отметка снята'
  }else{
   numbersHere.delete(number)
   select(type,numbersHere.values().next().value)
  }
 }
 // Discard a pending baseline or comparison after a navigation. A device
 // already present at the first snapshot is never evidence of a new connection.
 async function snapshot(initializing=false){
  if(busy||finished)return
  const serial=epoch,channel=types[type][1]
  busy=true
  paintProbe()
  let snapshot
  try{
   if(typeof probe==='function'){
    snapshot=await Promise.race([
     probe(),
     new Promise(resolve=>{timeout=setTimeout(()=>resolve(null),10000)})
    ])
   }
  }catch{snapshot=null}
  clearTimeout(timeout)
  if(finished)return
  busy=false;started=true
  if(!format)format=[1,2].includes(snapshot?.format)?snapshot.format:1
  if(initializing||serial!==epoch){
   if(initializing&&snapshot?.channels)channels=snapshot.channels
   paint()
   return
  }
  channels=snapshot?.channels||null
  const data=channels?.[channel]
  if(!Array.isArray(data)||data.some(id=>typeof id!=='string'||!id)){
   baseline=null;phase='failed'
  }else if(!baseline){
   baseline=new Set(data)
   phase='before'
  }else phase=data.some(id=>!baseline.has(id))?'detected':'same'
  paintProbe()
 }
 function dismiss(){
  mode=''
  byId('overlay').hidden=true
  for(const child of dlg.children)child.inert=false
  if(returnFocus?.isConnected)returnFocus.focus({preventScroll:true})
 }
 function overlay(which){
  returnFocus=document.activeElement
  mode=which
  const panel=byId('overlay'),content=byId('content'),confirm=byId('confirm')
  for(const child of dlg.children)child.inert=child!==panel
  confirm.hidden=which==='review'
  confirm.disabled=false
  panel.dataset.mode=which
  if(which==='review'){
   byId('question').textContent='Ваши отметки'
   content.innerHTML=records().map(id=>`<button data-bp-goto="${id}" data-s="${marked(id)}">${icon(marked(id))}
    <b>${label(id)}</b><span>${state(marked(id))}</span>${svg(nextCode,13)}</button>`).join('')
  }else if(which==='skip'){
   byId('question').textContent='Пропустить проверку разъёмов?'
   content.innerHTML='<p>Выбранные отметки не попадут в отчёт. Остальные проверки продолжатся.</p>'
   confirm.textContent='Да, пропустить'
  }else{
   byId('question').textContent=label(key())+' · Неисправность'
   content.innerHTML=`<p>Если устройство не появилось в Windows, этого недостаточно. При сомнениях выберите «Результат неясен».</p>
    <label><input id="bp-verified" type="checkbox">
    <span>${internal(type)||type==='Ps2'?'Специалист повторил проверку при безопасном подключении и подтвердил неисправность':'Повторил проверку именно этого разъёма и подтвердил неисправность'} с заведомо исправным устройством или кабелем.</span></label>
    <p>За каждую подтверждённую неисправность снимается 10 баллов, максимум 50.</p>`
   confirm.textContent='Подтвердить неисправность'
   confirm.disabled=true
   byId('verified').onchange=e=>{confirm.disabled=!e.target.checked}
  }
  panel.hidden=false
  content.scrollTop=0
  panel.querySelector('section').focus({preventScroll:true})
 }
 let resolveResult
 active=new Promise(resolve=>{resolveResult=resolve})
 function exit(result){
  if(finished)return
  finished=true
  clearTimeout(timeout)
  art.dispose()
  if(dlg.open)dlg.close()
  dlg.remove()
  active=null
  resolveResult(result)
 }
 function complete(skip=false){
  exit({format:format||1,ports:skip?{}:Object.fromEntries(results)})
 }
 dlg.addEventListener('keydown',e=>{if(e.key==='Escape')e.stopPropagation()})
 dlg.addEventListener('cancel',e=>{
  e.preventDefault()
  if(mode)dismiss()
  else exit(null)
 })
 dlg.addEventListener('close',()=>exit(null))
 dlg.addEventListener('click',e=>{
  const button=e.target.closest('button')
  if(!button||button.disabled||finished)return
  const data=button.dataset
  if(mode){
   if(button.id==='bp-back')dismiss()
   else if(data.bpGoto&&mode==='review'){
    dismiss()
    select(...parse(data.bpGoto))
    byId('ports').querySelector('[aria-pressed=true]').focus()
    for(const id of ['groups','types'])byId(id).querySelector('[aria-pressed=true]').scrollIntoView({block:'nearest',inline:'nearest'})
   }else if(button.id==='bp-confirm'){
    if(mode==='skip')complete(true)
    else if(mode==='fault'&&byId('verified').checked){dismiss();mark(5)}
   }
   return
  }
  if(data.bpFormat){
   format=Number(data.bpFormat)
   resetSnapshots();paint()
  }else if(data.bpGroup){
   const group=groups[Number(data.bpGroup)]
   if(!group[2].includes(type))select(group[2][0])
  }else if(data.bpType)select(data.bpType)
  else if(data.bpNumber)select(type,+data.bpNumber)
  else if(data.bpStatus){
   const status=+data.bpStatus
   if(status===5)overlay('fault')
   else mark(status)
  }else switch(button.id){
   case 'bp-close':exit(null);break
   case 'bp-add':{
    const assigned=available(type)
    let n=1
    while(assigned.has(n))n++
    if(n<=32&&results.size<64)select(type,n)
    break
   }
   case 'bp-clear':clear();break
   case 'bp-snap':snapshot();break
   case 'bp-retry':resetSnapshots();paintProbe();break
   case 'bp-overview':overlay('review');break
   case 'bp-done':if(results.size)complete();break
   case 'bp-skip':if(results.size)overlay('skip');else complete(true);break
  }
 })
 paint()
 snapshot(true)
 return active
}
window.BoardPorts=Object.freeze({open,label,state})
})()
