'use strict'
const $=id=>document.getElementById(id),host=window.chrome?.webview
const send=(action,fields={})=>host?.postMessage({action,...fields})
const display=x=>Number.isFinite(x)?x.toLocaleString('ru-RU',{maximumFractionDigits:1}):'—'
const time=x=>[Math.floor(x/60),Math.floor(x%60)].map(n=>String(n).padStart(2,'0')).join(':')
const text=(id,value)=>{$(id).textContent=value}
const canvas=$('dxLive')
const duration=$('meter').max
let api='DirectX 11',singleApi=''
const passTitle=()=>singleApi||((api==='OpenGL'?'Этап 4/7 — ':'Этап 3/7 — ')+api)
function configure(){
 const selected=$('apiChoice').value
 text('start',selected?'Запустить '+selected:'Начать проверку')
 text('runLength',selected?selected+' · 10 минут':'Два замера по 10 минут')
 if($('save').hidden)text('sceneInfo',selected?'10:00 + прогрев':'2 × 10:00 + прогрев')
}
$('apiChoice').onchange=configure
let generation=0,busy=false,initialized=false,phase='',width=1920
function sky(){
 const dark=document.documentElement.classList.contains('dark')
 text('theme',dark?'☀':'☾')
 window.hardwareParticleSky($('sky'),dark)
}
$('theme').onclick=()=>{
 const dark=document.documentElement.classList.toggle('dark')
 localStorage.setItem('bb.tester.theme',dark?'dark':'light')
 sky()
}
function lock(on){
 $('update').disabled=$('start').disabled=$('size').disabled=$('apiChoice').disabled=on||!initialized
}
function idleWarning(show){
 for(const id of ['idleWarning','flowIdleWarning']){
  $(id).hidden=!show
  if(show)text(id,'Windows не приняла запрос тестера. Экран может погаснуть или компьютер может перейти в сон.')
 }
}
function reset(){
 idleWarning(false)
 busy=false;generation++;phase=''
 FlowHUD.clear(canvas);canvas.hidden=true;$('cover').hidden=false
 $('choices').replaceChildren();$('stop').hidden=true;$('start').hidden=false;lock(false)
}
function cancel(){
 if(!busy)return
 send('cancel');text('status','Останавливаем…')
}
$('start').onclick=()=>{
 $('consent').showModal()
 $('back').focus()
}
$('back').onclick=()=>$('consent').close()
$('go').onclick=()=>{
 if(!initialized||busy||!$('consent').open)return
 $('consent').close()
 singleApi=$('apiChoice').value;api=singleApi||'DirectX 11'
 $('steps').replaceChildren(...(singleApi?[api]:['DirectX 11','OpenGL']).map((item,index)=>{
  const row=document.createElement('div')
  row.textContent=(singleApi?'':'0'+(index+3)+'　')+item+' · 10 мин'
  return row
 }))
 width=+$('size').value;generation++;busy=true;lock(true)
 $('stop').hidden=false;$('start').hidden=$('save').hidden=true
 $('meter').hidden=$('steps').hidden=false
 $('meter').value=0;text('values','');text('percent','');text('sceneInfo',passTitle()+' · 10:00')
 text('model','Проверка видеокарты')
 text('status','Определяем видеокарту и проверяем датчики…')
 $('cover').hidden=true
 canvas.hidden=false
 FlowHUD.prepare(canvas,width,api)
 send('start',{plan:{kind:'gpu',seconds:duration,flowTenMinutes:true,level:1,flow99:true,gpuMode:1,renderWidth:width,...(singleApi?{singleApi}:{})},flowConsent:true,consent:true,share:false})
}
$('save').onclick=()=>send('save')
$('stop').onclick=cancel
$('update').onclick=()=>{lock(true);text('status','Проверяем обновления…');send('updateCheck',{automatic:true})}
async function preview(png){
 const token=generation
 let image
 try{
  if(!busy||document.hidden||!png)return
  const bytes=Uint8Array.from(atob(png),c=>c.charCodeAt(0))
  image=await createImageBitmap(new Blob([bytes],{type:'image/png'}))
  if(token!==generation||!busy||!phase)return
  if(canvas.width!==image.width||canvas.height!==image.height){canvas.width=image.width;canvas.height=image.height}
  const ctx=canvas.getContext('2d')
  // Replace transparent pixels too. Otherwise the moving ring paints a trail.
  ctx.clearRect(0,0,canvas.width,canvas.height)
  ctx.drawImage(image,0,0)
  canvas.classList.remove('openingRing')
  $('cover').hidden=true;canvas.hidden=false;FlowHUD.frame(canvas)
 }catch{ /* Preview delivery is independent from pixel verification. */ }
 finally{image?.close();send('previewRead')}
}
function receive(m){
 switch(m.type){
 case 'init':
  initialized=true;lock(false);text('build','BETA '+m.build);text('status',m.updateStatus||'Готово к запуску');break
 case 'updating':lock(true);text('status','Обновляем бета-версию · '+m.percent+'%');break
 case 'offer':send('updateChoice',{accept:confirm('Установить бета-версию '+m.version+'?\n'+m.notes)});break
 case 'updateEnd':lock(false);text('status',m.status);break
 case 'awakeUnavailable':if(busy)idleWarning(true);break
 case 'pick':
  text('status','Выберите видеокарту')
  $('choices').replaceChildren(...m.names.map((name,index)=>{
   const button=document.createElement('button');button.textContent=name
   button.onclick=()=>{
    $('choices').replaceChildren()
    text('status','Проверяем датчики…')
    FlowHUD.preflight()
    send('choose',{index})
   }
   return button
  }))
  FlowHUD.preflight();break
 case 'identified':text('model',m.model);FlowHUD.preflight();break
 case 'nextApi':
  api='OpenGL';phase='';generation++
  $('meter').value=0;text('sceneInfo',passTitle()+' · 10:00');text('percent','')
  text('status','DirectX 11 завершён. Подготовка OpenGL…');text('values','')
  FlowHUD.handoff($('status').textContent);break
 case 'memoryWait':
  text('status','Перед запуском OpenGL ждём освобождения памяти…')
  text('values','Свободно ОЗУ '+display(m.ram)+' МиБ · запас Windows '+display(m.commit)+
   ' МиБ · нужно '+display(m.required)+' МиБ · '+time(m.sec)+' / '+time(m.limit))
  FlowHUD.handoff($('status').textContent+' '+$('values').textContent)
  break
 case 'postCheck':
  text('status','Сверяем температуру после DirectX · '+display(m.temp)+' °C. Нагрузка снята.');break
 case 'preview':return preview(m.png)
 case 'flowReady':if(busy)FlowHUD.ready();break
 case 'flowClose':FlowHUD.nativeExit();break
 case 'sample':{
  const s=m.sample,v=m.counters||{}
  if(!busy||!['render','gpuWarmup'].includes(s.phase))break
  phase=s.phase
  const live=api==='OpenGL'?{...v,glEngine:1}:v
  const warm=phase==='gpuWarmup',elapsed=warm?0:Math.min(duration,Math.max(0,s.sec-(v.dxWarmupSec||0)))
  $('meter').value=elapsed;text('percent',Math.floor(elapsed*100/duration)+'%')
  const probe=warm&&v.glProbeSec>0
  text('sceneInfo',passTitle()+' · '+(warm?(probe?'Стабильность ':'Прогрев ')+time(s.sec):time(elapsed)+' / 10:00'))
  text('status',probe?FlowHUD.probeStatus(s,v):FlowHUD.fullMeasurement(s,v)?FlowHUD.dispatchStatus(s,v):v.dxTaperNow?'Плавно снижаем нагрузку · проверяем температуру':v.dxCheckingRestart?'Нагрузка снята · ждём стабильной температуры':v.gpuReconciling?'Сверяем показания температуры · нагрузка снята':v.gpuVerifyingRise?'Проверяем скачок температуры':v.gpuResting?'Пауза охлаждения':warm?(v.dxGovernorVersion===20?'Прогрев GPU':'Подбор нагрузки'):FlowHUD.dispatchStatus(s,v)||'Стресс-тест '+api)
  text('values','GPU '+display(s.load)+'% · '+display(s.temp)+' °C · '+display(v.sceneFps)+' FPS')
  FlowHUD.sample(canvas,s,live,width,$('model').textContent);break
 }
 case 'done':{
  reset();$('save').hidden=false
  const first=m.report,second=first.openGl
  text('sceneInfo','Итоги проверки');text('percent','')
  $('meter').hidden=$('steps').hidden=true
  const summary=(name,r)=>{
   const x=r.results||{}
   const total=r.plan?.seconds===120?120:duration
   const label=total===120?'2 минуты':'10 минут'
   if(x.dxFullQueue===1)name+=' · Полная подача (эксперимент)'
   const target95=x.dxTargetMin===95||Number.isFinite(x.dx95Sec)||Number.isFinite(x.dx95LongestSec)
   const target=target95?'95–100%':'99–100%'
   const complete=r.severity!=='critical'&&r.state==='diagnostic'&&x.dxPairsVerified===1&&x.dxErrors===0&&(r.errors??0)===0&&(x.renderSec??x.renderWallSec)>=total
   const sustained=target95?x.dx95LongestSec===total&&x.dx95Sec===total:x.dx99LongestSec===total
   const goal=complete&&sustained&&x.dxObservedSec===total&&!x.gpuResting&&!x.dxFinishedOnHold
   const full99=goal&&x.glProbePassed===1&&x.dx99Sec===total&&x.dx99LongestSec===total
   const status=full99?'99–100% все '+label:goal?target+' все '+label:r.severity==='critical'&&r.state==='diagnostic'?'Зафиксировано системное событие. Проверьте отчёт.':r.state==='diagnostic'?label+' при '+target+' не подтверждены':r.reason||'Не завершено'
   if(x.glProbeSec>0&&x.glProbePassed!==1)
    return name+' · проверка стабильности остановлена. Основной замер не начался.\n'+(r.reason||'Не удалось подтвердить стабильность OpenGL.')
   if(!x.renderWallSec&&x.dxWarmupSec>0)return name+' · прогрев остановлен через '+display(x.dxWarmupSec)+' с. Основной замер не начался.\n'+status
   if(!x.renderWallSec)return name+' · '+status
   const seconds=value=>Number.isFinite(value)?value.toLocaleString('ru-RU',{maximumFractionDigits:2})+' с':'—'
   const paused=100*x.dxNoWorkSleepSec/x.renderWallSec
   // Permission durations and time spent waiting with no outstanding work
   // may overlap. Never add either to the measured load or to each other.
   const continuous=[17,18,19,20].includes(x.dxGovernorVersion)
   const grants=continuous
    ? '\nПодача без ограничений '+seconds(x.dxUnpacedSec)+
      '\nЗащита · снижение '+seconds(x.dxSafetyLimitedSec)+' · пауза '+seconds(x.dxSafetyHeldSec)
    : ''
   const waits=!Number.isFinite(paused)?'':continuous
    ? '\nОжидание с пустой очередью '+seconds(x.dxNoWorkSleepSec)+' ('+paused.toFixed(2).replace('.',',')+'%)'
    : '\nПаузы тестера '+paused.toFixed(2).replace('.',',')+'% · ограничение '+seconds(x.dxBudgetSleepSec)+' · защита '+seconds(x.dxProtectSleepSec)+(x.dxVerifierSleepSec>0?' · сверка '+seconds(x.dxVerifierSleepSec):'')
   const band=(low,longest,total)=>'\n'+low+'–100% подряд '+seconds(longest)+' · всего '+seconds(total)
   return name+' · '+status+'\nСредняя '+display(x.dxLoad)+'% · пик '+display(x.dxLoadPeak)+'%'+
    (target95?band(95,x.dx95LongestSec,x.dx95Sec):'')+band(99,x.dx99LongestSec,x.dx99Sec)+
    (target95&&x.dxObservedSec!==total?'\nС данными о загрузке '+seconds(x.dxObservedSec)+' из '+total+' с':'')+
    '\nСверено пар '+display(x.dxFrames)+' · ошибок '+display(x.dxFrames>0||x.dxErrors>0?x.dxErrors:null)+
    grants+waits+
    (x.dxSensorWaits>0?'\nОжидание свежих данных GPU · '+Math.ceil(x.dxSensorWaitSec*1000)+' мс. Непрерывная серия прервана.':'')+
    (Number.isFinite(x.handoffSec)?'\nПереход к OpenGL '+seconds(x.handoffSec)+(x.glProbeSec?' · на входе ':' · до прогрева ')+display(x.handoffStartC)+' °C · ожидание защиты '+seconds(x.handoffWaitSec):'')+
    (x.glProbePassed===1?'\nПроверка стабильности OpenGL · '+seconds(x.dxWarmupSec)+' · вне замера':'')+
    (Number.isFinite(x.cooldownIdleDeltaC)?'\nДо прогрева · DirectX '+display(x.cooldownReferenceC)+' °C · OpenGL '+display(x.idleC)+' °C'+
      (x.cooldownMismatch?' · условия старта различались':''):'')
  }
  if(!second&&first.results?.dxWarmupSec>0&&!first.results?.renderWallSec&&first.state!=='diagnostic'){
   const name=first.graphicsApi||singleApi||'DirectX 11'
   text('status','Прогрев остановлен')
   text('values',summary(name,first)+(singleApi?'':'\nOpenGL не запускался.'))
   break
  }
  const onHold=r=>r?.state==='incomplete'&&r.results?.dxFinishedOnHold===1&&r.results?.dxPairsVerified===1&&r.results?.dxErrors===0&&r.results?.renderSec>=(r.plan?.seconds===120?120:duration)
  if(singleApi){
   const name=first.graphicsApi||singleApi
   text('status',name+(onHold(first)?' · время истекло во время защитной паузы':first.state==='diagnostic'&&first.severity!=='critical'?' · замер завершён':' · замер не завершён'))
   text('values',summary(name,first))
   break
  }
  if(second?.results?.glProbeSec>0&&second.state!=='diagnostic'&&second.reason)
   text('status',second.reason.includes('OpenGL')?second.reason:'OpenGL · '+second.reason)
  else text('status',onHold(second)?'OpenGL · время истекло во время защитной паузы':second?.state==='diagnostic'?(first.state==='diagnostic'?'Оба замера завершены':'DirectX завершился на паузе · OpenGL завершён'):second?'OpenGL не завершён':first.state!=='diagnostic'?'DirectX 11 · замер не завершён':'Второй замер не выполнен')
  text('values',summary('DirectX 11',first)+'\n\n'+(second?summary('OpenGL',second):m.secondError||'OpenGL не запущен.'))
  break
 }
 case 'cancelled':reset();text('status','Проверка отменена');break
 case 'problem':reset();text('status',m.reason);break
 }
}
sky()
host?.addEventListener('message',e=>receive(e.data))
send('ready')
