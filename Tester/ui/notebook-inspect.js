// Local notebook inspection. No input text, snapshots or device IDs leave this dialog.
;(()=>{
'use strict'
const items={
 screen:['Экран','M2 4h20v14H2z M8 21h8',
  'Покажите каждый цвет. Ищите точки другого цвета, полосы и пятна.',
  'Разверните окно на весь экран. Цвет меняется только по вашему нажатию. Для выхода нажмите Esc.'],
 keyboard:['Клавиатура','M2 5h20v14H2z M6 9h.1 M10 9h.1 M14 9h.1 M18 9h.1 M6 12h.1 M10 12h.1 M14 12h.1 M18 12h.1 M8 15h8'],
 touchpad:['Тачпад','M4 3h16v18H4z M4 15h16 M12 15v6',
  'Отложите мышь. Проведите пальцем по тачпаду, затем сделайте левый и правый щелчок внутри поля.'],
 speakers:['Динамики','M3 9h4l5-4v14l-5-4H3z M16 9q4 3 0 6 M19 6q6 6 0 12',
  'Убавьте громкость и выберите встроенные динамики. По очереди послушайте левый и правый каналы.',
  'Отметьте, слышен ли короткий сигнал с нужной стороны и нет ли хрипа.'],
 camera:['Камера','M2 6h13v12H2z M15 10l7-3v10l-7-3',
  'В осмотре тестера есть отдельная кнопка «Камера». Сохраните отметки, затем откройте её и проверьте изображение при хорошем освещении.',
  'Здесь камера выключена. При закрытой шторке кадр может быть чёрным.'],
 mic:['Микрофон','M9 5a3 3 0 0 1 6 0v7a3 3 0 0 1-6 0z M5 11a7 7 0 0 0 14 0 M12 18v4 M9 22h6',
  'В осмотре тестера есть отдельная кнопка «Микрофон». Сохраните отметки и откройте её. Скажите несколько слов и проверьте индикатор сигнала.',
  'Здесь микрофон выключен. Для проверки выберите встроенный микрофон в настройках звука Windows.'],
 wifi:['Wi-Fi','M2 9a15 15 0 0 1 20 0 M5 13a10 10 0 0 1 14 0 M8 17a6 6 0 0 1 8 0 M12 20h.1',
  'Подключитесь к знакомой сети Wi-Fi. Убедитесь, что данные передаются именно по Wi-Fi.',
  'Если сеть недоступна на других устройствах, по этому признаку судить о ноутбуке нельзя.'],
 bluetooth:['Bluetooth','M6 6l12 12-6 4V2l6 4L6 18',
  'Подключите знакомую Bluetooth-мышь или наушники в настройках Windows.',
  'Проверьте движение курсора или воспроизведение звука. Одного появления в списке устройств недостаточно.'],
 hinges:['Петли и корпус','M4 4h16v12H4z M5 16l-3 4h20l-3-4 M9 18h6',
  'Осмотрите корпус и крепления петель. Плавно измените угол крышки в привычном диапазоне без усилия.',
  'Обратите внимание на трещины и люфт. Если крышка заедает, остановитесь.'],
 charger:['Зарядка','M8 3v5 M16 3v5 M5 8h14v2a7 7 0 0 1-14 0z M12 17v4',
  'Осмотрите адаптер, кабель и штекер. Убедитесь, что ноутбук получает питание от исправного совместимого адаптера.',
  'Проверьте значок питания Windows. При полном заряде или ограничении заряда процент может не расти.']
}
const names=Object.keys(items)
const choice={ok:'Исправно',issue:'Есть проблема',unknown:'Не проверял'}
const flags={ok:'M4 12l5 5L20 6',issue:'M12 3 2 20h20z M12 9v4 M12 16v.2',unknown:'M5 12h14'}
const svg=(d,n=17)=>`<svg aria-hidden="true" width="${n}" height="${n}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round"><path d="${d}"/></svg>`
const arrow='M9 5l7 7-7 7',back='M15 5l-7 7 7 7',cross='M5 5l14 14M19 5 5 19'
const shades=[['Белый','#fff'],['Чёрный','#000'],['Красный','#f00'],['Зелёный','#0f0'],['Синий','#00f']]
const limits={colors:5,keys:160,clicks:2,movement:1,audio:2}

// Project a small fixed 3D cloud. Only the active component glows gold.
// There is no render loop when the drawing is hidden or motion is disabled.
function model(canvas){
 const c=canvas.getContext('2d')
 if(!c)return {select(){},dispose(){}}
 const motion=matchMedia('(prefers-reduced-motion: reduce)')
 let seed=812,part='',timer=0,frame=0,dead=false
 const random=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
 const points=[],links=[]
 function dot(x,y,z,tone=0,forPart=''){
  const d=random()<.04?3:.68
  points.push([x+(random()-.5)*d,y+(random()-.5)*d,z,tone,forPart,random()])
 }
 function line(a,b,tone=0,p='',density=1.5){
  const n=Math.hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2])*density
  for(let i=0;i<n;i++){
   const k=i/n
   dot(a[0]+(b[0]-a[0])*k,a[1]+(b[1]-a[1])*k,a[2]+(b[2]-a[2])*k,tone,p)
  }
 }
 function loop(list,tone,p,d){
  list.forEach((v,i)=>line(v,list[(i+1)%list.length],tone,p,d))
 }
 function lid(x,y){return [x,y,-44+.18*y]}
 function panel(w,h,color,p){loop([lid(-w,-h),lid(w,-h),lid(w,h),lid(-w,h)],color,p)}
 function deck(x,z,w,h,y,tone,p,d){
  loop([[x-w,z-h],[x+w,z-h],[x+w,z+h],[x-w,z+h]].map(([u,v])=>[u,y,v]),tone,p,d)
 }
 function ring(part,x,y,r){
  for(let n=0;n<36;n++){
   const a=n*Math.PI/18
   dot(...lid(x+r*Math.cos(a),y+r*Math.sin(a)),1,part)
  }
 }
 panel(88,54,0);panel(86,52,1);panel(81,46,2,'screen')
 for(let i=0;i<320;i++)dot(...lid(random()*156-78,random()*86-43),2)
 ring('camera',0,-49,1.9)
 for(const x of [-14,14])ring('mic',x,-49,.8)
 for(const x of [-64,64])line(lid(x-12,54),lid(x+12,54),0,'hinges',3)
 deck(0,20,89,59,55,0)
 deck(0,20,88,58,60,1,'hinges',.85)
 deck(0,53,24,16,55,0,'touchpad')
 for(let r=0;r<5;r++)for(let col=0;col<14;col++){
  const x=col*10.25-66.5,z=r*11-24
  if(r===4&&col>=4&&col<=9){
   if(col===4)deck(0,z,29,4,54,0,'keyboard',.45)
  }else deck(x,z,4,4,54,1,'keyboard',.38)
 }
 for(const x of [-80,80])for(let row=0;row<20;row++)line([x-3,55,row*2.7-27],[x+3,55,row*2.7-27],1,'speakers',.83)
 line([-88,57,-30],[-88,57,-19],0,'charger',5)
 for(let i=0;i<180;i++)dot(random()*248-124,random()*183-96,random()*95,2)
 // Symbols are attached to the lid, so the perspective stays consistent.
 function symbol(name,strokes){
  const cloud=points.length
  for(const path of strokes)for(let n=1;n<path.length;n++)line(lid(...path[n-1]),lid(...path[n]),3,name,2)
  links.push([name,points.splice(cloud)])
 }
 symbol('bluetooth',[[[-15,-14],[15,14],[0,26],[0,-26],[15,-14],[-15,14]]])
 symbol('wifi',[10,20,30].map(r=>Array.from({length:20},(_,i)=>{
  const a=-.8+1.6*i/19
  return [r*Math.sin(a),17-r*Math.cos(a)]
 })))
 symbol('charger',[[[2,-23],[-12,3],[1,3],[-1,23],[13,-4],[0,-4],[2,-23]]])
 symbol('camera',[[[-19,-12],[10,-12],[10,12],[-19,12],[-19,-12]],[[10,-4],[22,-11],[22,11],[10,4]]])
 symbol('mic',[[[-5,-12],[-5,1],[0,5],[5,1],[5,-12],[0,-16],[-5,-12]],[[-11,0],[-10,7],[0,12],[10,7],[11,0]],[[0,12],[0,20]]])
 symbol('speakers',[[[-17,-5],[-10,-5],[0,-14],[0,14],[-10,5],[-17,5],[-17,-5]],[[7,-6],[10,0],[7,6]],[[13,-11],[17,0],[13,11]]])
 const palette=['#ecf6ff','#83c9ff','#4389d7','#ffc471']
 function draw(now){
  frame=0
  if(!part||dead||document.hidden||!canvas.clientWidth)return
  const w=canvas.width,h=canvas.height,s=Math.min(w/242,h/181)
  const t=motion.matches?0:now/1000
  const a=-.32+.09*Math.sin(t*.83),b=.33+.036*Math.cos(t*.7)
  const sy=Math.sin(a),cy=Math.cos(a),sp=Math.sin(b),cp=Math.cos(b)
  c.clearRect(0,0,w,h)
  c.setTransform(s,-s*.048,s*.048,s,w*.49,h*.46)
  function plot([x,y,z,tone,k,spark]){
   const u=x*cy+z*sy,v=y*cp+sp*(z*cy-x*sy)
   const lit=k===part
   const size=(lit?1.27:.66)+spark*.48
   c.fillStyle=palette[lit?3:tone]
   c.globalAlpha=lit?.9:tone===2?spark*.7:.42+.53*spark
   c.fillRect(u,v,size,size)
  }
  for(const p of points)plot(p)
  for(const [name,pts] of links)if(name===part)for(const p of pts)plot(p)
  c.resetTransform()
  if(!motion.matches)timer=setTimeout(()=>{timer=0;frame=requestAnimationFrame(draw)},Math.max(86,(performance.now()-now)*10))
 }
 function refresh(){
  clearTimeout(timer);cancelAnimationFrame(frame)
  if(dead)return
  const ratio=Math.min(1.35,devicePixelRatio||1)
  canvas.width=Math.max(1,Math.min(700,Math.round(canvas.clientWidth*ratio)))
  canvas.height=Math.max(1,Math.min(520,Math.round(canvas.clientHeight*ratio)))
  draw(performance.now())
 }
 const resize=new ResizeObserver(refresh)
 resize.observe(canvas)
 document.addEventListener('visibilitychange',refresh)
 motion.addEventListener('change',refresh)
 return {
  select(name){part=name;refresh()},
  dispose(){
   dead=true;resize.disconnect()
   document.removeEventListener('visibilitychange',refresh)
   motion.removeEventListener('change',refresh)
   clearTimeout(timer);cancelAnimationFrame(frame)
  }
 }
}

