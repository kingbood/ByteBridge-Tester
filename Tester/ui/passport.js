// The image is made locally. No upload, credentials, device IDs or raw logs.
// RAM has two additional checks after the selected patterns. Keep their
// evidence separate from the number of repeated passes through the buffer.
const RamView=(()=>{
 const stages=['Измерение скорости','Проверка шаблонов','Смешанная запись','Сверка и инверсия','Пауза перед сверкой','Сверка после паузы','Повторные проходы']
 const ecc=mode=>({3:'Без коррекции',4:'Контроль чётности',5:'Однобитная ECC',6:'Многобитная ECC',7:'CRC'})[mode]||'Нет данных'
 const hasEvents=x=>Number.isFinite(x.ramWheaCorrected)&&Number.isFinite(x.ramWheaUncorrected)
 const controller=x=>x.ramControllerDone===1&&x.ramControllerMiB>0&&x.ramControllerMiB===x.bufferMiB
 const retention=x=>x.ramRetentionDone===1&&x.ramRetentionMiB>0&&x.ramRetentionMiB===x.bufferMiB
 const incomplete=x=>x?.ramEngine===2&&!(x.ramCheckedMiB>0&&x.ramCheckedMiB===x.bufferMiB&&
    x.ramPatterns>0&&x.ramCompletedPatterns===x.ramPatterns&&controller(x)&&retention(x))
 return {stages,ecc,hasEvents,controller,retention,incomplete}
})()

const CpuView=(()=>{
 const ratio=(n,total)=>Number(total)>0?Math.max(0,Number(n)||0)+' из '+Number(total):null;
 const logical=x=>ratio(x.cpuLogicalTested,x.cpuLogicalTotal);
 const physical=x=>ratio(x.cpuPhysicalTested,x.cpuPhysicalTotal);
 const complete=x=>x.cpuCoreComplete===1&&x.cpuCoreAvailable!==0&&x.cpuLogicalTotal>0&&x.cpuLogicalTested===x.cpuLogicalTotal;
 const status=x=>x.cpuCoreAvailable===0?'Недоступно':complete(x)?'Завершено':'Не завершено';
 const vectors=x=>[['SSE2',x.cpuSse2Checks],['AVX',x.cpuAvxChecks],['AVX2',x.cpuAvx2Checks],['AVX-512',x.cpuAvx512Checks]].filter(([,n])=>n>0).map(([k])=>k).join(', ');
 const levels=x=>[1,2,3].filter(i=>x['cpuCacheL'+i+'Checks']>0).map(i=>'L'+i).join(', ');
 const profile=p=>({avx512:'AVX-512',auto:'Авто'})[p]||String(p).toUpperCase();
 const incomplete=r=>r?.plan?.cpuWork==='cores'&&!complete(r?.results||{});
 return {logical,physical,complete,status,vectors,levels,profile,incomplete};
})();

