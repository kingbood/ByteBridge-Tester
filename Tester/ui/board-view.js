// The report contains explicit choices and anonymous counts only. Connection
// snapshots exist just long enough for the user to compare before and after.
const BoardView=(()=>{
 const labels={
  mbFormat:'Тип компьютера',mbDetectedFormat:'Корпус по SMBIOS',mbFirmware:'Режим загрузки',mbSecureBoot:'Безопасная загрузка',mbTpmVersion:'Версия TPM',
  mbSmbiosMajor:'Основная версия SMBIOS',mbSmbiosMinor:'Дополнительная версия SMBIOS',mbSlotRecords:'Слоты по SMBIOS',mbSlotsAvailable:'Обозначено свободными',mbSlotsInUse:'Обозначено занятыми',
  mbConnectorRecords:'Разъёмы по SMBIOS',mbExternalConnectors:'Внешние по SMBIOS',mbMemorySlots:'Слоты памяти по SMBIOS',
  mbOnboardDevices:'Встроенные устройства по SMBIOS',mbOnboardEnabled:'Включено по SMBIOS',mbPciDevices:'Устройства PCI / PCIe',mbUsbControllers:'USB-контроллеры без ошибок PnP',
  mbPnpBlocking:'Блокирующие ошибки PnP',mbPnpAdvisories:'Замечания к периферии',mbPnpCode24:'Периферия · код 24',mbPnpCode28:'Периферия · код 28',
  mbPortVersion:'Версия отчёта о разъёмах',mbPortCount:'Отмечено позиций',mbPortAbsent:'Разъём отсутствует',mbPortUnavailable:'Нечем проверить',
  mbPortPassed:'Работу проверил человек',mbPortDetected:'Windows увидела подключение',mbPortFailed:'Неисправность отмечена вручную',mbPortUncertain:'Результат неясен'
 }
 const position=k=>k.startsWith('mbPort')&&!Object.hasOwn(labels,k)&&BoardPorts.label(k.slice(6))!=='Неизвестный разъём'
 const label=k=>Object.hasOwn(labels,k)?labels[k]:position(k)?BoardPorts.label(k.slice(6)):null
 const value=(k,v)=>{
  if(position(k))return BoardPorts.state(v)
  if(k==='mbFormat'||k==='mbDetectedFormat')return ['Не определён','ПК','Ноутбук'][v]||'Нет данных'
  if(k==='mbFirmware')return ({1:'BIOS',2:'UEFI'})[v]||'Нет данных'
  if(k==='mbSecureBoot')return ['Отключена','Включена'][v]||'Нет данных'
  if(k==='mbTpmVersion')return ({12:'1.2',20:'2.0'})[v]||'Нет данных'
  return null
 }
 const marks=x=>Object.entries(x).filter(([k,v])=>position(k)&&Number.isInteger(v)&&v>=1&&v<=6)
 function intro(review){
  const values=Object.values(review?.ports||{}),failed=values.filter(x=>x===5).length
  return values.length?'Отметок '+values.length+' · проверено вручную '+values.filter(x=>x===4||x===5).length+' · неисправностей '+failed:'Без ручных отметок. Пропуск не снижает оценку.'
 }
 let seq=0,waiting=null
 function probe(){
  if(!window.chrome?.webview||waiting)return Promise.resolve({format:0,channels:{}})
  return new Promise(resolve=>{
   const request=++seq
   const timeout=setTimeout(()=>receive({request,channels:{},format:0}),11700)
   waiting={resolve,request,timeout}
   window.chrome.webview.postMessage({action:'boardProbe',request})
  })
 }
 function receive(m){
  if(waiting&&waiting.request===m.request){
   clearTimeout(waiting.timeout)
   waiting.resolve({format:m.format,channels:m.channels||{}})
   waiting=null
  }
 }
 function open(initial,full){return BoardPorts.open({probe,initial,full})}
 function summary(r){
  const x=r.results||{},items=marks(x)
  const notices=[]
  if(x.mbPnpCode24>0)notices.push('Код 24 · Windows не подтвердила доступность устройства ввода или периферии.')
  if(x.mbPnpCode28>0)notices.push('Код 28 · для периферии или виртуального устройства отсутствует драйвер.')
  if(notices.length)notices.push('Проверьте эти устройства в диспетчере устройств. По этим кодам нельзя установить поломку гнезда.')
  const panel=document.createElement('section')
  panel.className='boardResult'
  function add(tag,text,parent=panel){const e=document.createElement(tag);e.textContent=text;parent.append(e);return e}
  if(notices.length)add('p',notices.join(' ')).className='boardNotices'
  add('strong','Разъёмы · '+(items.length?'отметки пользователя':'нет ручных отметок'))
  if(items.length){
   const dl=add('dl','')
   for(const [k,v] of items){
    const row=add('div','',dl)
    row.dataset.state=v
    add('dt',label(k),row);add('dd',value(k,v),row)
   }
  }
  add('small','Номера гнёзд назначает пользователь. Появление устройства в Windows не подтверждает передачу данных или качество сигнала.')
  const inventory=['mbFormat','mbFirmware','mbSecureBoot','mbTpmVersion','mbPciDevices','mbUsbControllers','mbSlotRecords','mbSlotsInUse','mbExternalConnectors']
  const rows=inventory.filter(k=>Number.isFinite(x[k]))
  if(rows.length){
   add('strong','Данные системы')
   const dl=add('dl','')
   for(const k of rows){
    const row=add('div','',dl)
    add('dt',label(k),row);add('dd',value(k,x[k])??x[k],row)
   }
   add('small','SMBIOS описывает конфигурацию со слов прошивки. Часть разъёмов может отсутствовать в этом списке.')
  }
  return panel.outerHTML
 }
 function passport(r,put){
  const x=r.results||{},items=marks(x)
  put('Тип компьютера',value('mbFormat',x.mbFormat))
  if(r.missing?.includes('Серийный номер платы'))put('Серийный номер платы','Нет данных')
  put('Режим загрузки',value('mbFirmware',x.mbFirmware))
  put('Secure Boot',value('mbSecureBoot',x.mbSecureBoot))
  put('TPM',value('mbTpmVersion',x.mbTpmVersion))
  put('Устройства PCI / PCIe',x.mbPciDevices)
  put('Контроллеры USB',x.mbUsbControllers)
  put('Модули памяти',r.facts?.['Установлено модулей'])
  put('Ошибки групп PnP',x.pnpGroupErrors)
  if(x.mbPnpAdvisories>0)put('Замечания к периферии',x.mbPnpAdvisories)
  if(x.mbPnpCode24>0)put('Устройство недоступно','Код 24')
  if(x.mbPnpCode28>0)put('Нет драйвера','Код 28')
  if(x.boardObservationSec>0){
   put('События WHEA',x.wheaEvents??'Нет данных')
   put('События Kernel-PnP',x.boardPnpEvents??'Нет данных')
   put('Добавлено / отключено',x.boardPnpAdded+' / '+x.boardPnpRemoved)
  }
  put('Разъёмы',items.length?'Отметки пользователя':'Не проверялись')
  const compact=['','Отсутствует','Нечем проверить','Замечено подключение','Проверил, работает','Отмечен дефект','Результат неясен']
  for(const [k,v] of items)put(label(k),compact[v])
  if(items.length)put('Другие гнёзда','Нет данных')
 }
 return {intro,open,receive,summary,passport,label,value}
})()