const letter=(codes,glyphs)=>[...codes].map((k,i)=>['Key'+k,glyphs[i]])
const keys=[
 Array.from({length:12},(_,i)=>['F'+(i+1),'F'+(i+1)]).concat([['Delete','Del']]),
 [['Backquote','Ё'],...[...'1234567890'].map(n=>['Digit'+n,n]),['Minus','−'],['Equal','='],['Backspace','←',1.8]],
 [['Tab','Tab',1.5],...letter('QWERTYUIOP','ЙЦУКЕНГШЩЗ'),['BracketLeft','Х'],['BracketRight','Ъ'],['Backslash','\\']],
 [['CapsLock','Caps',1.8],...letter('ASDFGHJKL','ФЫВАПРОЛД'),['Semicolon','Ж'],['Quote','Э'],['Enter','Enter',2]],
 [['ShiftLeft','Shift',2],...letter('ZXCVBNM','ЯЧСМИТЬ'),['Comma','Б'],['Period','Ю'],['Slash','.'],['ShiftRight','Shift',1.7],['ArrowUp','↑']],
 [['ControlLeft','Ctrl',1.4],['AltLeft','Alt',1.4],['Space','Пробел',6.5],['AltRight','Alt',1.4],['ControlRight','Ctrl',1.4],['ArrowLeft','←'],['ArrowDown','↓'],['ArrowRight','→']]
]
// Physical key codes only; no text fields, key order or clipboard access.
const recognized=new Set([...keys.flat().map(k=>k[0]),'NumLock','Home','End','PageUp','PageDown','Insert',
 'IntlBackslash','IntlRo','IntlYen','NumpadAdd','NumpadSubtract','NumpadMultiply','NumpadDivide','NumpadDecimal',
 'NumpadComma','NumpadEnter','NumpadEqual','Pause','ScrollLock','PrintScreen',...Array.from({length:10},(_,i)=>'Numpad'+i)])

