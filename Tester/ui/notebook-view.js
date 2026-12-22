// The same public fields feed the local card and the on-screen details.
// Presence, interaction and a human assessment are deliberately separate.
window.NotebookView=(()=>{
 const title={quick:'Быстрая проверка',full:'Полная проверка',survey:'Осмотр без нагрузки',partial:'Прерванная проверка'}
 const labels={colors:'Заливок экрана',keys:'Разных клавиш',movement:'Движение указателя',clicks:'Кнопок указателя',audio:'Каналов воспроизведено'}
 const devicesList={screen:'Встроенные панели',battery:'Батареи',camera:'Камеры',audio:'Аудиоустройства',keyboard:'Клавиатуры',touchpad:'Тачпады',wifi:'Wi-Fi',bluetooth:'Bluetooth',ssd:'Внутренние SSD',hdd:'Внутренние HDD'}
 const fmt=n=>n.toLocaleString('ru-RU',{maximumFractionDigits:2})
 const model=i=>[(/asustek/i.test(i.maker)?'ASUS':i.maker),i.family||i.model].filter(Boolean).join(' ')||'Ноутбук'
 const health=b=>Math.floor(1000*b.full/b.design)/10
 const power=i=>i.batteries?.length?i.batteries.map(b=>'Ёмкость '+fmt(health(b))+'%').join(', '):
  Number.isFinite(i.systemCharge)?'Заряд '+i.systemCharge+'% · ёмкость неизвестна':i.devices?.battery?'Ёмкость батареи неизвестна':'Нет данных батареи'
 const counts=t=>Object.entries(labels).filter(([k])=>t?.[k]>0).map(([k,l])=>l+' · '+(k==='movement'?'да':t[k])).join('   /   ')
 function add(parent,tag,text='',cls=''){
  const n=document.createElement(tag);if(cls)n.className=cls;n.textContent=text;parent.append(n);return n
 }
 function row(p,k,v){
  const n=add(p,'div','','nbItem')
  add(n,'span',k);add(n,'b',v??'Нет данных');return n
 }
 function button(p,label,fn,cls='secondary'){
  const b=add(p,'button',label,cls);b.type='button';b.onclick=fn;return b
 }
 function panel(name,id){
  const d=add(document.body,'dialog','','nbSheet')
  d.id=id;d.setAttribute('aria-labelledby',id+'Heading')
  const h=add(d,'header','','nbHead')
  add(h,'h2',name).id=id+'Heading'
  button(h,'×',()=>d.close(),'nbClose').setAttribute('aria-label','Закрыть')
  d.addEventListener('close',()=>d.remove(),{once:true})
  const body=add(d,'div','','nbBody')
  d.showModal()
  return {d,body}
 }
 function hardware(root,i={}){
  const bs=i.batteries||[]
  add(root,'h3','Питание и батарея')
  row(root,'Источник питания',i.online==null?'Нет данных':i.online?'От сети':'Сеть не подтверждена')
  if(!bs.length){
   if(Number.isFinite(i.systemCharge))row(root,'Заряд Windows',i.systemCharge+'%')
   add(root,'p',i.devices?.battery?'Windows видит батарею, но не сообщает её полную и заводскую ёмкость. Износ определить нельзя.':'Нет достоверных данных об аккумуляторе.')
  }
  for(const [j,b] of bs.entries()){
   if(bs.length>1)add(root,'h3','Батарея №'+(j+1))
   row(root,'Ёмкость при полной зарядке',fmt(b.full)+' мВт·ч')
   row(root,'Заводская ёмкость',fmt(b.design)+' мВт·ч')
   row(root,'Сохранилось от исходной',fmt(health(b))+'%')
   row(root,'Расчётный износ',b.full>b.design?'Ёмкость выше номинала':fmt(100-health(b))+'%')
   row(root,'Заряд',Number.isFinite(b.percent)?b.percent+'%':null)
   row(root,'Циклы зарядки',b.cycles)
   if(Number.isFinite(b.remaining))row(root,'Осталось энергии',fmt(b.remaining)+' мВт·ч')
   if(b.voltage>0)row(root,'Напряжение',fmt(b.voltage/1000)+' В')
   if(Number.isFinite(b.rate))row(root,'Мощность батареи',fmt(b.rate/1000)+' Вт')
   if(b.charging||b.discharging)row(root,'Состояние',b.charging?'Заряжается':'Разряжается')
  }
  add(root,'small','Разовый опрос Windows. Время автономной работы и мощность адаптера не измерялись.')
  add(root,'h3','Устройства в Windows')
  if(i.display?.diagonal>0)row(root,'Диагональ по данным панели','≈ '+fmt(i.display.diagonal)+'″')
  for(const [k,l] of Object.entries(devicesList)){
   const n=i.devices?.[k]
   row(root,l,n===0?'Не обнаружено':n)
  }
  add(root,'small','Это количество интерфейсов, видимых Windows. У одного устройства их может быть несколько. Проверяйте работу отдельно в разделе «Осмотр».')
 }
 function devices(i,refresh){
  const {body,d}=panel('Батарея и устройства','nbDeviceSheet')
  hardware(body,i||{})
  button(body,'Обновить показания',()=>{d.close();refresh()})
 }
 function parts(names,choose){
  const {body,d}=panel('Тесты по компонентам','nbPartSheet')
  add(body,'p','Выберите тест и настройте его на странице комплектующего. Результат останется отдельным от полной проверки ноутбука.')
  for(const kind of ['cpu','ram','gpu','ssd','hdd','mb']){
   const group=add(body,'section','','nbGroup')
   const h=add(group,'h3',names[kind])
   h.insertAdjacentHTML('afterbegin',icon(kind,17))
   const list=add(group,'div')
   for(const [id,[label]] of Object.entries(componentTests[kind])){
    if(kind==='gpu'&&!hasTest(id))continue
    button(list,label,()=>{d.close();choose(kind,id)},'nbChoose').dataset.part=kind+'-'+id
   }
  }
 }
 function stageRows(s){
  const x=s.values||{},res=[]
  const val=(name,v,suffix='')=>{if(Number.isFinite(v))res.push([name,fmt(v)+suffix])}
  val('Температура · пик',s.peaks?.temp,' °C')
  val('Загрузка · пик',s.peaks?.load,'%')
  if(s.kind==='mb'){
   val('Устройства Windows',x.boardPnpDevices)
   val('Замечания к периферии',x.mbPnpAdvisories)
   val('Ошибки групп PnP',x.pnpGroupErrors)
   val('Отметки о гнёздах',x.mbPortCount)
   val('Неисправности гнёзд',x.mbPortFailed)
  }else if(s.kind==='cpu'){
   val('Потоков · пик',x.cpuPeakWorkers)
   val('Проверено логических ядер',x.cpuLogicalTested)
   val('Проходы',s.passes)
  }else if(s.kind==='ram'){
   val('Сверено ОЗУ',x.ramCheckedMiB,' МиБ')
   val('Доля свободной ОЗУ',x.ramCoveragePct,'%')
   val('Завершено шаблонов',x.ramCompletedPatterns)
   if(x.ramRetentionDone===1)val('Удержание данных',x.ramHoldSec,' с')
  }else if(s.kind==='gpu'){
   val('Сверено VRAM',x.vramCheckedMiB,' МиБ')
   val('Всего VRAM',x.vramTotalMiB,' МиБ')
   val('От доступного объёма',x.vramBudgetCoveragePct,'%')
   val('От всей видеопамяти',x.vramCoveragePct,'%')
   if(x.vramWarmRounds>0){
    val('До прогрева',x.vramInitialCheckedMiB,' МиБ')
    val('После прогрева',x.vramWarmCheckedMiB,' МиБ')
   }
   val('Ошибки VRAM',x.vramErrors)
  }else{
   val('Прочитано без повторов',x.readUniqueMiB,' МиБ')
   val('Покрытие диска',x.readCoveragePct,'%')
   val('Ошибки чтения',x.readErrors)
  }
  val('Ошибки этапа',s.errors)
  return res
 }
 function data(r){
  const info=r.info||{},fields=[],bs=info.batteries||[],list=r.stages||[]
  const put=(name,v)=>fields.push([name,String(v)])
  const id=String(r.localPassportId||'').slice(0,12).toUpperCase()
  const date=new Date(r.finished)
  if(info.online!=null)put('Питание при опросе',info.online?'От сети':'Сеть не подтверждена')
  if(!bs.length)put('Ёмкость батареи','Нет данных')
  for(const [j,b] of bs.entries()){
   put('Батарея №'+(j+1)+' · ёмкость',fmt(health(b))+'%')
   if(b.cycles!=null)put('Циклы зарядки',b.cycles)
  }
  const manual=Object.values(r.manual||{})
  put('Отмечено вручную',manual.filter(v=>v==='ok'||v==='issue').length+' из '+manual.length)
  put('Замечания пользователя',manual.filter(v=>v==='issue').length)
  for(const [k,l] of Object.entries(labels))if(r.inspectionTests?.[k]>0)put(l,k==='movement'?'Да':r.inspectionTests[k])
  for(const s of list){
   const caption=({mb:'Плата',ram:'ОЗУ',gpu:'GPU',cpu:'CPU'})[s.kind]||s.kind.toUpperCase()
   put(caption+' · '+fmt(s.elapsed||0)+' с',s.model||'Нет данных')
   for(const [k,v] of stageRows(s))if(!['Проходы','Загрузка · пик','Ошибки этапа'].includes(k)||k==='Ошибки этапа'&&s.errors)put(k,v)
  }
  const note=r.mode==='survey'?'Под нагрузкой не проверялся':r.mode==='quick'?'Выборочная проверка · без 3D':r.mode==='partial'?'Программа выполнена не полностью':'Результат относится к выбранному профилю'
  return {fields,code:'NB-'+date.getUTCFullYear()+'-L'+id,model:model(info),
    label:title[r.mode]+(list[0]?.level?' · '+(list[0].level===1?'Basic':'Standard'):''),note,
    date:date.toLocaleString('ru-RU',{dateStyle:'medium',timeStyle:'short',timeZone:'Europe/Moscow'})+' МСК',
    verified:false,status:r.fromListing?'Проверка из объявления':'Самостоятельная проверка'}
 }
 function show(r,fields,names){
  const face=data(r),{d,body}=panel('Паспорт ноутбука','nbPassport')
  const left=add(body,'div'),right=add(body,'div')
  const card=add(left,'canvas')
  card.id='nbPassportImage';card.setAttribute('role','img')
  card.setAttribute('aria-label',[face.model,face.label,...face.fields.map(a=>a.join(' '))].join(' · '))
  add(right,'h3',face.label)
  add(right,'p',face.note+'. '+(r.fromListing?'Статус передачи и оценку смотрите на сайте.':'Локальный отчёт без балла для продажи.'))
  const save=button(right,'Сохранить PNG',()=>send('saveNotebookImage',{image:card.toDataURL('image/png').split(',')[1]}),'primary')
  save.disabled=true
  PassportView.draw(card,face).then(()=>{save.disabled=false}).catch(()=>{save.textContent='Изображение недоступно'})
  for(const s of r.stages||[]){
   const details=add(right,'details')
   const key=s.kind==='gpu'&&['quick','partial'].includes(r.mode)?'Видеопамять':names[s.kind]
   add(details,'summary',key+' · '+fmt(s.elapsed||0)+' с')
   add(details,'b',s.model||'Нет данных')
   for(const [l,v] of stageRows(s))row(details,l,v)
   if(s.missingCount>0)row(details,'Ограничения отчёта',s.missingCount)
   if(s.kind==='mb')details.insertAdjacentHTML('beforeend',BoardView.summary({results:s.values}))
  }
  if(r.cooling)row(right,'Совместная проба CPU / GPU',fmt(r.cooling.peakCpu)+' / '+fmt(r.cooling.peakGpu)+' °C')
  const checks=add(right,'details');checks.open=r.mode==='survey'
  add(checks,'summary','Ручной осмотр')
  for(const [k,l] of Object.entries(fields))row(checks,l,({ok:'Работает',issue:'Есть проблема'})[r.manual?.[k]]||'Не проверено')
  add(checks,'small','Выбор пользователя. Счётчики действий сами по себе не подтверждают исправность.')
  const dev=add(right,'details');add(dev,'summary','Батарея и устройства');hardware(dev,r.info)
  button(right,'Вернуться к результатам',()=>d.close())
 }
 return {show,counts,parts,devices,power,model,data}
})()
