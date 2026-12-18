;(()=>{
 const names={mb:'Материнская плата',ssd:'SSD',hdd:'HDD',cpu:'Процессор',ram:'Оперативная память',gpu:'Видеокарта'}
 const panel=document.createElement('dialog')
 panel.id='nb'
 panel.innerHTML=`<header><h2>Проверка ноутбука</h2><button id="nbClose">Закрыть</button></header>
 <section><div><h3 id="nbName"></h3><canvas id="nbView" aria-label="Вращайте корпус мышью или пальцем"></canvas><select id="nbAngle" aria-label="Ракурс"><option value="front">Общий вид</option><option value="keys">Клавиатура</option><option value="lid">Крышка</option><option value="left">Левый торец</option><option value="right">Правый торец</option></select>
 <label>Корпус для просмотра<select id="nbCase"><option value="">Выберите модель</option></select></label>
 <small>Вращайте мышью, приближайте колесом. Выбор корпуса не меняет паспорт.</small>
 <p id="nbPower"></p><ol id="nbSteps"></ol></div>
 <div><fieldset id="nbSetup">
 <label>Уровень<select id="nbLevel"><option value="1">Basic</option><option value="2" selected>Standard</option></select></label>
 <label>Накопители<select id="nbDisk"><option value="ssd">SSD</option><option value="hdd">HDD</option><option value="both">SSD и HDD</option></select></label>
 <p id="nbTime"></p><details open><summary>Осмотр продавцом</summary><div id="nbChecks"></div></details>
 <p>Поставьте ноутбук на твёрдую поверхность. При вздутии батареи, запахе гари или повреждении питания тест запускать нельзя. Оставайтесь рядом.</p>
 <label><input id="nbConsent" type="checkbox"> Питание от сети подключено, осмотр выполнен. Согласен на нагрузку и передачу отчёта в открытый черновик, если проверка запущена с сайта.</label>
 <small id="nbPrivacy" hidden>Для сверки сайт получает отпечаток этого экземпляра для объявления. UUID и серийные номера остаются на компьютере.</small>
 <button id="nbCompare" hidden>Сверить экземпляр без нагрузки</button>
 <button id="nbStart">Начать проверку</button></fieldset>
 <p id="nbStatus" role="status"></p><div id="nbPick"></div><button hidden id="nbStop">Остановить</button><button hidden id="nbSave">Сохранить JSON</button></div></section>`
 document.body.append(panel)
 const {models,identify,viewer}=Laptop3D
 let render,running=false,sequence=[],i=0
 const fields={charger:'Зарядка',screen:'Экран',keyboard:'Клавиши',touchpad:'Тачпад',camera:'Камера',mic:'Микрофон',speakers:'Динамики',ports:'Разъёмы',wifi:'Wi-Fi',bluetooth:'Bluetooth',hinges:'Петли'}
 for(const [k,v] of Object.entries(fields))$('nbChecks').insertAdjacentHTML('beforeend',`<label>${v}<select id="nb-${k}"><option value="unknown">Не проверено</option><option value="ok">Работает</option><option value="issue">Есть проблема</option></select></label>`)
 models.forEach((m,i)=>$('nbCase').add(new Option(m.maker.toUpperCase()+' '+m.name,i)))
 const status=t=>$('nbStatus').textContent=t
 $('nbAngle').onchange=()=>render?.view($('nbAngle').value)
 $('nbCase').onchange=()=>{
  $('nbAngle').value='front'
  try{render??=viewer($('nbView'));render(models[$('nbCase').value])}
  catch{$('nbView').hidden=true;status('3D недоступно. Диагностика работает отдельно.')}
 }
 function plan(){
  const disk=$('nbDisk').value
  sequence=['mb',...disk==='both'?['ssd','hdd']:[disk],'cpu','ram','gpu']
  let min=2*(sequence.length-1)
  $('nbSteps').replaceChildren(...sequence.map(k=>{
   const li=document.createElement('li'),n=conf.levels[k][+$('nbLevel').value-1]/60
   min+=n;li.textContent=names[k]+' · '+n+' мин';return li
  }))
  $('nbTime').textContent='Около '+min+' мин с паузами по 2 мин. По одному устройству каждого выбранного типа. GPU · слабый режим.'
 }
 $('nbDisk').onchange=$('nbLevel').onchange=plan
 $('notebook').onclick=()=>{
  if(!local()||running)return
  panel.showModal();scene?.update(true,false);$('nbName').textContent='Определяем модель…';$('nbStart').disabled=true
  $('nbConsent').checked=false;plan();send('laptopInfo')
 }
 panel.oncancel=e=>{if(running)e.preventDefault()}
 $('nbCompare').onclick=()=>{
  if(running||!conf.laptopId)return
  $('nbCompare').disabled=true;status('Сверяем экземпляр…');send('compareNotebook')
 }
 $('nbClose').onclick=()=>panel.close()
 panel.onclose=()=>{render?.(null);if(scene)toggleMotion()}
 function lock(value){
  running=value;$('nbAngle').disabled=$('nbCase').disabled=value;$('nbView').style.pointerEvents=value?'none':'';$('nbSetup').disabled=$('nbSetup').hidden=$('nbClose').disabled=value
  $('nbStop').hidden=!value;$('nbPick').replaceChildren()
 }
 $('nbStart').onclick=()=>{
  if(!$('nbConsent').checked||$('nb-charger').value!=='ok')return status('Проверьте зарядку, отметьте результат и подтвердите условия.')
  const manual=Object.fromEntries(Object.keys(fields).map(k=>[k,$('nb-'+k).value]))
  plan();lock(true);$('nbSave').hidden=true;status('Подготовка…')
  send('laptop',{level:+$('nbLevel').value,disk:$('nbDisk').value,consent:true,manual})
 }
 $('nbStop').onclick=()=>{send('cancel');status('Остановка…')}
 $('nbSave').onclick=()=>send('saveLaptop')
 window.notebookMessage=m=>{
  if(!panel.open)return false
  switch(m.type){
   case 'laptopInfo':{
    const a=m.info,p=identify(a)
    $('nbPrivacy').hidden=$('nbCompare').hidden=!conf.laptopId
    $('nbCompare').disabled=false
    $('nbName').textContent=[a.maker,a.family||a.model].join(' ')
    $('nbCase').value=p?models.indexOf(p):'';$('nbCase').onchange()
    $('nbPower').textContent=(a.online?'От сети':'Подключите зарядку')+' · '+(a.batteries.map(b=>'Ёмкость '+Math.round(b.full/b.design*100)+'%').join(', ')||'Нет данных батареи')
    $('nbDisk').value=a.disk;plan();$('nbStart').disabled=false;break
   }
   case 'laptopStep':i=m.index;status('Запуск · '+names[m.plan.kind]);break
   case 'laptopPick':
    status('Выберите устройство')
    m.names.forEach((n,index)=>{const b=document.createElement('button');b.textContent=n;b.onclick=()=>{$('nbPick').replaceChildren();send('choose',{index})};$('nbPick').append(b)});break
   case 'laptopSample':status(names[sequence[i]]+' · '+Math.floor(m.sample.sec)+' с '+(m.sample.temp==null?'':m.sample.temp+' °C'));break
   case 'laptopStage':$('nbSteps').children[i].textContent+=' · '+m.stage.model;break
   case 'laptopPause':status('Охлаждение · 2 минуты');break
   case 'problem':if(!running)return false
   case 'laptopEnd':$('nbCompare').disabled=false;lock(false);$('nbSave').hidden=!m.canSave;status(m.reason||'Готово. Сохраните JSON и проверьте паспорт на сайте.');break
   case 'laptopReturn':if($('nbCompare').disabled){$('nbCompare').disabled=false;status(m.delivered?'Откройте вкладку сайта для результата сверки.':'Повторите сверку из открытой вкладки сайта.');break}status(m.delivered?'Отчёт передан. Проверьте черновик.':'Сохраните JSON и прикрепите его в черновике.');break
   default:return false
  }
  return true
 }
 if(conf.laptopId&&!panel.open)$('notebook').click()
 host?.addEventListener('message',e=>{if(e.data.type==='init'&&e.data.laptopId&&!panel.open)$('notebook').click()})
})()