let active
function open({manual,initial,part,full=false}={}){
 if(active)return active
 // Keep old aggregate counts as a floor. Without the old identities we
 // cannot tell which items this visit duplicates, so never add the totals.
 const answers={},prior={},tests={}
 for(const k of [...names,'ports']){
  const value=manual?.[k]??initial?.manual?.[k]
  answers[k]=typeof value==='string'&&Object.hasOwn(choice,value)?value:'unknown'
 }
 for(const [k,max] of Object.entries(limits)){
  const value=(initial?.tests??initial)?.[k]
  tests[k]=prior[k]=Number.isInteger(value)&&value>=0&&value<=max?value:0
 }
 const dlg=document.createElement('dialog')
 dlg.id='notebookInspect'
 dlg.setAttribute('aria-labelledby','ni-title')
 dlg.innerHTML=`
 <div class="ni-head">
  <h2 id="ni-title">Осмотр ноутбука</h2>
  <div id="ni-progress" aria-hidden="true">${names.map(()=>'<i></i>').join('')}</div>
  <span id="ni-count"></span>
  <button id="ni-close" title="Закрыть без сохранения" aria-label="Закрыть без сохранения">${svg(cross,20)}</button>
 </div>
 <div class="ni-body">
  <div id="ni-menu" role="group" aria-label="Что проверить">
   ${names.map(k=>`<button data-ni-part="${k}">${svg(items[k][1])}<span>${items[k][0]}</span><i></i></button>`).join('')}
  </div>
  <div class="ni-content">
   <div class="ni-row"><h3 id="ni-name"></h3><span id="ni-counter" role="status"></span>
    <button id="ni-reset" aria-label="Сбросить счётчик и отметку этой проверки" title="Сбросить счётчик и отметку этой проверки">${svg('M4 10a8 8 0 1 1 1 7 M4 4v6h6',16)} Сбросить</button>
   </div>
   <div id="ni-work">
    <div id="ni-demo">
     <canvas aria-hidden="true"></canvas>
     <div class="ni-copy">
      <b id="ni-tag"></b>
      <p id="ni-instruction"></p>
      <p id="ni-hint"></p>
      <div id="ni-screen">
       <div id="ni-palette" role="group" aria-label="Выберите заливку">
        ${shades.map(([name,color],i)=>`<button aria-label="${name}" title="${name}" data-ni-color="${i}" style="--ni-fill:${color}">${svg(flags.ok,14)}</button>`).join('')}
       </div>
       <button id="ni-colors">${svg('M8 3H3v5 M16 3h5v5 M3 16v5h5 M21 16v5h-5')} Показать заливки</button>
      </div>
      <div id="ni-sound">
       <div class="ni-audio">${['Левый','Правый'].map((name,i)=>`<button data-ni-channel="${i}">${svg('M6 4l13 8-13 8z',14)} ${name}</button>`).join('')}</div>
       <p id="ni-audio-note" role="status"></p>
      </div>
     </div>
    </div>
    <div id="ni-keys" hidden>
     <p>Нажмите на поле клавиатуры, затем нажимайте клавиши по одной. Текст не записывается. Не вводите пароли.</p>
     <div id="ni-keyboard" role="group" aria-label="Проверка физических клавиш. Tab или Escape для выхода из поля" tabindex="0">
      ${keys.map(row=>`<div>${row.map(([code,label,w=1])=>`<span aria-hidden="true" data-ni-code="${code}" style="flex:${w}">${label}</span>`).join('')}</div>`).join('')}
     </div>
     <p class="ni-help">Схема условная. Fn и некоторые системные клавиши могут быть недоступны. Tab и Esc выводят из поля.</p>
    </div>
    <div id="ni-touch" hidden>
     <p>${items.touchpad[2]}</p>
     <div id="ni-pad">
      <div class="ni-pad-label">${svg(items.touchpad[1],28)}<b>Область тачпада</b></div>
      <span id="ni-dot" hidden></span>
     </div>
     <div id="ni-events" role="status"><span>Движение</span><span>Левый щелчок</span><span>Правый щелчок</span></div>
     <p class="ni-help">Программа видит действия курсора. Отличить тачпад от подключённой мыши по ним нельзя.</p>
    </div>
   </div>
   <div class="ni-feedback">
    <b>Ваша оценка</b>
    <div id="ni-values" role="group" aria-label="Ваша оценка">
     ${Object.entries(choice).map(([v,title])=>`<button data-ni-value="${v}">${svg(flags[v])}${title}</button>`).join('')}
    </div>
   </div>
  </div>
 </div>
 <div class="ni-footer">
  <p>${full?'Перед нагрузкой подтвердите исправность зарядки. ':''}Разъёмы проверяются отдельно.</p>
  <button id="ni-prev">${svg(back,15)} Назад</button>
  <button id="ni-next">Далее ${svg(arrow,15)}</button>
  <button id="ni-save">Сохранить осмотр</button>
 </div>`
 document.body.appendChild(dlg)
 dlg.showModal()
 const get=id=>dlg.querySelector('#ni-'+id)
 const art=model(dlg.querySelector('canvas'))
 const viewed=new Set(),buttons=new Set(),played=new Set()
 // Predeclare a fixed layout. Flipping bits does not retain the order of key presses.
 const seen=new Map(Array.from(recognized,code=>[code,false]))
 const keycaps=new Map([...get('keyboard').querySelectorAll('[data-ni-code]')].map(e=>[e.dataset.niCode,e]))
 const surface=get('pad'),dot=get('dot')
 let current=names.includes(part)?part:names[0],layer=null,live=null,origin=null,down=null,closed=false
 function stats(){
  const currentCounts={colors:viewed.size,keys:[...seen.values()].filter(Boolean).length,clicks:buttons.size,audio:played.size}
  for(const [k,v] of Object.entries(currentCounts))tests[k]=Math.max(prior[k],v)
  const data={
   screen:['Показано цветов',tests.colors,5],
   keyboard:['Разных клавиш',tests.keys],
   speakers:['Сигналов',tests.audio,2],
   touchpad:['Действий',tests.movement+tests.clicks,3]
  }[current]
  get('counter').hidden=!data
  get('reset').hidden=!data
  if(data){
   get('counter').textContent=data[0]+' '+data[1]+(data[2]?' из '+data[2]:'')
   get('reset').disabled=!data[1]||!!live
  }
  for(const [i,b] of [...get('palette').children].entries()){
   b.dataset.viewed=String(viewed.has(i))
   b.setAttribute('aria-label',shades[i][0]+(viewed.has(i)?', показан':''))
  }
  for(const b of dlg.querySelectorAll('[data-ni-channel]')){
   b.dataset.played=String(played.has(+b.dataset.niChannel))
   b.disabled=!!live
  }
  for(const [i,s] of [...get('events').children].entries()){
   s.dataset.hit=String(i===0?!!tests.movement:buttons.has(i===1?0:2))
  }
 }
 function paintAnswers(){
  const i=names.indexOf(current)
  get('prev').disabled=i===0
  get('next').disabled=i===names.length-1
  const answer=answers[current]
  for(const b of get('values').children)b.setAttribute('aria-pressed',String(b.dataset.niValue===answer))
  for(const [index,b] of [...get('menu').children].entries()){
   const k=b.dataset.niPart,v=answers[k]
   b.setAttribute('aria-pressed',String(k===current))
   b.setAttribute('aria-label',items[k][0]+', '+choice[v])
   b.dataset.mark=v
   b.lastElementChild.innerHTML=v==='unknown'?'':svg(flags[v],14)
   get('progress').children[index].dataset.mark=v
  }
  get('count').textContent='Отмечено '+names.filter(k=>answers[k]!=='unknown').length+' из '+names.length
 }
 function clearPad(){
  origin=down=null
  dot.hidden=true
 }
 function select(k){
  if(!names.includes(k))return
  if(live)live.stop()
  clearPad()
  current=k
  const [name,,instruction,hint]=items[current]
  const demo=current!=='keyboard'&&current!=='touchpad'
  get('name').textContent=name
  get('keys').hidden=current!=='keyboard'
  get('touch').hidden=current!=='touchpad'
  get('demo').hidden=!demo
  get('screen').hidden=current!=='screen'
  get('sound').hidden=current!=='speakers'
  get('audio-note').textContent=''
  get('instruction').textContent=instruction||''
  get('hint').textContent=hint||''
  get('tag').textContent=current==='screen'?'Проверка пикселей':current==='speakers'?'Стереозвук':'Проверьте вручную'
  get('work').scrollTop=0
  paintAnswers()
  stats()
  art.select(demo?current:'')
  get('menu').querySelector('[aria-pressed=true]').scrollIntoView({block:'nearest',inline:'nearest'})
 }
 function reset(){
  if(current==='screen'){viewed.clear();prior.colors=0}
  if(current==='speakers'){played.clear();prior.audio=0;get('audio-note').textContent=''}
  if(current==='touchpad'){clearPad();buttons.clear();prior.clicks=tests.movement=0}
  if(current==='keyboard'){
   for(const code of recognized)seen.set(code,false)
   prior.keys=0
   for(const cap of keycaps.values())cap.removeAttribute('data-hit')
  }
  answers[current]='unknown'
  stats();paintAnswers()
 }
 // Collect only distinct physical locations while the user has focused the pad.
 const keyboard=get('keyboard')
 keyboard.addEventListener('keydown',e=>{
  if(e.target!==keyboard||current!=='keyboard'||e.repeat||e.isComposing)return
  if(e.code==='Escape'){
   e.preventDefault();e.stopPropagation()
   get('values').querySelector('[aria-pressed=true]').focus()
   return
  }
  if(e.code==='Tab'||!recognized.has(e.code)||e.metaKey)return
  if((e.altKey||e.ctrlKey)&&!['ControlLeft','ControlRight','AltLeft','AltRight'].includes(e.code))return
  if(['Space','Enter','NumpadEnter','PageUp','PageDown','Home','End'].includes(e.code)||e.code.startsWith('Arrow'))e.preventDefault()
  if(seen.get(e.code))return
  seen.set(e.code,true)
  const cap=keycaps.get(e.code)
  if(cap)cap.dataset.hit='true'
  stats()
 })
 surface.addEventListener('pointermove',e=>{
  if(current!=='touchpad'||!e.isPrimary||e.pointerType!=='mouse')return
  const rect=surface.getBoundingClientRect()
  dot.hidden=false
  dot.style.transform='translate('+(e.clientX-rect.x)+'px,'+(e.clientY-rect.y)+'px)'
  if(!origin)origin=[e.clientX,e.clientY]
  if(!tests.movement&&Math.hypot(e.clientX-origin[0],e.clientY-origin[1])>=10){
   tests.movement=1
   stats()
  }
 })
 surface.addEventListener('pointerleave',clearPad)
 surface.addEventListener('pointercancel',clearPad)
 surface.addEventListener('contextmenu',e=>e.preventDefault())
 surface.addEventListener('pointerdown',e=>{
  if(e.pointerType==='mouse'&&e.isPrimary&&[0,2].includes(e.button))down=e.button
 })
 surface.addEventListener('pointerup',e=>{
  if(current==='touchpad'&&e.isPrimary&&e.pointerType==='mouse'&&e.button===down){
   buttons.add(e.button)
   stats()
  }
  down=null
 })

 // Switch solid colours only on explicit commands. Record a colour only after
 // a paint opportunity, and keep the exit control visible over every fill.
 function fills(start){
  if(layer)return
  const screen=document.createElement('dialog')
  screen.id='notebookColors'
  screen.setAttribute('aria-label','Проверка экрана')
  screen.innerHTML=`<div>
   <button id="ni-rewind" aria-label="Предыдущий цвет">${svg(back,17)}</button>
   <span role="status"></span>
   <button id="ni-forward" aria-label="Следующий цвет">${svg(arrow,17)}</button>
   <button id="ni-move" title="Переместить панель" aria-label="Переместить панель">${svg('M12 3v18 M7 8l5-5 5 5 M7 16l5 5 5-5',17)}</button>
   <button id="ni-stop">Выйти ${svg(cross,16)}</button>
  </div>`
  document.body.appendChild(screen)
  let index=start,frame=0
  function render(i){
   index=(i+shades.length)%shades.length
   cancelAnimationFrame(frame)
   screen.style.background=shades[index][1]
   screen.querySelector('span').textContent=shades[index][0]+' · '+(index+1)+'/5'
   frame=requestAnimationFrame(()=>{frame=requestAnimationFrame(()=>{
    if(layer&&screen.open&&!document.hidden){
     viewed.add(index)
     stats()
    }
   })})
  }
  function finish(){
   if(layer!==finish)return
   cancelAnimationFrame(frame)
   layer=null
   if(screen.open)screen.close()
   screen.remove()
   if(!closed)art.select('screen')
  }
  layer=finish
  art.select('')
  screen.addEventListener('keydown',e=>{
   e.stopPropagation()
   if(e.repeat){e.preventDefault();return}
   if(e.key==='ArrowRight'||e.key==='ArrowLeft'){
    e.preventDefault();render(index+(e.key==='ArrowRight'?1:-1))
   }
  })
  screen.addEventListener('cancel',e=>{e.preventDefault();finish()})
  screen.addEventListener('close',finish)
  screen.addEventListener('click',e=>{
   switch(e.target.closest('button')?.id){
    case 'ni-stop':finish();break
    case 'ni-forward':render(index+1);break
    case 'ni-rewind':render(index-1);break
    case 'ni-move':screen.classList.toggle('ni-top');break
   }
  })
  screen.showModal()
  render(index)
 }
 // A single, low-amplitude, softly ramped tone per click. Count channels
 // only after natural completion, never on a failed or interrupted playback.
 async function sound(channel){
  if(live||current!=='speakers')return
  const note=get('audio-note')
  let ctx,osc,timer,ending
  const stop=(complete=false)=>{
   if(ending)return
   ending=true
   clearTimeout(timer)
   if(osc){
    osc.onended=null
    try{osc.stop()}catch{}
   }
   if(ctx)try{ctx.close().catch(()=>{})}catch{}
   live=null
   if(complete){
    played.add(channel)
    note.textContent='Сигнал завершён. Оцените звук самостоятельно.'
   }else note.textContent='Сигнал не завершён. Проверьте устройство вывода.'
   stats()
  }
  live={stop};stats()
  note.textContent=channel?'Правый канал…':'Левый канал…'
  try{
   ctx=new AudioContext({latencyHint:'interactive'})
   if(ctx.destination.maxChannelCount===1)throw new Error('Mono output')
   timer=setTimeout(()=>stop(),5000)
   await ctx.resume()
   if(ending||closed)return
   const oscGain=ctx.createGain(),pan=ctx.createStereoPanner()
   osc=ctx.createOscillator()
   osc.frequency.value=440
   pan.pan.value=channel?1:-1
   const start=ctx.currentTime+.03
   oscGain.gain.setValueAtTime(0,start)
   oscGain.gain.linearRampToValueAtTime(.025,start+.055)
   oscGain.gain.setValueAtTime(.025,start+.44)
   oscGain.gain.linearRampToValueAtTime(0,start+.52)
   osc.connect(oscGain);oscGain.connect(pan);pan.connect(ctx.destination)
   osc.onended=()=>stop(true)
   osc.start(start);osc.stop(start+.55)
  }catch{stop()}
 }
 let complete
 active=new Promise(resolve=>{complete=resolve})
 function hidden(){if(document.hidden)live?.stop()}
 function finish(save){
  if(closed)return
  closed=true
  live?.stop()
  layer?.()
  art.dispose()
  document.removeEventListener('visibilitychange',hidden)
  if(dlg.open)dlg.close()
  dlg.remove()
  active=null
  complete(save?{manual:{...answers},tests:{...tests}}:null)
 }
 document.addEventListener('visibilitychange',hidden)
 dlg.addEventListener('keydown',e=>{if(e.key==='Escape')e.stopPropagation()})
 dlg.addEventListener('cancel',e=>{e.preventDefault();finish(false)})
 dlg.addEventListener('close',()=>finish(false))
 dlg.addEventListener('click',e=>{
  const b=e.target.closest('button')
  if(!b||closed||b.disabled)return
  const {niPart,niValue,niColor,niChannel}=b.dataset
  if(niPart)select(niPart)
  else if(niValue){
   answers[current]=niValue
   paintAnswers()
  }else if(niColor!=null)fills(Number(niColor))
  else if(niChannel!=null)sound(Number(niChannel))
  else switch(b.id){
   case 'ni-close':finish(false);break
   case 'ni-save':finish(true);break
   case 'ni-next':select(names[names.indexOf(current)+1]);break
   case 'ni-prev':select(names[names.indexOf(current)-1]);break
   case 'ni-reset':reset();break
   case 'ni-colors':fills(Math.max(0,shades.findIndex((_,i)=>!viewed.has(i))));break
  }
 })
 select(current)
 return active
}
window.NotebookInspect=Object.freeze({open})
})()
