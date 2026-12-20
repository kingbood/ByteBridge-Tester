'use strict'
const $=id=>document.getElementById(id),host=window.chrome?.webview
const send=(action,fields={})=>host?.postMessage({action,...fields})
const display=x=>Number.isFinite(x)?x.toLocaleString('ru-RU',{maximumFractionDigits:1}):'—'
const time=x=>[Math.floor(x/60),Math.floor(x%60)].map(n=>String(n).padStart(2,'0')).join(':')
const text=(id,value)=>{$(id).textContent=value}
const canvas=$('dxLive')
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
 $('update').disabled=$('start').disabled=$('size').disabled=on||!initialized
}
function reset(){
 busy=false;generation++;phase=''
 FlowHUD.clear(canvas);canvas.hidden=true;$('cover').hidden=false
 $('choices').replaceChildren();$('stop').hidden=true;$('start').hidden=false;lock(false)
}
function cancel(){
 if(!busy)return
 send('cancel');text('status','Останавливаем…')
}
$('start').onclick=()=>$('consent').showModal()
$('back').onclick=()=>$('consent').close()
$('go').onclick=()=>{
 $('consent').close()
 if(!initialized||busy)return
 width=+$('size').value;generation++;busy=true;lock(true)
 $('stop').hidden=false;$('start').hidden=$('save').hidden=true
 $('meter').value=0;text('values','');text('percent','');text('sceneInfo','10:00 + прогрев')
 text('status','Определяем видеокарту и проверяем датчики…')
 send('start',{plan:{kind:'gpu',seconds:600,level:1,flow99:true,gpuMode:1,renderWidth:width},flowConsent:true,consent:true,share:false})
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
 case 'pick':
  text('status','Выберите видеокарту')
  $('choices').replaceChildren(...m.names.map((name,index)=>{
   const button=document.createElement('button');button.textContent=name
   button.onclick=()=>{$('choices').replaceChildren();send('choose',{index})}
   return button
  }));break
 case 'identified':text('model',m.model);break
 case 'preview':return preview(m.png)
 case 'flowClose':FlowHUD.nativeExit();break
 case 'sample':{
  const s=m.sample,v=m.counters||{}
  if(!busy||!['render','gpuWarmup'].includes(s.phase))break
  phase=s.phase
  const warm=phase==='gpuWarmup',elapsed=warm?0:Math.min(600,Math.max(0,s.sec-(v.dxWarmupSec||0)))
  $('meter').value=elapsed;text('percent',Math.floor(elapsed/6)+'%')
  text('sceneInfo',warm?'Прогрев · '+time(s.sec):time(elapsed)+' / 10:00')
  text('status',v.gpuReconciling?'Сверяем показания температуры · нагрузка снята':v.gpuVerifyingRise?'Проверяем скачок температуры':v.gpuResting?'Пауза охлаждения':warm?'Подбор нагрузки':'Стресс-тест DirectX 11')
  text('values','GPU '+display(s.load)+'% · '+display(s.temp)+' °C · '+display(v.sceneFps)+' FPS')
  FlowHUD.sample(canvas,s,v,width,$('model').textContent);break
 }
 case 'done':{
  reset();$('save').hidden=false
  const r=m.report,x=r.results||{},ok=r.state==='diagnostic'&&!x.gpuResting&&x.dx99LongestSec===600&&x.dxObservedSec===600&&x.dxErrors===0
  text('status',x.dxFinishedOnHold&&r.reason?r.reason:r.state==='diagnostic'?(ok?'99–100% удерживались все 10 минут по замерам.':'10 минут подряд при 99–100% не подтверждены.'):r.reason)
  text('values','Средняя загрузка '+display(x.dxLoad)+'% · пик '+display(x.dxLoadPeak)+'%\n99–100% подряд · '+time(x.dx99LongestSec||0)+' из 10:00\nСверено пар · '+display(x.dxFrames)+' · ошибок '+display(x.dxErrors))
  if(x.renderWallSec>0&&Number.isFinite(x.dxNoWorkSleepSec)){
   const share=100*x.dxNoWorkSleepSec/x.renderWallSec
   const percent=share>0&&share<.01?'<0,01':share.toFixed(2).replace('.',',')
   $('values').textContent+='\nПаузы с пустой очередью · '+percent+'%'+
    '\nРегулятор · '+display(x.dxBudgetSleepSec)+' с · защита · '+display(x.dxProtectSleepSec)+' с'+
    '\nОжидание сверки · '+display(x.dxVerifierSleepSec)+' с'
  }
  break
 }
 case 'cancelled':reset();text('status','Проверка отменена');break
 case 'problem':reset();text('status',m.reason);break
 }
}
sky()
host?.addEventListener('message',e=>receive(e.data))
send('ready')
