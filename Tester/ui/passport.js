// The image is made locally. No upload, credentials, device IDs or raw logs.
const PassportView=(()=>{
 const ids=new WeakMap()
 const fmt=n=>typeof n==='number'?n.toLocaleString('ru-RU',{maximumFractionDigits:2}):String(n)
 function data(r,label,receipt){
  const p=r.plan||{},x=r.results||{},sam=r.samples||[],kind=p.kind
  const local=p.localGpu||p.cpuWork||p.localTask,fields=[]
  const verified=!!receipt&&r.state==='completed'&&!local&&r.errors===0
  if(!ids.has(r))ids.set(r,r.localPassportId||crypto.randomUUID().replaceAll('-',''))
  const id=verified?receipt:'BB-L-'+ids.get(r).toUpperCase()
  function put(title,value,unit=''){if(Number.isFinite(value)||typeof value==='string'&&value)fields.push([title,fmt(value)+unit])}
  const peak=[sam,r.glSamples||[],r.gpuRestSamples||[]].reduce((max,rows)=>
   rows.reduce((v,row)=>Number.isFinite(row.temp)?Math.max(v,row.temp):v,max),-Infinity)
  const reported=kind==='gpu'?[x.gpuPeakC,x.computePeakC,x.dxPeakC,x.glPeakC,r.gpuTelemetry?.summary?.tempC?.max,r.glTelemetry?.summary?.tempC?.max]:[]
  put('Длительность',r.elapsed+(x.glExtensionSec||0)+(x.gpuRestSec||0),' с')
  put('Пик температуры',Math.max(peak,...reported.filter(Number.isFinite)),' °C')
  if(kind==='gpu'){
   if(!local||local==='vram'){
    put('Сверено VRAM',x.vramCheckedMiB,' МиБ')
    put('Доступно для проверки',x.videoBudgetMiB,' МиБ')
    put('От доступного бюджета',x.vramBudgetCoveragePct,'%')
    put('Всего VRAM',x.vramTotalMiB,' МиБ')
    put('От всей видеопамяти',x.vramCoveragePct,'%')
    if(!local&&Number.isFinite(x.vramWarmRounds))put('Проходы до / после прогрева',x.vramInitialRounds+' / '+x.vramWarmRounds)
    put('Полные проходы',x.vramRounds)
    put('Ошибки VRAM',x.vramErrors)
   }
   if(!local||local==='dx'||local==='gl'){
    const api=local==='gl'?'OpenGL':'DirectX 11'
    if(x.dxWidth&&x.dxHeight)put('Разрешение',x.dxWidth+' × '+x.dxHeight)
    else if(p.renderWidth)put('Разрешение',p.renderWidth+' × '+p.renderWidth*9/16)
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
   put('Потоки',x.workers);put('Активная работа',x.activeSec,' с')
   put('Загрузка на основном этапе',x.stressLoad,'%')
   put('Частота на основном этапе',x.stressMhz,' МГц')
   if(local==='cache'||local==='memory'){put('Буфер',x.cpuBufferCheckedMiB,' МиБ');put('Полные сверки',x.cpuBufferSweeps)}
   else if(p.cpuProfile&&p.cpuProfile!=='auto')put('Сверки '+p.cpuProfile.toUpperCase(),x[({fpu:'cpuFpuChecks',avx:'cpuAvxChecks',avx2:'cpuAvx2Checks',avx512:'cpuAvx512Checks'})[p.cpuProfile]])
   else{put('Целые числа',x.cpuIntegerChecks);put('Матрицы FP64',x.cpuFp64Checks)}
  }else if(kind==='ssd'||kind==='hdd'){
   put('SMART',r.facts?.SMART);put('Наработка',x.powerOnHours,' ч');put('Прочитано',x.sampleMiB??x.extendedMiB,' МиБ')
   put('Задержка p95',x.readP95Ms,' мс');put('Ошибки чтения',x.readErrors)
  }else if(kind==='ram'){
   put('Буфер ОЗУ',x.bufferMiB,' МиБ');put('Проходы',r.passes);put('Ошибки',x.ramErrors)
  }else if(kind==='mb'){
   put('BIOS',r.facts?.BIOS);put('Устройства',r.facts?.['Опрошено устройств PnP']);put('Опросы устройств',x.boardPnpScans)
  }
  const shortfall=x.vramTargetReached===0&&(!local||local==='vram')
  const note=r.errors?'Обнаружены ошибки · '+r.errors:shortfall?'Проверена часть объёма':['warning','review'].includes(r.severity)?'Есть замечания':'Ошибок не обнаружено'
  const face=verified?r.passportFace:null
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
 return {data,draw}
})()