const PassportView=(()=>{
 const ids=new WeakMap()
 const fmt=n=>typeof n==='number'?n.toLocaleString('ru-RU',{maximumFractionDigits:2}):String(n)
 const diskScope=new Set(['Запись на накопитель','Проверка записи SSD не входит в этот уровень',
   'Проверка всей поверхности и всех повреждённых секторов','Скрытые и резервные блоки накопителя, сверка содержимого с эталоном'])
 function scopeOnly(r){
  const p=r.plan||{},x=r.results||{}
  return ['ssd','hdd'].includes(p.kind)&&p.level>0&&r.state==='completed'&&r.severity==='warning'&&
   r.errors===0&&r.facts?.SMART==='Good'&&x.readOps>0&&x.readErrors===0&&
   !(x.rateChangePct<=-5)&&!['diskEvents','wheaEvents','slowReads','disk4kErrors','mediaErrors','pending','reallocated','uncorrectable','sataCrcRawDelta','windowsPredictFailure'].some(k=>x[k]>0)&&
   r.missing?.length>0&&r.missing.every(item=>diskScope.has(item))
 }
 function data(r,label,receipt){
  const p=r.plan||{},x=r.results||{},sam=r.samples||[],kind=p.kind
  const local=p.localGpu||p.cpuWork||p.localTask,fields=[]
  const incomplete=kind==='ram'&&RamView.incomplete(x)||CpuView.incomplete(r)
  const verified=!!receipt&&r.state==='completed'&&!local&&r.errors===0&&!incomplete
  const face=verified?r.passportFace:null
  const serverImage=face?.vbios
  const imageDifferent=verified?serverImage==='different':x.vbiosReferenceMatch===0
  if(!ids.has(r))ids.set(r,r.localPassportId||crypto.randomUUID().replaceAll('-',''))
  const id=verified?receipt:'BB-L-'+ids.get(r).toUpperCase()
  function put(title,value,unit=''){if(Number.isFinite(value)||typeof value==='string'&&value)fields.push([title,fmt(value)+unit])}
  const peak=[sam,r.glSamples||[],r.gpuRestSamples||[]].reduce((max,rows)=>
   rows.reduce((v,row)=>Number.isFinite(row.temp)?Math.max(v,row.temp):v,max),-Infinity)
  const reported=kind==='gpu'?[x.gpuPeakC,x.computePeakC,x.dxPeakC,x.glPeakC,r.gpuTelemetry?.summary?.tempC?.max,r.glTelemetry?.summary?.tempC?.max]:[]
  put('Длительность',r.elapsed+(x.glExtensionSec||0)+(x.gpuRestSec||0),' с')
  put(kind==='ram'?'Пик температуры CPU':'Пик температуры',Math.max(peak,...reported.filter(Number.isFinite)),' °C')
  if(verified)put('Сверка с первым замером',face?.sessionBound===true?'Подтверждена':'Нет подтверждения')
  if(kind==='gpu'){
   if(x.gpuSensorDisagreement>0)put('Расхождения датчиков',x.gpuSensorDisagreement)
   if(!local||local==='vram'){
    put('Сверено VRAM',x.vramCheckedMiB,' МиБ')
    put('Доступно для проверки',x.videoBudgetMiB,' МиБ')
    put('От доступного бюджета',x.vramBudgetCoveragePct,'%')
    put('Всего VRAM',x.vramTotalMiB,' МиБ')
    put('От всей видеопамяти',x.vramCoveragePct,'%')
    if(!local&&Number.isFinite(x.vramWarmCheckedMiB))put('12 шаблонов до / после',x.vramInitialCheckedMiB+' / '+x.vramWarmCheckedMiB,' МиБ')
    if(!local&&Number.isFinite(x.vramWarmRounds))put('Проходы до / после прогрева',x.vramInitialRounds+' / '+x.vramWarmRounds)
    put('Полные проходы',x.vramRounds)
    put('Ошибки VRAM',x.vramErrors)
   }
   for(const [k,label,units] of [['dx12','DirectX 12','пикселей'],['vk','Vulkan','значений'],['rt','DXR','лучей']]){
    if(!(x[k+'Checks']>0))continue
    put(label+' · '+units,x[k+'Checks'])
    put(label+' · ошибки',x[k+'Errors'])
   }
   if(r.facts?.VBIOS)put('VBIOS',r.facts.VBIOS)
   if(r.facts?.['PCI ID'])put('Идентификаторы платы',x.vbiosSubsystemMatch===1?'Сопоставлены':x.vbiosSubsystemMatch===0?'Есть расхождение':'Не подтверждены')
   put('VBIOS · образ',verified&&serverImage==='match'?'Совпадает с эталоном':'Подлинность не подтверждена')
   if(!verified&&x.vbiosReferenceMatch!=null)put('Локальная сверка VBIOS',x.vbiosReferenceMatch===1?'Совпадает с эталоном':'Есть расхождение')
   if(imageDifferent){
    if(verified)put('Серверная сверка VBIOS','Есть расхождение')
    put('Возможная причина','Обновление прошивки')
   }
   if(x.vbiosVersionMatch===0)put('Версии VBIOS','Не совпадают')
   if(!local)put('Изменения настроек','Не проверялись')
   if(!local||local==='dx'||local==='gl'||(local==='auto'||local==='dx12')&&x.dxFrames!=null){
    const api=local==='gl'?'OpenGL':local&&r.graphicsApi==='DirectX 12'?'DirectX 12':'DirectX 11'
    if(x.dxWidth&&x.dxHeight)put('Разрешение',x.dxWidth+' × '+x.dxHeight)
    else if(p.renderWidth)put('Разрешение',p.renderWidth+' × '+p.renderWidth*9/16)
    if(local)put('Средняя загрузка GPU',x.dxLoad,'%')
    put(api+' · пары кадров',x.dxFrames)
    put(api+' · частота',x.sceneFps??x.sceneAvg??x.dxFps,' FPS')
    put(api+' · ошибки',x.dxErrors)
    if(!local){put('OpenGL · пары кадров',x.glFrames);put('OpenGL · ошибки',x.glErrors)}
   }
   if(!local||local==='compute'){
    put('Целочисленные серии',x.integerRuns);put('Ошибки расчётов',x.computeErrors)
    put('Производительность',x.checkedGflops,' Гфлопс')
   }
  }else if(kind==='cpu'){
   const combined=!local||local==='cpu'
   if(local==='benchmark'){
    put('Скорость SHA-256',x.sha256MiBs,' МиБ/с')
   }else{
    if(x.cpuPeakWorkers>0)put('Потоков · пик',x.cpuPeakWorkers)
    else put('Потоки',x.workers)
    put('Активная работа',x.activeSec,' с')
    put('Загрузка на основном этапе',x.stressLoad,'%')
    put('Частота на основном этапе',x.stressMhz,' МГц')
    if(local==='cache'||local==='memory'){
     if(local==='cache'){
      if(x.cpuCacheLevel>0)put('Размер для уровня','L'+x.cpuCacheLevel)
      put('Блок на поток',x.cacheKiBPerWorker,' КиБ')
      if(x.cpuCacheLimited===1)put('Размер блока','Ограничен')
     }
     put('Сверено в буфере',x.cpuBufferCheckedMiB,' МиБ')
     put('Полные сверки',x.cpuBufferSweeps)
    }
    if(combined||local==='cores'){
     if(x.cpuCoreAvailable!=null||x.cpuLogicalTotal>0)put('Проверка по ядрам',CpuView.status(x))
     put('Физические ядра',CpuView.physical(x))
     put('Логические процессоры',CpuView.logical(x))
     put('Ошибки при проверке ядер',x.cpuCoreErrors)
    }
    if(combined||local==='variable'){
     put('Блоки · низкая нагрузка',x.cpuLowBatches)
     put('Блоки · высокая нагрузка',x.cpuHighBatches)
    }
    if((combined||local==='memory')&&x.cpuMixedChecks>0){
     if(local!=='memory')put('CPU и ОЗУ · буфер',x.cpuMixedMiB,' МиБ')
     put('CPU и ОЗУ · сверки',x.cpuMixedChecks)
    }
    if(combined)put('Кэш · режимы',CpuView.levels(x))
    if(p.cpuProfile&&p.cpuProfile!=='auto'){
     const key=({fpu:'cpuFpuChecks',sse2:'cpuSse2Checks',avx:'cpuAvxChecks',avx2:'cpuAvx2Checks',avx512:'cpuAvx512Checks'})[p.cpuProfile]
     put('Сверки '+CpuView.profile(p.cpuProfile),x[key])
    }else if(!['cache','memory','cores'].includes(local)){
     if(x.cpuIntegerChecks>0)put('Целые числа',x.cpuIntegerChecks)
     if(x.cpuFloatChecks>0)put('Расчёты FP32',x.cpuFloatChecks)
     if(x.cpuFp64Checks>0)put('Матрицы FP64',x.cpuFp64Checks)
     put('Инструкции',CpuView.vectors(x))
    }
    if(combined&&x.sha256MiBs>0)put('Скорость SHA-256',x.sha256MiBs,' МиБ/с')
   }
  }else if(kind==='ssd'||kind==='hdd'){
   put('SMART',r.facts?.SMART==='Good'?'Без предупреждений':r.facts?.SMART||'Нет данных')
   put('Серийный номер',x.smartBinding===2?'Сверен с диском':'Не подтверждён')
   put('Прошивка',r.facts?.['Прошивка'])
   put('Наработка',x.powerOnHours,' ч');put('Включения',x.powerCycles)
   if(kind==='ssd'){
    if(Number.isFinite(x.percentageUsed))put('Израсходовано по SMART',x.percentageUsed,'%')
    else if(Number.isFinite(x.ataLifeRemainingPct))put(x.ataKingstonE7===1?'Остаток по SMART E7':'Остаток по SMART',x.ataLifeRemainingPct,'%')
    else put('Ресурс SSD','Нет данных')
    put('Записано за срок службы',x.hostWritesGiB,' ГиБ')
    put('Ошибки носителя',x.mediaErrors??'Нет данных')
   }else{
    put('Переназначено',x.reallocated??'Нет данных')
    put('Нестабильные секторы',x.pending??'Нет данных')
    put('Неисправимые ошибки',x.uncorrectable??'Нет данных')
   }
   put('Новые ошибки SATA',x.sataCrcRawDelta)
   if(x.readOps>0){
    put('Без повторов',x.readUniqueMiB,' МиБ')
    if(Number.isFinite(x.readCoveragePct))put('Покрытие диска',x.readCoveragePct.toLocaleString('ru-RU',{maximumFractionDigits:6})+'%')
    put('Скорость без пауз',x.sampleReadMiBs??x.extendedReadMiBs,' МиБ/с')
    put('С учётом пауз',x.readWallMiBs,' МиБ/с')
    put('Задержка p99',x.readP99Ms,' мс');put('Пик задержки',x.readMaxMs,' мс')
    put('Запросы от 250 мс',x.slowReads);put('Ошибки чтения',x.readErrors)
    put('Весь диапазон',x.extendedComplete===1&&x.readCoveragePct===100?'Прочитан':'Не проверен')
   }else put('Чтение поверхности','Не проверено')
   put('4 КиБ · операций/с',x.disk4kIOPS??(x.readBlockKiB===4?x.readIOPS:undefined))
   put('4 КиБ · задержка p99',x.disk4kP99Ms,' мс')
   if(x.fileCheckedMiB>0)put('Сверено в файле',x.fileCheckedMiB,' МиБ')
   else put('Запись','Не проверена')
  }else if(kind==='ram'){
   if(x.ramProof===1){
    if(x.ramEngine===2){
     put('Режим',p.ramAutoTime?'По объёму':local?'По времени':'Полный профиль')
     put('Потоков · пик',x.ramWorkers)
    }
    put('Сверено ОЗУ',x.ramCheckedMiB,' МиБ')
    put('Свободно на старте',x.availableRamMiB,' МиБ')
    put('От свободной ОЗУ',x.ramCoveragePct,'%')
    put('Цель проверки',x.ramTargetMiB,' МиБ')
    put('Запас ОЗУ на старте',x.ramReserveMiB,' МиБ')
    put('Прежний расчёт объёма',x.ramLegacyMiB,' МиБ')
    if(x.ramPatterns>0)put('Сверено шаблонов',fmt(x.ramCompletedPatterns||0)+' из '+fmt(x.ramPatterns))
    if(p.ramPattern)put('Набор',({4:'Псевдослучайный',6:'Бегущий бит',8:'Адресный'})[p.ramPattern])
    if(x.ramEngine===2){
     if(RamView.controller(x))put('Смешанный доступ',x.ramControllerMiB,' МиБ')
     if(RamView.retention(x))put(Number.isFinite(x.ramHoldSec)?'После паузы '+fmt(x.ramHoldSec)+' с':'После паузы',x.ramRetentionMiB,' МиБ')
     put('Коррекция по SMBIOS',RamView.ecc(x.ramEccMode))
     if(RamView.hasEvents(x)){
      put('WHEA · исправлено',x.ramWheaCorrected)
      put('WHEA · не исправлено',x.ramWheaUncorrected)
     }else put('События памяти WHEA','Нет данных')
    }
   }else put('Буфер ОЗУ',x.bufferMiB,' МиБ')
   put('Проходы',r.passes);put('Ошибки',x.ramErrors)
  }else if(kind==='mb'){
   put('BIOS',r.facts?.BIOS);put('Устройства',r.facts?.['Опрошено устройств PnP']);put('Опросы устройств',x.boardPnpScans)
   BoardView.passport(r,put)
  }
  // Keep the scope of the result visible even in a detached PNG.
  const missing=new Set((r.missing||[]).filter(s=>s!=='Полный цикл выбранного профиля'))
  const known={'Hotspot':'Hotspot','Температура видеопамяти':'Температура VRAM','Обороты вентиляторов':'Обороты вентиляторов','Энергопотребление':'Энергопотребление','Прямые флаги троттлинга':'Флаги троттлинга','Серийный номер накопителя':'Идентификатор диска','Уникальный идентификатор экземпляра':'Идентификатор карты','Температура':'Температура','Мощность':'Мощность','Тактовая частота':'Частота','Датчики температуры ОЗУ':'Температура ОЗУ'}
  for(const s of missing)if(Object.hasOwn(known,s)&&!fields.some(f=>f[0]===known[s]))put(known[s],'Нет данных')
  if(missing.size)put('Ограничения отчёта',missing.size)
  const shortfall=kind==='ram'?x.ramProof===1&&x.ramCheckedMiB<x.ramTargetMiB:x.vramTargetReached===0&&(!local||local==='vram')
  const note=r.errors?'Обнаружены ошибки · '+r.errors:incomplete?'Цикл не завершён':
   kind==='mb'&&x.mbPortFailed>0?'Пользователь отметил неисправность разъёма':
   kind==='mb'&&x.mbPnpAdvisories>0?'Есть замечания к периферии или драйверам':
   kind==='mb'&&x.pnpGroupErrors===0?'Ошибок групп контроллеров Windows не выявлено':
   kind==='gpu'&&imageDifferent?'Образ VBIOS отличается. Уточните версию прошивки':
   kind==='gpu'&&x.gpuSensorDisagreement>0?'Есть расхождения показаний датчиков':
   (kind==='ssd'||kind==='hdd')&&x.slowReads>0?'Во время чтения были задержки от 250 мс':
   scopeOnly(r)?(p.level===3?'Ошибок чтения нет · запись не проверялась':'На проверенных участках ошибок чтения нет'):
   kind==='cpu'&&x.cpuCoreAvailable!=null&&!CpuView.complete(x)?'Не все ядра проверены отдельно':
   kind==='ram'&&(x.ramWheaCorrected>0||x.ramWheaUncorrected>0)?'Windows зафиксировала ошибки памяти':shortfall?'Проверена часть объёма':['warning','review'].includes(r.severity)?'Есть замечания':'Ошибок не обнаружено'
  const stamp=new Date(face?.finished??r.finished??Date.now())
  const code=face?.code||(verified?receipt:(kind||'BB').toUpperCase()+'-'+stamp.getUTCFullYear()+'-L'+ids.get(r).slice(0,12).toUpperCase())
  return {id,code,verified,face,fields,model:r.model||'ByteBridge',label,note,
   date:Number.isFinite(+stamp)?stamp.toLocaleString('ru-RU',{dateStyle:'medium',timeStyle:'short',timeZone:'Europe/Moscow'})+' МСК':'',
   status:verified?'Проверка для продажи':r.fromListing?'Проверка из объявления':'Самостоятельная проверка'}
 }
 // Same 360px face, 17px inset, type and two palettes as the marketplace PassportFace.
 // Keep individual measurements readable as label/value pairs. Only signed jobs carry a score.
 async function draw(canvas,d,dark=document.documentElement.classList.contains('dark')){
  await Promise.all(['400 62.4px Anton','500 33.15px "Pixelify Sans"','800 12px Manrope'].map(font=>document.fonts.load(font).catch(()=>{})))
  const ink=dark?'#f8f1e7':'#001f27',bg=dark?'#0b0b0b':'#1f73c2',value=dark?ink:'#ffffff'
  const border=dark?'#f8f1e745':'#001f2760',hair=dark?border:'#001f2750'
  const face=d.face,rated=!!face&&Number.isInteger(face.score)&&face.score>=0&&face.score<=100&&face.grade
  const bottom=259+d.fields.length*29+(rated?42:0),height=bottom+50
  canvas.width=366*3;canvas.height=(height+12)*3
  const ctx=canvas.getContext('2d')
  ctx.scale(3,3);ctx.translate(3,2)
  function box(x,y,w,h,r,fill,stroke,line=1){
   ctx.beginPath();ctx.roundRect(x,y,w,h,r)
   if(fill){ctx.fillStyle=fill;ctx.fill()}
   if(stroke){ctx.lineWidth=line;ctx.strokeStyle=stroke;ctx.stroke()}
  }
  function text(t,x,y,size,colour=ink,width=322,font='800 '+size+'px Manrope',spacing=0,right=false){
   ctx.fillStyle=colour;ctx.font=font;ctx.textAlign=right?'right':'left';ctx.letterSpacing=spacing+'px'
   ctx.fillText(String(t),x,y,width)
  }
  function star(x,y){
   ctx.beginPath()
   for(let i=0;i<10;i++){
    const a=i*Math.PI/5-Math.PI/2,r=i%2?3.5:6.7
    ctx.lineTo(x+r*Math.cos(a),y+r*Math.sin(a))
   }
   ctx.closePath();ctx.lineJoin='round';ctx.strokeStyle=ctx.fillStyle=value;ctx.lineWidth=1.5;ctx.fill();ctx.stroke()
  }
  box(dark?4:3,8,dark?352:354,height-(dark?8:6),15,ink)
  box(1,1,358,height-2,17,bg,ink,2)
  text('BYTEBRIDGE / DEVICE IDENTITY',19,35,10,ink,195,'800 10px Manrope',1)
  box(252,20,89,22,9,null,border)
  text(d.verified?'Подписан':'Локальный',265,35,10,ink,68)
  text('HARDWARE',19,111,62.4,ink,319,'400 62.4px Anton',-1.56)
  text('Passport',148,138,33.15,ink,193,'500 33.15px "Pixelify Sans"',-1.989)
  text(d.code,19,169,10,ink,161,'500 11px monospace')
  text(d.date,341,169,10,ink,151,'800 10px Manrope',0,true)
  box(19.5,182.5,321,69,12,null,border)
  if(rated){
   text('КЛАСС СОСТОЯНИЯ',33,202,10,ink,101)
   text('БАЛЛ ТЕСТА',145,202,10,ink,65)
   text('ОЦЕНКА СОСТОЯНИЯ',223,202,10,ink,106)
   text(face.grade,33,240,34,value,94)
   text(face.score,145,240,34,value,37,'800 34px Manrope',-2)
   text('/100',183,240,13,value,33)
   for(let i=0;i<face.stars&&i<5;i++)star(231+i*16,226)
   text(d.model,19,273,14,value)
   text(d.label,19,291,11)
  }else{
   text(d.status.toUpperCase(),32,200,10,ink,295)
   text(d.model,32,224,18,value,295)
   text(d.label,32,242,11,ink,295)
  }
  const top=rated?301:259
  d.fields.forEach(([key,v],i)=>{
   const y=top+i*29
   text(key.toUpperCase(),19,y+18,10,ink,182,'800 10px Manrope',-.25)
   text(v,341,y+19,13,value,134,'800 13px Manrope',-.15,true)
   ctx.fillStyle=hair;ctx.fillRect(19,y+28,322,1)
  })
  text(d.note,19,bottom+18,11,ink)
  text(d.verified?'Проверка для продажи · Подпись сервера':'Локальный результат · Без подтверждения сервера',19,bottom+33,10,ink)
 }
 return {data,draw,scopeOnly}
})()
