// Named local templates contain plans only. A start always requires fresh consent and native validation.
window.ProUI=(()=>{
 const key='bb.pro.templates.v1',gpuKey='bb.gpu.device.v1'
 const modes={multiTest:'MULTI TEST',multiGpu:'MULTI-GPU',scenario:'Конструктор',queue:'Очередь'}
 const features={...modes,loops:'Циклы',compare:'Сравнение'}
 const engines={dx:'DirectX 11',dx12:'DirectX 12',gl:'OpenGL',vulkan:'Vulkan',compute:'OpenCL',rt:'DXR 1.1',auto:'Авто',vram:'VRAM'}
 const states={running:'Выполняется',completed:'Завершено',incomplete:'Не завершено',fault:'Ошибка',cancelled:'Остановлено',interrupted:'Прервано',queued:'Ожидание'}
 const idPattern=/^[\w-]{1,64}$/,keyPattern=/^[\da-f]{64}$/i
 const cards=()=>graphicsCards||[],card=key=>cards().find(c=>key&&c.key===key)
 const modern=()=>cards().some(c=>Object.hasOwn(c,'selectable'))
 const usable=c=>!!c&&c.selectable!==false&&keyPattern.test(c.key)
 const finite=Number.isFinite,integer=(n,min,max)=>Number.isInteger(n)&&n>=min&&n<=max
 const value=(n,unit='')=>finite(n)?Number(n.toFixed(2)).toLocaleString('ru-RU')+unit:'Нет данных'
 const stamp=n=>[Math.floor(n/3600),Math.floor(n/60)%60,n%60].map(k=>String(Math.floor(k)).padStart(2,'0')).join(':')
 const e=s=>esc(String(s??'')),noData=s=>e(s||'Нет данных')
 const read=(k,fallback)=>{try{return JSON.parse(localStorage.getItem(k))??fallback}catch{return fallback}}
 const remember=c=>{if(usable(c))try{localStorage.setItem(gpuKey,JSON.stringify(c.key))}catch{}}
 function preferred(){
  if(!modern())return 0
  const saved=read(gpuKey,null)
  if(saved)return cards().findIndex(c=>usable(c)&&c.key===saved)
  return cards().length===1&&usable(cards()[0])?0:-1
 }
 function supported(c,engine){
  if(!c)return false
  switch(engine){
   case 'vram':case 'compute':return c.openCl!==false
   case 'dx':return c.dx11!==false
   case 'gl':return c.openGl!==false
   case 'auto':return c.dx11!==false||!!c.dx12
   case 'dx12':return !!c.dx12
   case 'rt':return !!(c.dx12&&c.ray)
   case 'vulkan':return !!c.vulkan
   default:return false
  }
 }
 const ready=()=>!modern()||usable(chosenCard())
 const label=c=>c?c.name+' · '+(c.pciAddress||c.luid||c.key?.slice(0,8)||value(c.mb,' МиБ')):'Нет устройства'
 function selector(){
  if(!cards().length)return '<small>'+(graphicsPending?'Проверяем графические API…':'Инвентаризация GPU недоступна.')+'</small>'
  return '<label>Видеокарта<select id="gpuDevice">'+(chosenCard()?'':'<option value="-1" disabled selected>Выберите устройство</option>')+
   cards().map((c,i)=>'<option value="'+i+'" '+(i===graphicsChoice?'selected ':'')+(modern()&&!usable(c)?'disabled':'')+'>'+e(label(c))+'</option>').join('')+
   '</select></label><button type="button" class="link" id="gpuDetails">Все GPU и поддержка API</button>'
 }
 const supports=c=>Object.keys(engines).filter(k=>k!=='auto'&&supported(c,k)).map(k=>engines[k]).join(' · ')
 function describe(c,expanded=false){
  const s=c.sensors||{}
  return '<details class="pro-info"'+(expanded?' open':'')+'><summary>'+e(label(c))+'</summary><div>'+
    [c.vendor,c.integrated==null?null:c.integrated?'Встроенная графика':'Дискретная графика',c.detachable&&'Съёмный адаптер','Драйвер '+(c.driver||'не определён'),c.pci,c.luid&&'LUID '+c.luid].filter(Boolean).map(e).join(' · ')+
    '<br>Выделенная память '+value(c.dedicatedMiB,' МиБ')+' · Общая системная '+value(c.sharedMiB,' МиБ')+
    '<br>Тип памяти · '+noData(c.memoryType||c.memoryKind)+' · Бюджет '+value(c.budgetMiB,' МиБ')+' · Доступно '+value(c.freeMiB,' МиБ')+
    '<br>Датчики · '+noData(c.sensorSource)+' · '+value(c.temperature??s.temp,' °C')+
    '<br>Hotspot '+value(s.hotspot,' °C')+' · Память '+value(s.memoryC,' °C')+' · Нагрузка '+value(s.load,'%')+
    '<br>Ядро '+value(s.mhz,' МГц')+' · Память '+value(s.memoryMhz,' МГц')+' · '+value(s.watts,' Вт')+' · '+value(s.rpm,' об/мин')+
    '<br>'+noData(supports(c))+'<br>'+e([c.reason,c.clReason,c.glReason,c.dxReason,c.vkReason].filter(Boolean).join(' · ')||(usable(c)?'Доступна':'Ограниченный выбор'))+
    (c.integrated?'<br>Встроенная графика делит системную память и тепловой бюджет с процессором.':'')+'</div></details>'
 }
 function details(){
  modal('Графические устройства',cards().map((c,i)=>describe(c,true)+(usable(c)?'<button class="link" data-device="'+i+'">'+(graphicsChoice===i?'Выбрана':'Выбрать')+'</button>':'')).join(''),
   [['Обновить',()=>{graphicsPending=true;send('graphicsInventory')},'secondary'],['Закрыть']])
  $('content').querySelectorAll('[data-device]').forEach(b=>b.onclick=()=>{
   const i=Number(b.dataset.device)
   if(!usable(cards()[i]))return
   graphicsChoice=i;remember(chosenCard());dialog.close();setup(kind)
  })
 }

 const cpuOptions=()=>[...new Set(['auto',...(conf.cpuProfiles||[])])]
 const cpuWork={integer:'Целые числа',fpu:'Дробные числа',memory:'CPU и ОЗУ',cache:'Кэш',cores:'По ядрам',variable:'Смена нагрузки',maximum:'Макс. нагрузка',benchmark:'Бенчмарк'}
 const usesData=k=>['integer','fpu','memory','cache'].includes(k)
 const buffers=[64,128,256,512,1024],caches=[16,256,2048]
 const workers=()=>conf.maxCpuThreads||navigator.hardwareConcurrency||1
 const gpuEngine=k=>['auto','dx','dx12','gl'].includes(k)
 const cls=t=>t.plan.kind==='gpu'&&t.plan.localGpu==='vram'?'vram':t.plan.kind
 const taskName=t=>t.plan.kind==='gpu'?engines[t.plan.localGpu]+' · '+(card(t.graphicsKey)?label(card(t.graphicsKey)):'GPU '+t.graphicsKey.slice(0,8)):t.plan.kind.toUpperCase()
 const groupTime=g=>Math.max(0,...g.tasks.map(t=>t.plan.seconds))
 const duration=s=>s.groups.reduce((n,g)=>n+(groupTime(g)+g.pauseSeconds)*g.repeat,0)*s.cycles-(s.groups.at(-1).cooldown?0:s.groups.at(-1).pauseSeconds)
 const err=message=>{throw Error(message)}
 const known=(obj,keys)=>{if(!obj||typeof obj!=='object'||Array.isArray(obj)||Object.keys(obj).some(k=>!keys.includes(k)))err('Недопустимое поле или формат шаблона.')}
 const valid=(n,min,max,caption)=>{if(!integer(n,min,max))err(caption+' · допустимо от '+min+' до '+max+'.')}
 function validate(s,compatible=true){
  known(s,['mode','name','groups','cycles','stopOnError'])
  if(typeof s.mode!=='string'||!Object.hasOwn(modes,s.mode)||typeof s.name!=='string'||!s.name.trim()||s.name.length>100||typeof s.stopOnError!=='boolean')err('Задайте режим и название до 100 знаков.')
  if(!Array.isArray(s.groups)||!integer(s.groups.length,1,64))err('В плане должно быть от 1 до 64 этапов.')
  valid(s.cycles,1,1440,'Циклы')
  const ids=new Set(),requires=new Set([s.mode]),parallel=['multiTest','multiGpu'].includes(s.mode)
  if(parallel&&s.groups.length!==1)err('Для параллельного запуска нужен один этап.')
  for(const [index,g] of s.groups.entries()){
   const prefix='Этап '+(index+1)+' · '
   known(g,['tasks','repeat','pauseSeconds','cooldown'])
   if(g.cooldown!==undefined&&typeof g.cooldown!=='boolean')err(prefix+'проверьте режим паузы.')
   if(g.cooldown&&!g.pauseSeconds)err(prefix+'укажите время охлаждения в секундах.')
   valid(g.pauseSeconds,0,86400,prefix+'пауза в секундах')
   valid(g.repeat,1,1440,prefix+'повторы')
   if(g.repeat>1||s.cycles>1)requires.add('loops')
   if(!Array.isArray(g.tasks)||!integer(g.tasks.length,parallel?2:1,32))err(prefix+(parallel?'выберите минимум две проверки.':'выберите проверки.'))
   const used=new Set(),gpus=new Set()
   for(const t of g.tasks){
    known(t,['id','plan','graphicsKey'])
    if(typeof t.id!=='string'||!idPattern.test(t.id)||ids.has(t.id))err(prefix+'неверный или повторный идентификатор.')
    ids.add(t.id)
    const p=t.plan
    if(!['cpu','gpu','ram'].includes(p?.kind)||!integer(p.seconds,60,3600)||p.seconds%60)err(prefix+'нужен компонент и время от 1 до 60 целых минут.')
    if(p.kind==='gpu'){
     known(p,['kind','seconds','localGpu','gpuMode','renderWidth','vramMiB','vramPercent'])
     if(typeof t.graphicsKey!=='string'||!keyPattern.test(t.graphicsKey)||!Object.hasOwn(engines,p.localGpu))err(prefix+'неверный адаптер или графический API.')
     const c=card(t.graphicsKey)
     if(compatible&&!usable(c))err(prefix+(c?.reason||'GPU '+t.graphicsKey.slice(0,8)+' недоступна. Выберите устройство.'))
     if(compatible&&!supported(c,p.localGpu))err(prefix+e(engines[p.localGpu])+' недоступен для '+label(c)+'.')
     valid(p.gpuMode,1,3,prefix+'режим GPU')
     if(gpuEngine(p.localGpu)?!gpuWidths.includes(p.renderWidth):!!p.renderWidth)err(prefix+'недопустимое разрешение.')
     if(p.vramMiB!=null||p.vramPercent!=null){
      if(p.localGpu!=='vram'||p.vramMiB!=null&&p.vramPercent!=null)err(prefix+'неверные настройки памяти GPU.')
      if(p.vramMiB!=null)valid(p.vramMiB,32,32768,prefix+'объём VRAM в МиБ')
      else valid(p.vramPercent,1,100,prefix+'процент VRAM')
     }
     gpus.add(t.graphicsKey)
    }else{
     if(s.mode==='multiGpu'||t.graphicsKey!==undefined||p.localTask!==p.kind)err(prefix+'неверная конфигурация компонента.')
     if(p.kind==='cpu'){
      known(p,['kind','seconds','localTask','cpuThreads','cpuProfile','cpuWork','steady','cacheKiB','cacheLevel','ramMiB'])
      if(p.cpuWork!==undefined&&(typeof p.cpuWork!=='string'||!Object.hasOwn(cpuWork,p.cpuWork)||p.cpuProfile!=='auto'))err(prefix+'недопустимая задача CPU.')
      if(p.steady!==undefined&&(!usesData(p.cpuWork)||typeof p.steady!=='boolean'))err(prefix+'проверьте режим данных CPU.')
      if(p.cpuWork==='memory'?!buffers.includes(p.ramMiB):p.ramMiB!==undefined)err(prefix+'недопустимый буфер ОЗУ.')
      if(p.cpuWork==='cache'){
       if(p.cacheLevel!==undefined?(!integer(p.cacheLevel,1,3)||p.cacheKiB!==undefined):!caches.includes(p.cacheKiB))err(prefix+'некорректный объём кэша.')
      }else if(p.cacheLevel!==undefined||p.cacheKiB!==undefined)err(prefix+'лишние параметры кэша.')
      if(p.cpuWork==='cores'&&p.cpuThreads)err(prefix+'для проверки по ядрам выберите автоматическое число потоков.')
      if(!cpuOptions().includes(p.cpuProfile))err(prefix+'процессор не поддерживает выбранный профиль.')
      valid(p.cpuThreads??0,0,workers(),prefix+'потоки CPU')
     }else{
      known(p,['kind','seconds','localTask','ramThreads','ramPattern','ramPercent','ramMiB'])
      valid(p.ramThreads??0,0,8,prefix+'потоки ОЗУ')
      if(![0,4,6,8].includes(p.ramPattern??0)||p.ramPercent!=null&&p.ramMiB!=null)err(prefix+'неверные параметры ОЗУ.')
      if(p.ramMiB!=null){
       valid(p.ramMiB,64,131072,prefix+'объём ОЗУ в МиБ')
       if(p.ramMiB%16)err(prefix+'объём ОЗУ должен быть кратным 16 МиБ.')
      }else if(p.ramPercent!=null)valid(p.ramPercent,1,90,prefix+'процент ОЗУ')
     }
    }
    const token=cls(t)+(t.graphicsKey||'')
    if(used.has(token))err(prefix+'повторное использование одного компонента. Для GPU доступны один движок и проверка VRAM.')
    used.add(token)
   }
   if(s.mode==='multiGpu'&&gpus.size<2)err('MULTI-GPU требует хотя бы две физические видеокарты.')
   if(gpus.size>=2)requires.add('multiGpu')
   if(g.tasks.length>1&&gpus.size!==g.tasks.length)requires.add('multiTest')
  }
  if(duration(s)>86400)err('Длительность с повторами и паузами превышает 24 часа.')
  return [...requires]
 }

 let panel,suite,pos=0,tab='edit',drag,savedName='',run,notice='',records=[]
 const drafts=new Map(),templates=()=>{const list=read(key,[]);return Array.isArray(list)?list.filter(s=>typeof s?.name==='string'):[]}
 const node=selector=>panel.querySelector(selector),group=()=>suite.groups[pos]
 const uid=()=>crypto.randomUUID()
 const cpu=()=>({id:uid(),plan:{kind:'cpu',localTask:'cpu',seconds:300,cpuProfile:'auto',cpuThreads:0}})
 const ram=()=>({id:uid(),plan:{kind:'ram',localTask:'ram',seconds:300,ramPattern:0,ramPercent:80,ramThreads:0}})
 const makeGroup=(tasks=[])=>({tasks,repeat:1,pauseSeconds:0})
 function load(s,n=''){
  suite=s;pos=0;tab='edit';notice='';savedName=n;drafts.set(s.mode,{suite,savedName})
 }
 function switchMode(mode){
  if(drafts.has(mode)){
   const d=drafts.get(mode);load(d.suite,d.savedName)
  }else load({mode,name:modes[mode],cycles:1,stopOnError:false,groups:[makeGroup(mode==='multiTest'?[cpu(),ram()]:mode==='multiGpu'?[]:[cpu()])]})
 }
 function save(copy=false){
  validate(suite,false)
  const list=templates(),name=suite.name.trim(),i=list.findIndex(s=>s.name===savedName)
  if(list.some((s,j)=>s.name===name&&(j!==i||copy)))err('Это название занято. Выберите другое.')
  suite.name=name
  if(i>=0&&!copy)list[i]=suite;else list.push(suite)
  try{localStorage.setItem(key,JSON.stringify(list))}catch{err('Не удалось записать шаблон. Проверьте свободное место.')}
  savedName=name;drafts.set(suite.mode,{suite,savedName})
 }
 const button=(act,text,attributes='')=>'<button type="button" data-do="'+act+'" '+attributes+'>'+text+'</button>'
 const checked=v=>v?' checked':'',disabled=v=>v?' disabled':''
 const check=(field,label,on,attrs='')=>'<label class="pro-check"><input type="checkbox" data-field="'+field+'"'+checked(on)+' '+attrs+'>'+label+'</label>'
 const number=(field,label,v,min,max,step=1)=>'<label>'+label+'<input type="number" required min="'+min+'" max="'+max+'" step="'+step+'" value="'+(finite(v)?v:'')+'" data-field="'+field+'"></label>'
 const select=(field,label,v,options)=>'<label>'+label+'<select data-field="'+field+'">'+options.map(([k,t,d])=>'<option value="'+e(k)+'"'+(v===k?' selected':'')+disabled(d)+'>'+e(t)+'</option>').join('')+'</select></label>'
 function taskSettings(t){
  const p=t.plan,c=card(t.graphicsKey),type=cls(t)
  let fields=number('minutes','Минуты',p.seconds/60,1,60)
  if(type==='gpu'){
   fields+=select('localGpu','Движок',p.localGpu,Object.keys(engines).filter(k=>k!=='vram').map(k=>[k,engines[k],!supported(c,k)]))
   if(gpuEngine(p.localGpu))fields+=select('renderWidth','Разрешение',p.renderWidth,gpuWidths.map(w=>[w,w+' × '+Math.round(w*9/16)]))
  }
  if(type==='cpu'){
   fields+=select('cpuProfile','Профиль',p.cpuWork?'work-'+p.cpuWork:p.cpuProfile,[
    ...cpuOptions().map(k=>[k,k==='auto'?'Авто':'Инструкции · '+k.toUpperCase()]),...Object.entries(cpuWork).map(([k,v])=>['work-'+k,v])])
   if(p.cpuWork!=='cores')fields+=number('cpuThreads','Потоки · 0 авто',p.cpuThreads??0,0,workers())
   if(usesData(p.cpuWork))fields+=select('steady','Данные',p.steady?'fixed':'vary',[['vary','Менять каждый проход'],['fixed','Повторять один набор']])
   if(p.cpuWork==='memory')fields+=select('ramMiB','Буфер ОЗУ',p.ramMiB,buffers.map(n=>[n,n+' МиБ']))
   if(p.cpuWork==='cache')fields+=select('cache','Кэш',p.cacheLevel?'L'+p.cacheLevel:p.cacheKiB,
    [...[1,2,3].map(n=>['L'+n,'L'+n+' · авто']),...caches.map(n=>[n,n+' КиБ на поток'])])
  }
  if(type==='ram'||type==='vram'){
   const v=type==='vram',mb=p[type+'MiB']!=null
   fields+=select('unit','Объём',mb?'MiB':'Percent',[['Percent','% доступного'],['MiB','МиБ']])+
    (mb?number(type+'MiB','МиБ',p[type+'MiB'],v?32:64,v?32768:131072,v?1:16):number(type+'Percent','Процент',p[type+'Percent']??80,1,v?100:90))
   if(!v)fields+=select('ramPattern','Шаблоны',p.ramPattern??0,[[0,'Все 12'],[4,'Псевдослучайные'],[6,'Бегущий бит'],[8,'Адресный']])+
    number('ramThreads','Потоки · 0 авто',p.ramThreads??0,0,8)
  }
  return '<div class="pro-fields" data-task="'+t.id+'">'+fields+'</div>'
 }
 function component(type,title,c,idx){
  const t=group().tasks.find(t=>cls(t)===type&&(!c||t.graphicsKey===c.key))
  const ok=!c||usable(c)&&(type==='vram'?supported(c,'vram'):Object.keys(engines).some(k=>k!=='vram'&&supported(c,k)))
  return '<div class="pro-part">'+check('choose',title,!!t,'data-kind="'+type+'" '+(c?'data-card="'+idx+'"':'')+disabled(!ok&&!t))+
    (t?taskSettings(t):ok?'':'<small>'+noData(c.reason||'Нет подтверждённого движка')+'</small>')+'</div>'
 }
 function tasks(){
  const g=group()
  return '<div class="pro-row"><h3>Этап '+(pos+1)+' · параллельный запуск</h3>'+button('refresh','Обновить GPU')+'</div>'+
   (suite.mode==='multiGpu'?'':component('cpu','Процессор · CPU')+component('ram','Оперативная память · RAM'))+
   cards().map((c,i)=>'<div class="pro-gpu">'+describe(c)+component('gpu','Ядро GPU',c,i)+component('vram','Память VRAM',c,i)+'</div>').join('')+
   (cards().length?'':'<p>Нет доступного списка видеокарт.</p>')+
   g.tasks.filter(t=>t.graphicsKey&&!card(t.graphicsKey)).map(t=>'<div class="pro-row">'+e(taskName(t))+' · недоступно '+button('removeTask','Убрать','data-id="'+t.id+'"')+'</div>').join('')+
   '<p>Задачи делят память и пропускную способность. У встроенной графики с процессором общая ОЗУ. При конкуренции загрузка и объём проверки могут меняться.</p>'
 }
 function steps(){
  const g=group(),multi=['scenario','queue'].includes(suite.mode)
  return '<div class="pro-row"><h3>Порядок</h3>'+(multi?button('add','+ Этап',disabled(suite.groups.length>=64)):'')+'</div>'+
   suite.groups.map((g,i)=>button('stage','<span>'+(i+1)+'</span><div>'+e(g.tasks.map(t=>cls(t).toUpperCase()).join(' + ')||'Добавьте проверку')+
    '<small>'+stamp(groupTime(g))+' × '+g.repeat+(g.pauseSeconds?(g.cooldown?' · охлаждение ':' · пауза ')+g.pauseSeconds+' с':'')+'</small></div>',
    'class="pro-stage" draggable="'+multi+'" data-index="'+i+'" aria-pressed="'+(i===pos)+'"')).join('')+
   (multi?'<div class="pro-row">'+button('up','↑','aria-label="Выше"'+disabled(pos===0))+button('down','↓','aria-label="Ниже"'+disabled(pos===suite.groups.length-1))+
    button('duplicate','Дублировать',disabled(suite.groups.length>=64))+button('remove','Удалить',disabled(suite.groups.length===1))+'</div>':'')+
   '<div class="pro-fields">'+number('repeat','Повторов этапа',g.repeat,1,1440)+number('pauseSeconds','Пауза, с',g.pauseSeconds,0,86400)+number('cycles','Циклов плана',suite.cycles,1,1440)+'</div>'+
   check('cooldown','Этап охлаждения',g.cooldown===true)+
   check('stopOnError','Остановить при ошибке',suite.stopOnError)+
   '<p>'+(g.cooldown?'После каждого повтора, включая последний, нагрузка выключается на время паузы.':'Паузы разделяют повторы и этапы.')+' Прогрев и запуск могут увеличить общее время.</p>'
 }

 const header=()=>'<div class="pro-row"><h2 id="pro-title">Диагностика <em>PRO</em></h2>'+button('close','Закрыть')+'</div><nav>'+
  Object.entries(modes).map(([m,title])=>button('mode',title,'data-mode="'+m+'" aria-pressed="'+(tab==='edit'&&suite.mode===m)+'"')).join('')+
  button('history','История','aria-pressed="'+(tab==='history')+'"')+button('compare','Сравнение')+'</nav>'
 function edit(){
  const list=templates()
  return '<div class="pro-bar"><input aria-label="Название шаблона" maxlength="100" required data-field="name" value="'+e(suite.name)+'">'+
   '<select aria-label="Мои шаблоны" data-field="template"><option value="">Мои шаблоны</option>'+list.map((s,i)=>'<option value="'+i+'"'+(savedName===s.name?' selected':'')+'>'+e(s.name)+'</option>').join('')+'</select>'+
   button('save',savedName?'Сохранить изменения':'Сохранить')+(savedName?button('copy','Как новый'):'')+button('import','Импорт')+button('export','Экспорт JSON')+'</div>'+
   '<div class="pro-body"><div class="pro-steps">'+steps()+'</div><div class="pro-tasks">'+tasks()+'</div></div>'+
   '<div class="pro-end"><div><div id="proProblem" role="status"></div>'+check('consent','Сохранил работу и согласен на нагрузку и сбор локальных показаний. Возможен перегрев или сбой. Остаюсь рядом. Без отправки на сайт.',false)+'</div>'+
   '<strong id="proTotal"></strong>'+button('account','Права доступа')+button('start','Начать','id="proStart" class="primary" disabled')+'</div>'
 }
 function permissions(){
  if(!panel?.open||tab!=='edit')return
  let problem='',allowed=true
  try{
   const missing=validate(suite).filter(k=>!TesterAccount.has(k))
   if(missing.length){allowed=false;problem='Нет подтверждённого доступа · '+missing.map(k=>features[k]).join(', ')}
  }catch(ex){problem=ex.message}
  node('#proProblem').textContent=notice||problem
  node('#proProblem').classList.toggle('pro-warning',!!problem&&!notice)
  node('#proStart').disabled=!!problem||!node('[data-field=consent]').checked
  node('[data-do=account]').hidden=allowed
  const sec=duration(suite)
  node('#proTotal').textContent=finite(sec)&&sec>=0?stamp(sec):'—'
 }
 function render(){
  const scroll=['.pro-steps','.pro-tasks'].map(s=>node(s)?.scrollTop||0)
  panel.innerHTML=header()+(tab==='edit'?edit():historyList())
  if(tab==='edit'){
   node('.pro-steps').scrollTop=scroll[0];node('.pro-tasks').scrollTop=scroll[1]
   permissions()
  }
 }
 function reorder(from,to){
  if(to<0||to>=suite.groups.length)return
  suite.groups.splice(to,0,suite.groups.splice(from,1)[0]);pos=to
 }
 function change(el){
  const field=el.dataset.field
  if(!field||tab!=='edit')return
  const v=el.type==='checkbox'?el.checked:el.value,g=group()
  notice=''
  if(field==='consent')return permissions()
  node('[data-field=consent]').checked=false
  if(field==='template'){
   if(!v)return
   const s=templates()[Number(v)];validate(s,false);load(s,s.name)
  }else if(field==='name')suite.name=v
  else if(field==='cycles')suite.cycles=el.valueAsNumber
  else if(field==='stopOnError')suite.stopOnError=v
  else if(field==='cooldown')g.cooldown=v
  else if(field==='repeat'||field==='pauseSeconds')g[field]=el.valueAsNumber
  else if(field==='choose'){
   const k=el.dataset.kind,c=cards()[Number(el.dataset.card)]
   if(!v)g.tasks=g.tasks.filter(t=>cls(t)!==k||c&&t.graphicsKey!==c.key)
   else if(k==='cpu'||k==='ram')g.tasks.push(k==='cpu'?cpu():ram())
   else if(usable(c)){
    const localGpu=k==='vram'?k:Object.keys(engines).find(id=>id!=='vram'&&supported(c,id))
    const plan={kind:'gpu',seconds:300,localGpu,gpuMode:gpuEngine(localGpu)?3:1}
    if(k==='vram')plan.vramPercent=80
    if(gpuEngine(localGpu))plan.renderWidth=1920
    g.tasks.push({id:uid(),graphicsKey:c.key,plan})
   }
  }else{
   const task=g.tasks.find(t=>t.id===el.closest('[data-task]').dataset.task),p=task.plan
   if(field==='minutes')p.seconds=el.valueAsNumber*60
   else if(field==='unit'){
    const type=cls(task)
    delete p[type+'MiB'];delete p[type+'Percent']
    p[type+v]=v==='MiB'?512:80
   }else if(field==='localGpu'){
    p.localGpu=v;p.gpuMode=gpuEngine(v)?3:1
    if(gpuEngine(v))p.renderWidth=p.renderWidth||1920;else delete p.renderWidth
   }else if(field==='cpuProfile'){
    delete p.cpuWork;delete p.ramMiB;delete p.cacheKiB;delete p.cacheLevel;delete p.steady
    p.cpuProfile=v.startsWith('work-')?'auto':v
    if(v.startsWith('work-')){
     p.cpuWork=v.slice(5)
     if(p.cpuWork==='memory')p.ramMiB=64
     if(p.cpuWork==='cache')p.cacheLevel=1
     if(p.cpuWork==='cores')p.cpuThreads=0
    }
   }else if(field==='cache'){
    delete p.cacheLevel;delete p.cacheKiB
    if(v.startsWith('L'))p.cacheLevel=Number(v[1]);else p.cacheKiB=Number(v)
   }else if(field==='steady')p.steady=v==='fixed'
   else p[field]=el.type==='number'?el.valueAsNumber:Number(v)
  }
  if(el.type==='number'||field==='name'){
   node('.pro-stage[aria-pressed=true] small').textContent=stamp(groupTime(g))+' × '+g.repeat+(g.pauseSeconds?(g.cooldown?' · охлаждение ':' · пауза ')+g.pauseSeconds+' с':'')
   permissions()
  }else render()
 }
 function handle(b){
  const {do:act,index,id}=b.dataset
  if(tab==='running'){
   if(act==='stop'||act==='stopAll'){
    b.disabled=true;b.textContent='Останавливаем…'
    send('proStop',act==='stop'?{id}:{})
   }
   return
  }
  notice=''
  switch(act){
   case 'close':panel.close();return
   case 'mode':switchMode(b.dataset.mode);break
   case 'account':panel.close();TesterAccount.open();return
   case 'compare':panel.close();if(TesterAccount.has('compare'))window.ProCompare?.open();else TesterAccount.open();return
   case 'history':tab='history';records=null;render();send('proHistory');return
   case 'proSave':send('proSave',index===undefined?{}:{id:records[Number(index)].id});return
   case 'back':tab='edit';break
   case 'refresh':if(!graphicsPending){graphicsPending=true;send('graphicsInventory')}return
   case 'stage':pos=Number(index);break
   case 'up':case 'down':reorder(pos,pos+(act==='up'?-1:1));break
   case 'add':suite.groups.push(makeGroup());pos=suite.groups.length-1;break
   case 'duplicate':{
    const g=structuredClone(group())
    for(const t of g.tasks)t.id=uid()
    suite.groups.splice(++pos,0,g);break
   }
   case 'remove':suite.groups.splice(pos,1);pos=Math.max(0,pos-1);break
   case 'removeTask':group().tasks=group().tasks.filter(t=>t.id!==id);break
   case 'save':case 'copy':save(act==='copy');notice='Шаблон сохранён на устройстве.';break
   case 'import':send('proImport');return
   case 'export':validate(suite,false);send('proExport',{template:structuredClone(suite)});return
   case 'start':{
    permissions()
    if(node('#proStart').disabled||!desktopHome())return
    const plan=structuredClone(suite)
    start(plan)
    send('proStart',{...plan,consent:true,share:false})
    return
   }
  }
  render()
  if(act==='add'||act==='duplicate'||act==='up'||act==='down')node('.pro-stage[aria-pressed=true]').scrollIntoView({block:'nearest'})
  if(['add','duplicate','stage','mode'].includes(act))node('.pro-tasks').scrollTop=0
 }
 function warn(ex){
  notice=ex.message
  const msg=node('#proProblem')
  if(msg){msg.classList.add('pro-warning');msg.textContent=notice}
 }
 function open(){
  if(!desktopHome())return
  if(!panel){
   panel=document.createElement('dialog');panel.id='proPanel';panel.setAttribute('aria-labelledby','pro-title')
   document.body.append(panel)
   panel.oncancel=ev=>{if(tab==='running')ev.preventDefault()}
   panel.onclose=()=>{if(tab==='done')tab='edit';if(state!=='running')scene?.update(paused,false)}
   panel.onclick=ev=>{const b=ev.target.closest('button[data-do]');if(b&&!b.disabled)try{handle(b)}catch(ex){warn(ex)}}
   panel.oninput=ev=>{try{change(ev.target)}catch(ex){warn(ex)}}
   panel.ondragstart=ev=>{
    const row=ev.target.closest('[draggable=true]')
    if(!row)return
    drag=Number(row.dataset.index);ev.dataTransfer.effectAllowed='move';ev.dataTransfer.setData('text/plain',String(drag))
   }
   panel.ondragover=ev=>{if(drag!==undefined&&ev.target.closest('[draggable=true]'))ev.preventDefault()}
   panel.ondrop=ev=>{
    const dst=ev.target.closest('[draggable=true]')
    if(drag===undefined||!dst)return
    ev.preventDefault();reorder(drag,Number(dst.dataset.index));drag=undefined;render()
   }
   panel.ondragend=()=>{drag=undefined}
  }
  if(panel.open)return
  if(!suite)switchMode('multiTest')
  scene?.update(true,false);panel.showModal();render()
  if(!graphicsPending){graphicsPending=true;send('graphicsInventory')}
 }

 const statusName=s=>states[s]||s||'Нет данных'
 const date=s=>Number.isNaN(Date.parse(s))?'Нет даты':new Date(s).toLocaleString('ru-RU')
 const digits=(sec=0)=>stamp(Math.max(0,Math.floor(sec)))
 function historyList(){
  return '<div class="pro-scroll"><h3>Локальные сессии</h3><p>Сохранённые данные прерванных проверок доступны без повторного запуска нагрузки.</p>'+
   '<div id="proProblem" role="status">'+e(notice)+'</div>'+
   (records===null?'Читаем отчёты…':records.length?records.map((r,i)=>'<div class="pro-record"><div><strong>'+e(r.name)+'</strong><p>'+date(r.started)+' · '+e(statusName(r.state))+'</p>'+e(r.reason)+'</div>'+button('proSave','Сохранить JSON','data-index="'+i+'"')+'</div>').join(''):'Сохранённых отчётов пока нет.')+'</div>'
 }
 function readingTable(t,s={},x={}){
  const mem=t.plan.kind==='ram',gpu=t.plan.kind==='gpu',vram=cls(t)==='vram'
  const metrics=[['Загрузка',s.load,'%'],[mem?'Температура CPU':'Температура',mem?s.cpuC:s.temp,' °C'],
   ['Частота',s.mhz,' МГц'],['Мощность',s.watts,' Вт']]
  if(gpu)metrics.push(['Hotspot',s.hotspot,' °C'],['Память',s.memoryC,' °C'],['Частота памяти',s.memoryMhz,' МГц'],
   ['Вентилятор',s.rpm,' об/мин'],['FPS',x.sceneFps],['Занято GPU',x.gpuUsedMiB,' МиБ'],['Бюджет',x.videoBudgetMiB,' МиБ'])
  if(mem||vram)metrics.push(['Выделено',mem?x.bufferMiB:x.vramBufferMiB,' МиБ'],
   ...(mem?[['Проверено',x.ramCheckedMiB,' МиБ']]:[['Записано',x.vramWrittenMiB,' МиБ'],['Сверено',x.vramComparedMiB??x.vramCheckedMiB,' МиБ']]),
   [mem?'Покрытие':'Доля бюджета',mem?x.ramCoveragePct:x.vramBudgetCoveragePct,'%'])
  metrics.push(['Ошибки',errorCount(t,x)])
  return metrics.map(([label,n,u])=>'<span>'+label+'<b>'+value(n,u)+'</b></span>').join('')
 }
 function errorCount(t,x){
  const counters=Object.entries(x||{}).filter(([k,v])=>/Errors$/i.test(k)&&finite(v))
  return x?.errors??(counters.length?counters.reduce((n,[,v])=>n+v,0):undefined)
 }
 function start(plan){
  tab='running'
  const entries=new Map()
  run={entries,plan,total:duration(plan),scale:duration(plan),since:performance.now(),elapsed:0,group:0,cycle:1,repeat:1,completed:0,
   count:plan.cycles*plan.groups.reduce((n,g)=>n+g.repeat,0),restUntil:0,errors:0,started:false}
  panel.innerHTML='<div class="pro-row"><h2 id="pro-title">'+e(plan.name)+' <em>'+(modes[plan.mode]===plan.name?'PRO':modes[plan.mode])+'</em></h2>'+button('stopAll','Остановить всё','class="danger"')+'</div>'+
   '<div class="pro-status"><div id="proStep">Проверяем права, ресурсы и совместимость устройств…</div><strong id="proTime"></strong><progress max="'+run.total+'" value="0"></progress></div>'+
   '<div class="pro-scroll"><p id="proProblem" role="status"></p><div class="pro-live">'+plan.groups.map((g,i)=>g.tasks.map(t=>{
    entries.set(t.id,{t,g:i+1,state:'queued',activeSeconds:0,points:new Map()})
    return '<details data-live="'+t.id+'"'+(i===0?' open':'')+'><summary><strong>'+e(taskName(t))+'</strong><small>Этап '+(i+1)+' · Ожидание</small></summary>'+
    '<progress max="'+t.plan.seconds+'" value="0"></progress><div class="pro-values">'+readingTable(t)+'</div>'+
    '<canvas width="840" height="136" aria-label="График температуры и загрузки"></canvas>'+
    '<div class="pro-scale"><span>00:00:00</span><span>Загрузка %</span><span>Температура °C</span><span>'+digits(run.total)+'</span></div>'+
    '<div class="pro-row"><span class="pro-cause"></span>'+button('stop','Остановить','data-id="'+t.id+'" disabled')+'</div></details>'
   }).join('')).join('')+'</div></div>'
  for(const [id,x] of entries){
   x.el=node('[data-live="'+id+'"]')
   x.el.ontoggle=()=>{x.dirty=true}
  }
  run.interval=setInterval(tick,500)
 }
 function elapsed(){
  return run.elapsed+(run.started?(performance.now()-run.since)/1000:0)
 }
 function syncTime(n){
  if(finite(n)&&n>=run.elapsed){run.elapsed=n;run.since=performance.now()}
 }
 function taskEvent(m){
  const x=run.entries.get(m.id)
  if(!x)return
  syncTime(m.elapsedSeconds)
  run.started=true;run.restUntil=0
  if(m.state==='running'){
   Object.assign(run,{cycle:m.cycle,group:m.group,repeat:m.repeat})
   Object.assign(x,{sample:null,counters:null,activeSeconds:0,waiting:false,startedAt:elapsed(),warming:false,offset:0,stageTime:0})
   x.el.open=true
  }
  x.dirty=true;x.state=m.state;x.reason=m.reason;x.activeSeconds=m.activeSeconds||0
  x.el.querySelector('button').disabled=x.state!=='running'
  x.el.querySelector('button').textContent='Остановить'
  if(m.state!=='running'){
   if([...run.entries.values()].filter(y=>y.g===x.g).every(y=>y.state!=='running'))run.completed++
   run.errors+=errorCount(x.t,x.counters)||0
  }
  tick()
 }
 function sampleEvent({id,sample:s,counters,elapsedSeconds,activeSeconds}){
  syncTime(elapsedSeconds)
  const x=run.entries.get(id)
  if(!x||!s)return
  if(s.phase!=='idle')x.waiting=false
  x.activeSeconds=activeSeconds??s.sec??0;x.sample=s;x.counters=counters||{};x.dirty=true
  if(s.phase==='gpuWarmup')x.warming=true
  else if(finite(s.sec)){
   if(s.phase==='render'&&x.warming){x.offset=s.sec;x.warming=false}
   x.stageTime=Math.max(x.stageTime||0,s.sec-(x.offset||0))
  }
  // Expand the common wall-clock axis when startup or pauses exceed the plan.
  const sec=elapsed()
  if(sec>run.scale){
   const old=run.scale
   run.scale=Math.ceil(sec/Math.max(10,old*.1))*Math.max(10,old*.1)
   for(const entry of run.entries.values()){
    const points=new Map()
    for(const [index,point] of entry.points){
     const key=Math.floor(index*old/run.scale),v=points.get(key)||{}
     for(const k of ['temp','load'])if(finite(point[k]))v[k]=Math.max(v[k]??point[k],point[k])
     points.set(key,v)
    }
    entry.points=points;entry.dirty=true
    entry.el.querySelector('.pro-scale span:last-child').textContent=digits(run.scale)
   }
  }
  // Bound memory independently of sampler frequency, keeping a peak in each time bin.
  const i=Math.min(839,Math.floor(840*sec/run.scale))
  const p=x.points.get(i)||{}
  for(const [k,v] of [['temp',x.t.plan.kind==='ram'?s.cpuC:s.temp],['load',s.load]])if(finite(v))p[k]=Math.max(p[k]??v,v)
  x.points.set(i,p)
 }
 function graph(x){
  const canvas=x.el.querySelector('canvas'),ctx=canvas.getContext('2d')
  ctx.clearRect(0,0,840,136)
  const vars=getComputedStyle(panel)
  ctx.strokeStyle=vars.getPropertyValue('--line')
  ctx.beginPath()
  for(let i=0;i<5;i++){ctx.moveTo(i*209.5,0);ctx.lineTo(i*209.5,136);ctx.moveTo(0,i*33.5);ctx.lineTo(840,i*33.5)}
  ctx.stroke()
  const gap=Math.max(2,Math.ceil(840*3/run.scale))
  for(const attr of ['load','temp']){
   let last=-Infinity
   ctx.beginPath()
   ctx.strokeStyle=attr==='temp'?'#d47614':vars.getPropertyValue('--blue');ctx.lineWidth=2.7
   for(const [i,p] of x.points){
    if(!finite(p[attr]))continue
    const y=134-Math.min(120,p[attr])*1.1
    if(i-last>gap)ctx.moveTo(i,y)
    ctx.lineTo(i+1,y);last=i
   }
   ctx.stroke()
  }
 }
 function tick(){
  if(tab!=='running'||!run?.started||!run.group)return
  const sec=elapsed(),rest=Math.ceil((run.restUntil-performance.now())/1000)
  const activeErrors=[...run.entries.values()].filter(x=>x.state==='running').reduce((n,x)=>n+(errorCount(x.t,x.counters)||0),0)
  node('#proStep').textContent=(rest>0?(run.cooldown?'Охлаждение ':'Пауза ')+digits(rest)+' · ':'')+'Цикл '+run.cycle+' из '+run.plan.cycles+' · Этап '+run.group+' из '+run.plan.groups.length+
   ' · Повтор '+run.repeat+' · Выполнено '+run.completed+' из '+run.count+' · Ошибок зафиксировано '+(run.errors+activeErrors)
  node('#proTime').textContent='Сеанс '+digits(sec)+' · план нагрузки '+digits(run.total)
  const group=run.plan.groups[run.group-1]
  const current=[...run.entries.values()].filter(x=>x.g===run.group&&x.state==='running')
  const left=Math.max(0,...current.map(x=>x.t.plan.seconds-(x.stageTime??0)))
  const progress=node('.pro-status progress')
  progress.max=run.count
  progress.value=Math.min(run.count,run.completed+(current.length?1-left/groupTime(group):0))
  for(const x of run.entries.values()){
   if(!x.dirty&&x.state!=='running')continue
   const root=x.el,limit=x.t.plan.seconds
   const active=Math.max(0,x.activeSeconds),timed=Math.min(limit,x.stageTime??active)
   const s=x.sample||{},load=s.load,temp=x.t.plan.kind==='ram'?s.cpuC:s.temp
   root.querySelector('small').textContent='Этап '+x.g+' · '+statusName(x.state)+' · подтверждено '+value(active,' с')+
    (x.state==='running'?' · осталось ≈ '+digits(Math.ceil(Math.max(0,limit-timed))):'')+' · '+value(load,'%')+' · '+value(temp,' °C')
   root.querySelector('progress').value=timed
   root.querySelector('.pro-cause').textContent=x.reason||(x.waiting&&x.state==='running'?'Ожидание общего старта':'')||({gpuWarmup:'Прогрев GPU',render:'Рендеринг',ramp:'Начальная нагрузка CPU',stress:'Нагрузка',bench:'Бенчмарк',verify:'Сверка',fill:'Запись',idle:'Подготовка',vram:'Видеопамять',warmVram:'Повторная сверка VRAM',compute:'Вычисления'})[s.phase]||s.phase||''
   if(x.dirty&&root.open){root.querySelector('.pro-values').innerHTML=readingTable(x.t,s,x.counters||{});graph(x)}
   x.dirty=false
  }
 }

 function done(m){
  clearInterval(run.interval);tick();tab='done'
  const r=m.report||{},results=r.results||[]
  const overlap=new Map((r.overlaps||[]).map(o=>[[o.group,o.cycle,o.repeat].join('/'),o]))
  const graphs=node('.pro-live')
  graphs.querySelectorAll('button').forEach(b=>b.remove())
  for(const x of run.entries.values()){
   if(x.points.size)graph(x)
   x.el.open=false;x.el.ontoggle=null
   if(x.state==='running')x.el.querySelector('small').textContent='Этап '+x.g+' · Нет итогового состояния задачи'
  }
  panel.innerHTML='<div class="pro-row"><h2 id="pro-title">'+e(statusName(m.state))+'</h2>'+button('close','Закрыть')+'</div>'+
   '<div class="pro-scroll"><h3>'+e(run.plan.name)+'</h3><p>'+e(m.reason)+'</p><p>План '+digits(run.total)+' · Весь сеанс '+digits(r.elapsedSeconds??elapsed())+
   ' · Проверок в отчёте '+results.length+'</p><div id="proProblem" role="status"></div>'+
   (r.limitations||[]).map(x=>'<p class="pro-warning">'+e(x)+'</p>').join('')+
   '<h3>Результаты по этапам и циклам</h3><div id="proResults"></div>'+button('more','Показать ещё')+
   '<h3>Графики по компонентам</h3><div id="proGraphs"></div></div>'+
   '<div class="pro-row">'+button('back','К параметрам')+button('history','История')+button('compare','Сравнение')+
   (m.report?button('proSave','Сохранить JSON','class="primary"'):'')+'</div>'
  node('#proGraphs').append(graphs)
  let index=0
  function page(){
   node('#proResults').insertAdjacentHTML('beforeend',results.slice(index,index+50).map(x=>{
    const t=run.entries.get(x.id)?.t||x,both=overlap.get([x.group,x.cycle,x.repeat].join('/')),sec=both?.seconds
    return '<details class="pro-result"><summary><b>'+e(taskName(t))+'</b> · '+e(statusName(x.state))+'<small>Цикл '+x.cycle+' · Этап '+x.group+' · Повтор '+x.repeat+' · План '+digits(t.plan.seconds)+
     (finite(x.report?.results?.renderSec)?' · Рендеринг '+value(x.report.results.renderSec,' с'):'')+
     ' · Подтверждено датчиками '+value(x.activeSeconds,' с')+(finite(both?.windowSeconds)?' · Общее время по таймерам '+value(both.windowSeconds,' с'):'')+
     (finite(sec)?' · Совместно по датчикам '+value(sec,' с'):'')+'</small></summary>'+
     '<p>'+e(x.reason)+'</p>'+
     '<div class="pro-values">'+readingTable(t,x.lastSample||{},x.report?.results||x.counters||{})+'</div></details>'
   }).join(''))
   index+=50;node('[data-do=more]').hidden=index>=results.length
  }
  node('[data-do=more]').onclick=page
  page()
  run=null
 }
 function receive(m){
  switch(m.type){
   case 'proImported':
    if(tab==='edit'&&panel?.open)try{validate(m.template,false);load(m.template);render()}catch(ex){warn(ex)}
    break
   case 'proHistory':
    if(tab==='history'&&panel?.open){records=m.reports||[];render()}
    break
   case 'proDenied':
    if(!panel?.open)break
    if(tab==='running'){clearInterval(run.interval);run=null;tab='edit';render()}
    warn(Error(m.reason||'Не удалось выполнить операцию.'));break
   case 'proSaved':
    if(panel?.open&&node('#proProblem'))node('#proProblem').textContent='Файл сохранён.'
    break
   case 'proStarted':if(run){run.started=true;syncTime(0)}break
   case 'proIdentified':{
    const entry=run?.entries.get(m.id)
    if(entry&&m.model){
     const title=entry.el.querySelector('summary strong')
     title.textContent=taskName(entry.t)+(taskName(entry.t).includes(m.model)?'':' · '+m.model)
     title.title=Object.entries(m.facts||{}).filter(([k])=>/LUID|PCI|DXGI|OpenGL|OpenCL|Vulkan|DirectX/i.test(k)).map(([k,v])=>k+' · '+v).join('\n')
    }
    break
   }
   case 'proWaiting':if(run){
    const x=run.entries.get(m.id)
    if(x){x.waiting=true;x.dirty=true;syncTime(m.elapsedSeconds);tick()}
   }break
   case 'proTask':if(run)taskEvent(m);break
   case 'proSample':if(run)sampleEvent(m);break
   case 'proRest':if(run){run.cooldown=m.cooldown;run.restUntil=performance.now()+m.seconds*1000;syncTime(m.elapsedSeconds);tick()}break
   case 'proDone':if(run)done(m);break
   default:return false
  }
  return true
 }
 function inventory(){if(panel?.open&&tab==='edit')render()}
 return {open,receive,permissions,inventory,details,selector,ready,preferred,remember,supported}
})()
