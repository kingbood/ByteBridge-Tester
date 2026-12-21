'use strict'
// Snapshot-only dashboard for the plan, component checks and results.
// The live graphics run docks its existing panel in the same column.
window.componentPanel=()=>{
 const el=id=>document.getElementById(id)
 const finite=Number.isFinite
 const format=new Intl.NumberFormat('ru-RU',{maximumFractionDigits:1})
 const put=(n,v)=>{if(n.textContent!==v)n.textContent=v}
 const simple=el('partSimple'),advanced=el('partAdvanced'),extra=el('partExtra')
 const main=el('partRows'),scroll=el('partScroll')
 let latest,passes,detail=false
 const phases={idle:'Подготовка',ramp:'Прогрев',stress:'Вычисления',bench:'Бенчмарк',fill:'Запись шаблонов',verify:'Сверка памяти',read:'Выборочное чтение',extended:'Последовательное чтение',write:'Запись и сверка',smart:'Чтение SMART',pnp:'Наблюдение PnP',render:'Рендеринг'}
 function mode(value){
  detail=value
  advanced.setAttribute('aria-pressed',String(value))
  simple.setAttribute('aria-pressed',String(!value))
  extra.hidden=!value
  scroll.scrollTop=0
  if(latest)render(latest)
 }
 simple.onclick=()=>mode(false)
 advanced.onclick=()=>mode(true)
 function bind(host,list){
  const key=list.map(([name,,primary])=>name+primary).join('|')
  if(host.dataset.rows!==key){
   host.dataset.rows=key
   host.replaceChildren(...list.map(([name,,primary])=>{
    const row=document.createElement('div')
    row.className='flowRow'+(primary?' primaryStat':'')
    const label=document.createElement('span')
    label.textContent=name
    row.append(label,document.createElement('b'))
    return row
   }))
  }
  list.forEach(([,value],i)=>put(host.children[i].lastChild,value))
 }
 function render(snapshot){
  latest=snapshot
  const {kind:k,samples,elapsed,state,device,level,dual,planSec,seconds,renderWidth,stats:v,probing,result}=snapshot
  const idle=state==='idle',end=state==='done',gpu=k==='gpu',disk=k==='ssd'||k==='hdd'
  const facts=device?.facts||{},s=samples.at(-1)||{}
  const name={gpu:'Видеокарта',cpu:'Процессор',ram:'Оперативная память',ssd:'SSD',hdd:'HDD',mb:'Материнская плата'}[k]
  const subtitle={gpu:dual?'OpenCL · DirectX 11 · OpenGL':'OpenCL · DirectX 11',cpu:'FP32 · FP64 · SHA-256',ram:'Шаблоны и сверка данных',ssd:'SMART · Чтение',hdd:'SMART · Чтение',mb:'BIOS · Память · Устройства'}[k]
  put(el('partTitle'),device?.model||name)
  put(el('partMode'),probing?'Совместимость DirectX 11':subtitle)
  const status=el('partState')
  const notice=gpu&&end&&result?gpuNotices.result(result):null
  const failed=notice?notice.protection||notice.hardware&&!notice.review:end&&result?.state==='fault'
  status.dataset.tone=failed?'error':notice?.label?'warn':end?(result?.state==='completed'?'ok':'warn'):idle?'idle':'live'
  put(status,idle?'Ожидание запуска':end?(notice?.label|| (failed?'Обнаружена ошибка':result?.state==='completed'?'Проверка завершена':'Проверка неполная')):phases[s.phase]||'Определение устройства')
  const basic=[],more=[]
  const row=(name,value,primary=false,extended=false)=>{
   if(value!=null&&value!=='')(extended?more:basic).push([name,String(value),primary])
  }
  const stat=(label,value,unit='',primary=false,extended=false)=>{
   if(finite(value))row(label,format.format(value)+unit,primary,extended)
  }
  if(idle){
   row('Длительность',planSec?time(planSec):'Без нагрузки',!!planSec)
   row('Режим',levelNames[level]||'По времени')
   if(gpu){
    row('Разрешение',renderWidth+' × '+renderWidth*9/16)
    row('DirectX 11',time(seconds/2))
    if(dual){row('OpenGL',time(glWindowSeconds));row('Отдых перед 3D',time(gpuRestSeconds),false,true)}
    if(detail){row('VRAM до и после','2 × '+time(seconds/10),false,true);row('OpenCL',time(seconds/5),false,true);row('Бенчмарк',time(seconds/10),false,true)}
   }else if(disk){
    row('Чтение',sequential()?'По порядку':'Выборка')
    row('Запись',k==='ssd'&&!level&&!sequential()?'По согласию':'Отключена')
   }else if(k==='ram'){
    row('Шаблонов','12')
    row('Проверка','Запись и чтение')
   }else if(k==='cpu'){
    row('Вычисления','Целые и дробные')
    row('Бенчмарк','SHA-256')
   }else{
    row('Сведения','SMBIOS')
    row('Устройства','Windows PnP')
   }
   const signals={gpu:'Загрузка, температура, частоты, FPS и ошибки',cpu:'Загрузка, температура, частота и потребление',ram:'Температуры CPU и памяти, скорость, проходы',ssd:'Температура, скорость, задержка и ошибки',hdd:'Температура, скорость, задержка и ошибки',mb:'Ревизия, BIOS, слоты памяти и устройства'}
   row('Показатели',signals[k],false,true)
  }else{
   if(k==='cpu'||gpu)stat('Загрузка '+(gpu?'GPU':'CPU'),s.load,'%',true)
   if(k==='ram')stat('Температура ОЗУ',s.memoryC,' °C',true)
   if(disk||k==='ram')stat(k==='ram'?'Обход буфера':'Скорость',s.rate,' МиБ/с',true)
   stat(k==='ram'?'Температура CPU':'Температура',s.temp,' °C',true)
   if(k==='cpu'||gpu){
    if(finite(s.mhz))stat('Частота ядра',Math.round(s.mhz),' МГц')
    stat('Потребление',s.watts,' Вт')
    stat('Вентилятор',s.rpm,' об/мин')
   }
   if(k==='cpu'){
    row('Ядра',facts['Ядра']);row('Потоки',facts['Потоки'])
    stat('SHA-256',v.sha256MiBs,' МиБ/с')
    stat('Потоки теста',v.workers,'',false,true)
    stat('Сверки FP32',v.cpuFloatChecks,'',false,true)
    stat('Сверки FP64',v.cpuFp64Checks,'',false,true)
    stat('Целочисленные сверки',v.cpuIntegerChecks,'',false,true)
   }else if(k==='ram'){
    row('Модулей',facts['Модулей'])
    stat('Объём',Number.parseFloat(facts['ОЗУ, МиБ']),' МиБ')
    stat('Буфер',v.bufferMiB,' МиБ')
    stat('Проходы',end?result?.passes:passes)
    stat('Проверено',v.ramVerifiedMiB,' МиБ',false,true)
   }else if(disk){
    stat('Ёмкость',Number(facts['Ёмкость, байт'])/1e9,' ГБ')
    row('Интерфейс',facts['Интерфейс'])
    stat('Чтение',v.readCoveragePct,'%')
    stat('Задержка',v.readMeanMs,' мс')
    stat('Ошибки чтения',v.readErrors)
    stat('Наработка',v.powerOnHours,' ч',false,true)
    stat('Операции',v.readOps,'',false,true)
   }else if(k==='mb'){
    for(const key of ['Ревизия','BIOS','Слоты RAM по SMBIOS','Установлено модулей','Установленный процессор','Опрошено устройств PnP'])row(key,facts[key])
    stat('Ошибки PnP',v.pnpGroupErrors)
   }else if(gpu){
    stat('Hotspot',s.hotspot,' °C')
    stat('FPS',v.sceneFps)
    stat('Сверено пар',v.dxFrames)
    stat('Ошибки DirectX 11',v.dxErrors)
    stat('Ошибки OpenGL',v.glErrors)
    stat('Проба OpenCL',v.gpuPreflightErrors,'',false,true)
    stat('Ошибки VRAM',v.vramErrors,'',false,true)
    stat('Ошибки FP32',v.computeErrors,'',false,true)
    stat('Целочисленные ошибки',v.integerErrors,'',false,true)
    stat('Ошибки бенчмарка 3D',v.gfxErrors,'',false,true)
    stat('Покрытие VRAM',v.vramCoveragePct,'%')
   }
   if(end)stat('Ошибки',result?.errors)
   if(!basic.length)row('Данные',end?'Нет замеров':'Ожидание')
   if(finite(elapsed))row('Время',time(elapsed),false,true)
   stat('Порог остановки',v.stopC,' °C',false,true)
   if(detail)for(const [key,value] of Object.entries(facts)){
    if(!basic.some(([label])=>label===key))row(key,value,false,true)
   }
  }
  bind(main,basic)
  if(detail)bind(extra,more)
 }
 return {render,reset(){latest=null;passes=null;mode(false)},passes(n){passes=n},identify(device){if(latest)render({...latest,device})}}
}
