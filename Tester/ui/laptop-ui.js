;(()=>{
 const names={mb:'Материнская плата',ssd:'SSD',hdd:'HDD',cpu:'Процессор',ram:'Оперативная память',gpu:'Видеокарта'}
 const panel=document.createElement('section'),tab=$('notebook')
 panel.id='nb'
 panel.hidden=true
 panel.innerHTML=`
 <dialog id="nbCpuHelp" aria-labelledby="nbCpuHeading">
 <h2 id="nbCpuHeading">Не удаётся узнать температуру процессора</h2>
 <section id="nbCpuAdvice">
 <small id="nbCpuDetails"></small>
 <p>Это ещё не значит, что ноутбук сломан. Без показаний датчика тестер не сможет вовремя заметить перегрев, поэтому полный тест пока не запустится.</p>
 <p id="nbAccessHelp" role="status" hidden></p>
 <button type="button" class="primary" id="nbAsAdmin" hidden>Перезапустить от имени администратора</button>
 <p id="nbFirmware" hidden></p>
 <section id="nbPawnOffer" hidden>
 <p><strong>Драйвер PawnIO не найден.</strong> Он может помочь получить температуру процессора. Тестер скачает PawnIO 2.2.0 с GitHub разработчика и проверит подпись. Подтвердите установку в окне Windows.</p>
 <button type="button" class="primary" id="nbInstallPawn">Установить драйвер</button>
 <p role="status" id="nbPawnStatus"></p>
 </section>
 <ol id="nbSensorSteps">
 <li>Если открыты другие программы, которые показывают температуру, закройте их. Нажмите «Проверить датчик ещё раз».</li>
 <li>Если это не помогло, сохраните свою работу, перезагрузите ноутбук и снова откройте тестер.</li>
 </ol>
 <details id="nbMoreHelp"><summary>Что делать, если температура так и не появилась?</summary>
 <p id="nbDriverHint"></p>
 <p>Не отключайте защиту Windows. Программа для чтения датчиков (LibreHardwareMonitor) уже встроена в тестер. Отдельно устанавливать её не нужно.</p></details></section>
 <section id="nbOtherAdvice" hidden><p id="nbReason"></p><ol id="nbFixes"></ol></section>
 <p><strong>Можно продолжить без нагрузки.</strong> Тестер соберёт доступные сведения о ноутбуке, батарее и дисках и добавит ваши ответы. Отчёт можно сохранить на компьютере. Если вы открыли тестер из объявления, можно оформить базовый паспорт без оценки.</p>
 <div><button id="nbRetryCpu" class="primary">Проверить датчик ещё раз</button>
 <button id="nbSkipCpu" class="secondary">Продолжить без нагрузки</button>
 <button id="nbEditManual" class="secondary">Заполнить осмотр</button></div>
 </dialog>
 <nav id="nbTools" aria-label="Диагностика ноутбука">
 <div id="nbProfiles"><button type="button" id="nbQuick">Быстрая</button><button type="button" id="nbComplete" aria-pressed="true">Полная</button></div>
 <button type="button" id="nbParts">По компонентам</button>
 <button type="button" id="nbInspectAll">Осмотр</button>
 <button type="button" id="nbDevices">Батарея и устройства</button>
 <small id="nbEstimate"></small>
 <button type="button" id="nbResult" hidden>Паспорт</button>
 </nav>
 <div class="grid">
 <section id="nbData" aria-label="Показатели ноутбука">
 <h2 id="nbName"></h2>
 <span id="nbPhase">Ожидание запуска</span>
 <div id="nbWarning" role="status" hidden></div>
 <div id="nbSwitch" role="group" aria-label="Показатели">
 <button id="nbSimple" aria-pressed="true">Простой</button>
 <button id="nbAdvanced" aria-pressed="false">Расширенный</button>
 </div>
 <div id="nbScroll" tabindex="0">
 <div id="nbReadings" hidden>
 <div class="flowRow"><span>Этап</span><b id="nbStage"></b></div>
 <div class="flowRow"><span>Время этапа</span><b id="nbElapsed"></b></div>
 <div class="flowRow primaryStat"><span id="nbTempLabel">Температура</span><b id="nbTemp"></b></div>
 <div id="nbSensors"></div>
 </div>
 <div id="nbPower"></div>
 <div id="nbDetails" hidden><div id="nbWarnings"></div><div id="nbExtra"></div>
 <div id="nbCpuModel"></div><div id="nbGpuModel"></div>
 <div id="nbBattery"></div></div>
 <div class="nbOptions">
 <label hidden style="display:none"><select id="nbMode" aria-describedby="nbModeHint">${[1,2,3].map(i=>`<option value="${i}">${modeLabels[i]} · 100%</option>`).join('')}</select></label>
 <label>Накопители <select id="nbDisk"><option value="ssd">SSD</option><option value="hdd">HDD</option><option value="both">SSD и HDD</option></select></label>
 <label>3D <select id="nbSize" aria-label="Разрешение 3D-теста">${gpuSizeOptions()}</select></label>
 <label>Уровень <select id="nbLevel"><option value="1">Basic</option><option value="2" selected>Standard</option></select></label></div>

 <div id="nbProbe"><span id="nbModeHint" role="status"></span>
 <button id="nbRefresh" class="secondary">Проверить датчики ещё раз</button></div>
 </div>
 <button id="nbManual" class="link">Зарядка и согласие ${icon('right',16)}</button>
 </section>
 <section class="scene">
 <div class="scenehead"><div></div>
 <div class="scene-tools"><button class="icon" id="nbReset" title="Исходный ракурс">${icon('reset',17)}</button><button class="icon" id="nbZoom" title="Приблизить или отдалить">${icon('zoom',17)}</button></div></div>
 <canvas hidden id="nbLive" width="0" height="0" role="img" aria-label="Проверенный кадр DirectX 11"></canvas>
 <canvas id="nbSky" aria-hidden="true"></canvas><canvas id="nbView" aria-label="Вращайте ноутбук мышью, приближайте колесом"></canvas>
 <div class="scenebottom" hidden></div></section>
 <section class="control card"><div class="line"><h2 id="nbTitle">Этапы проверки</h2><strong id="nbPercent">0%</strong></div>
 <div class="track" role="progressbar" aria-label="Проверка ноутбука" aria-valuenow="0"><div id="nbBar"></div></div>
 <div id="nbProcess" tabindex="0">
 <div id="nbSteps"></div><div id="nbStatus" role="status"></div><div id="nbPick"></div>
 <small id="nbKept" hidden></small>
 </div>
 <button class="primary" id="nbStart">${icon('play',16)}Начать проверку</button>
 <button class="secondary" id="nbSurvey" disabled>Проверить без нагрузки</button>
 <small id="nbSurveyNote">Только сведения и осмотр. Паспорт без оценки.</small>
 <button class="secondary" id="nbRestartStage" hidden></button>
 <button class="secondary" id="nbResetCycle" hidden>Начать весь тест ноутбука заново</button>
 <p id="nbMatch" hidden role="status"></p>
 <button class="primary" hidden id="nbStop">${icon('stop',16)}Остановить тест</button>
 <button class="secondary" hidden id="nbRetry">Повторить сохранение</button>
 <button class="secondary" hidden id="nbSave">Сохранить JSON</button>
 </section></div>
 <section id="nbPlan" aria-label="План проверки">
 <div><strong>План проверки</strong><span id="nbTime"></span></div>
 <div id="nbTrack"></div></section>
 <section id="nbChart" hidden></section>
 <div class="monitor" hidden></div>
 <section id="nbSurveyResult" class="card" hidden>
 <h2 tabindex="-1" id="nbSurveyTitle">Проверка без нагрузки</h2>
 <p id="nbSurveyHelp"></p>
 <pre id="nbSurveyText"></pre>
 <div id="nbBasic" hidden>
 <p>В объявление попадут модель, характеристики, данные о батарее, ваши ответы и отпечаток ноутбука. Серийные номера останутся на компьютере. Если изменили ответы, повторите проверку без нагрузки.</p>
 <button class="primary" id="nbBasicSend">Передать базовый паспорт в объявление</button>
 <button class="secondary" id="nbBasicSave">Сохранить паспорт JSON</button>
 <p role="status" id="nbBasicStatus"></p>
 </div>
 <button class="secondary" id="nbSurveySave">Сохранить отчёт TXT</button>
 </section>
 <fieldset id="nbSetup">
 <div class="line"><h2>Осмотр ноутбука</h2><small id="nbPauses">Этапы идут подряд</small></div>
 <p>Откройте «Осмотр» или нажмите на название устройства. Для камеры и микрофона нужно отдельное разрешение. В отчёте сохранятся отметки и счётчики действий. Нажатые символы, изображение и звук не сохраняются.</p>
 <small id="nbTestSummary" role="status"></small>
 <div id="nbChecks"></div>
  <button type="button" class="link" id="nbPorts">Проверить разъёмы по отдельности</button>
  <small id="nbPortSummary" role="status">Можно пропустить без снижения балла за разъёмы.</small>
 <label id="nbPairOption"><input id="nbPair" type="checkbox"> Дополнительно проверить охлаждение CPU и GPU вместе · до 10 секунд, затем 30 секунд отдыха. Короткая проба без баллов. Только с исправным охлаждением и зарядкой.</label>
 <div id="nbCooling" role="status"></div>
 <p>Поставьте ноутбук на твёрдую поверхность. При вздутии батареи, запахе гари или повреждении питания тест запускать нельзя. Оставайтесь рядом.</p>
 <label><input id="nbConsent" type="checkbox"> Питание от сети подключено, осмотр выполнен. Согласен на нагрузку и передачу отчёта в открытый черновик, если проверка запущена с сайта.</label>
 <label id="nbHistoryOption" hidden><input type="checkbox" checked id="nbArchive"> Сохранить паспорт в «Мои тесты» на ByteBridge. Откроется браузер. Паспорт и отпечаток ноутбука сохранятся в этом браузере для создания объявления в течение 7 дней. UUID и серийные номера останутся на компьютере.</label>
 <p id="nbPrivacy" hidden>Для объявления отпечаток сохранится автоматически после полной проверки. UUID и серийные номера остаются на компьютере.</p>
 <button id="nbReturn" type="button" class="secondary">К этапам проверки</button>
 </fieldset>`
 document.querySelector('main .foot').before(panel)
 tab.innerHTML='<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true"><rect x="4" y="4" width="16" height="12" rx="1"/><path d="M4 16l-2 3h20l-2-3"/></svg>Ноутбук'
 let render,running=false,sequence=[],i=0,zoom=false,comparing=false,ready=false,requested=false
 let notebookPorts=null,inspectionTests=null,latestInfo=null,lastCard=null,quick=false
 const getManual=()=>Object.fromEntries(Object.keys(fields).map(k=>[k,$('nb-'+k).value]))
 const inspectPayload=()=>inspectionTests?{inspectionTests}:{}
 function changedManual(){
  $('nbSurveyResult').hidden=true
  $('nbConsent').checked=false
 }
 function showCard(card){
  if(!card)return
  lastCard=card;$('nbResult').hidden=false
  NotebookView.show(card,fields,names)
 }
 $('nbResult').onclick=()=>lastCard&&showCard(lastCard)
 $('nbDevices').onclick=()=>NotebookView.devices(latestInfo,()=>probe())
 $('nbParts').onclick=()=>{
   if(!desktopHome()||running||comparing||scanning)return
   NotebookView.parts(names,(component,test)=>{
    if(!desktopHome()||running||scanning||comparing)return
    document.querySelector('#tabs [data-kind="'+component+'"]')?.click()
    if(kind===component)document.querySelector('#testMenu [data-test="'+test+'"]')?.click()
   })
 }
 async function inspect(part){
   if(scanning||running||comparing||continuingCycle())return
   const next=await NotebookInspect.open({part,manual:getManual(),initial:inspectionTests,full:!quick})
   if(!next||running||comparing)return
   for(const k of Object.keys(fields))if(k!=='ports')$('nb-'+k).value=next.manual[k]||'unknown'
   inspectionTests=next.tests
   setText('nbTestSummary',NotebookView.counts(inspectionTests))
   changedManual()
 }
 $('nbInspectAll').onclick=()=>inspect('screen')
 function chooseProfile(short){
  if(!desktopHome()||running||comparing||scanning||continuingCycle())return
  quick=short
  $('nbConsent').checked=$('nbPair').checked=false
  plan();showProgress()
  status(short?'Короткий тест без записи на диск. Результат останется на компьютере.':'Заполните осмотр ноутбука.')
 }
 $('nbQuick').onclick=()=>chooseProfile(true)
 $('nbComplete').onclick=()=>chooseProfile(false)
 $('nbPorts').onclick=async()=>{
   if(running||comparing||scanning||continuingCycle())return
   const next=await BoardView.open(notebookPorts||{format:2,ports:{}},true)
   if(!next||running||comparing)return
   notebookPorts=next
   const flags=Object.values(next.ports)
   $('nb-ports').value=flags.includes(5)?'issue':'unknown'
   $('nb-ports').disabled=flags.includes(5)
   setText('nbPortSummary',BoardView.intro(next))
   changedManual()
 }
 const fields={charger:'Зарядка',screen:'Экран',keyboard:'Клавиши',touchpad:'Тачпад',camera:'Камера',mic:'Микрофон',speakers:'Динамики',ports:'Разъёмы',wifi:'Wi-Fi',bluetooth:'Bluetooth',hinges:'Петли'}
 for(const [k,v] of Object.entries(fields))$('nbChecks').insertAdjacentHTML('beforeend',`<label><span>${v}</span><select id="nb-${k}" aria-label="${v}"><option value="unknown">Не проверено</option><option value="ok">Работает</option><option value="issue">Есть проблема</option></select></label>`)
 const status=t=>setText('nbStatus',t)
 $('nbManual').onclick=()=>$('nb-charger').focus()
 for(const k of ['screen','keyboard','touchpad','speakers','wifi','bluetooth','hinges','charger','ports']){
   const select=$('nb-'+k)
   const btn=document.createElement('button')
   btn.type='button';btn.className='secondary';btn.textContent=fields[k]
   btn.setAttribute('aria-label','Проверить — '+fields[k])
   select.parentElement.firstElementChild.replaceWith(btn)
   btn.onclick=e=>{e.preventDefault();if(k==='ports')$('nbPorts').click();else inspect(k)}
 }
 $('nbReturn').onclick=()=>{$('nbStart').focus({preventScroll:true});window.scrollTo(0,0)}
 let chart,recording,stageSamples=[],latest,details=false
 const controls=value=>{
  details=value
  $('nbSimple').setAttribute('aria-pressed',String(!value))
  $('nbAdvanced').setAttribute('aria-pressed',String(value))
  $('nbDetails').hidden=!value
  $('nbScroll').scrollTop=0
  if(latest)readings(latest)
 }
 $('nbSimple').onclick=()=>controls(false)
 $('nbAdvanced').onclick=()=>controls(true)
 // Reuse the measurements sent by the active notebook worker. Sensor
 // capabilities reset at each component boundary, not on a missing value.
 const rows=new Map()
 function readings(m){
  latest=m
  const s=m.sample,v=m.counters||{},kind=sequence[i],gpu=kind==='gpu',mem=kind==='ram'
  const unit=(n,u='',fraction=0)=>Number.isFinite(n)?n.toLocaleString('ru-RU',{maximumFractionDigits:fraction})+u:null
  function row(label,value,extra=false,primary=false){
   let r=rows.get(label)
   if(!r){
    const node=document.createElement('div'),key=document.createElement('span'),number=document.createElement('b')
    node.className='flowRow'+(primary?' primaryStat':'')
    key.textContent=label;node.append(key,number)
    $(extra?'nbExtra':'nbSensors').append(node)
    rows.set(label,r={node,number,seen:false})
   }
   if(value!=null)r.seen=true
   r.node.hidden=!r.seen&&!details
   const text=value??'Нет данных'
   if(r.number.textContent!==text)r.number.textContent=text
  }
  const temp=unit(s.temp,' °C',1)
  $('nbTemp').parentElement.classList.toggle('nbLost',!temp&&['gpu','cpu'].includes(kind))
  $('nbTemp').parentElement.hidden=!temp&&!details&&!['gpu','cpu','ram'].includes(kind)
  setText('nbTemp',temp??'Нет данных')
  setText('nbTempLabel',gpu?'Температура GPU':mem||kind==='cpu'?'Температура CPU':'Температура')
  row(gpu?'Загрузка GPU':'Загрузка',unit(s.load,'%'),false,true)
  if(gpu||mem)row(mem?'Температура ОЗУ':'Температура VRAM',unit(s.memoryC,' °C'))
  if(gpu){
   row('Hotspot',unit(s.hotspot,' °C'))
   row('FPS',s.phase==='render'?unit(v.sceneFps??m.sceneFps,'',1):null)
   row('Видеопамять',Number.isFinite(v.gpuUsedMiB)?unit(v.gpuUsedMiB)+(Number.isFinite(v.gpuTotalMiB)?' / '+unit(v.gpuTotalMiB):'')+' МиБ':null)
   row('Вентилятор',unit(v.fan0Pct,'%')??unit(s.rpm,' об/мин'))
   row('Сверка',s.phase==='render'?unit(s.rate,' пар/с',1):null,true)
   row('Проверено пар',s.phase==='render'?unit(v.dxFrames):null,true)
   row('Ошибки DirectX 11',unit(v.dxErrors),true)
   row('Ошибки OpenGL',unit(v.glErrors),true)
   row('Ошибки пробы OpenCL',unit(v.gpuPreflightErrors),true)
   row('Ошибки вычислений',Number.isFinite(v.computeErrors)||Number.isFinite(v.integerErrors)?unit((v.computeErrors||0)+(v.integerErrors||0)):null,true)
   row('Ошибки бенчмарка 3D',unit(v.gfxErrors),true)
   row('Ошибки VRAM',unit(v.vramErrors),true)
   row('Порог GPU',unit(v.stopC,' °C'),true)
  }
  if(kind==='ssd'||kind==='hdd'||mem)row(mem?'Скорость ОЗУ':'Чтение',unit(s.rate,' МиБ/с',1))
  if(gpu||mem||kind==='cpu'){
   row('Частота ядра',unit(s.mhz,' МГц'))
   row('Потребление',unit(s.watts,' Вт'))
   row('Частота памяти',unit(s.memoryMhz,' МГц'),true)
   row('Обороты',unit(s.rpm,' об/мин'),true)
  }
 }
 function plot(elapsed,state='running'){
  if(!recording)return
  chart.render({kind:recording.kind,seconds:recording.seconds,samples:stageSamples,elapsed,state,
   level:+$('nbLevel').value,write:false,device:{}})
 }
 function resetStage(plan=null,at=0){
  latest=recording=null;stageSamples=[]
  $('nbWarning').hidden=true
  setText('nbWarnings','')
  chart?.reset()
  rows.clear();$('nbSensors').replaceChildren();$('nbExtra').replaceChildren()
  $('nbReadings').hidden=!plan
  $('nbTemp').parentElement.classList.remove('nbLost')
  $('nbTemp').parentElement.hidden=true
  $('nbScroll').scrollTop=0
  const graph=plan&&plan.kind!=='gpu'&&plan.seconds>0
  $('nbChart').hidden=!graph
  $('nbPlan').hidden=!!graph||plan?.kind==='gpu'
  if(graph){
   chart??=window.componentChart($('nbChart'))
   recording=plan
   plot(at)
  }
 }
 let graphicsName=''
 const clock=n=>Math.floor(n/60)+':'+String(Math.floor(n%60)).padStart(2,'0')
 const progress=n=>{
  panel.classList.toggle('nbPending',n===0&&!running&&!continuingCycle())
  setText('nbPercent',n+'%');$('nbBar').style.width=n+'%'
  $('nbBar').parentElement.setAttribute('aria-valuenow',n)
 }
 let warmup=0,resumeWarmup=0,preparing=false,graphicsStart=0
 const stageClock=displayClock(t=>{
  const measured=secondsFor(sequence[i]),limit=measured+warmup,sec=Math.min(t,limit)
  if(measured===0){status('Читаем сведения о плате…');return}
  setText('nbElapsed',clock(sec))
  progress(Math.min(99,Math.floor((i+(FlowHUD.progress($('nbLive'))??Math.max(0,sec-warmup)/measured))*100/sequence.length)))
  FlowHUD.tick()
  status(preparing?'Прогрев 3D · до 1 мин':names[sequence[i]]+' · '+clock(sec)+' / '+clock(limit))
 })
 let restSeconds=120,resumeIndex=0,resumeAt=0,resumeMode=0
 const continuingCycle=()=>resumeIndex>0||resumeAt>0
 const modeChanged=()=>sequence[resumeIndex]==='gpu'&&resumeAt>0&&resumeMode!==+$('nbMode').value
 const restClock=displayClock(t=>status('Охлаждение · '+clock(Math.max(0,restSeconds-t))))
 const stopClocks=()=>{stageClock.stop();restClock.stop()}
 const secondsFor=k=>quick?(k==='mb'?0:k==='hdd'?120:60):conf.levels[k][+$('nbLevel').value-1]+(k==='gpu'&&+$('nbSize').value>=1920&&+$('nbMode').value>=2&&!(sequence[resumeIndex]==='gpu'&&resumeAt>=conf.levels.gpu[+$('nbLevel').value-1]*.3)?graphicsExtra:0)
 function plan(){
  const disk=$('nbDisk').value
  sequence=['mb',...disk==='both'?['ssd','hdd']:[disk],'cpu','ram','gpu']
  let min=0
  for(const id of ['nbLevel','nbSize'])$(id).parentElement.hidden=quick
  $('nbModeHint').hidden=quick&&ready
  $('nbCooling').hidden=quick
  $('nbHistoryOption').hidden=quick||!conf.history||!!conf.laptopId
  $('nbQuick').setAttribute('aria-pressed',String(quick))
  $('nbComplete').setAttribute('aria-pressed',String(!quick))
  setText('nbPauses',quick?'Без 3D и оценки для продажи':'Этапы идут подряд')
  $('nbSteps').replaceChildren(...sequence.map((k,j)=>{
   const row=document.createElement('div'),n=secondsFor(k)/60
   min+=n;row.className='step'
   row.innerHTML=`<span>${j+1}</span>${quick&&k==='gpu'?'Видеопамять':names[k]}<small>${n?(quick&&['ssd','hdd'].includes(k)?'до ':'')+n+' мин':'Опрос'}</small>`;return row
  }))
  FlowHUD.reset($('nbLive'));resetStage()
  $('nbTrack').replaceChildren(...sequence.map(k=>{
   const stage=document.createElement('div')
   const text=({mb:'Плата',ram:'ОЗУ',cpu:'CPU',gpu:quick?'VRAM':'GPU'})[k]||names[k]
   stage.textContent=text
   stage.title=names[k]+' · '+(secondsFor(k)?lengthText(secondsFor(k)):'Опрос Windows')
   stage.style.flexGrow=secondsFor(k)||30
   return stage
  }))
  const estimate=quick?'Около '+min+' мин':lengthText(min*60+($('nbPair').checked?40:0))
  setText('nbTime',estimate+(quick?' + подготовка':' + до 1 мин прогрева 3D'))
  setText('nbEstimate',estimate)
  progress(0);setText('nbTitle',quick?'Быстрая проверка':'Этапы проверки')
  setText('nbPhase','Ожидание запуска')
  for(const key of ['nbStage','nbTemp','nbElapsed'])setText(key,'—')
 }
 function showProgress(){
  const continuing=continuingCycle()
  const changed=modeChanged()
  const at=changed?0:resumeAt
  const part=sequence[resumeIndex]
  $('nbPairOption').hidden=continuing||quick
  $('nbProfiles').hidden=!desktopHome()||continuing
  $('nbParts').hidden=!desktopHome()
  $('nbInspectAll').disabled=continuing
  $('nbTools').hidden=running||comparing||conf.laptopCheck===true
  $('nbTools').inert=scanning
  $('nbPorts').hidden=$('nbPortSummary').hidden=continuing||running||comparing
  $('nbStart').disabled=running||scanning||comparing||conf.laptopCheck===true
  $('nbRestartStage').hidden=running||!resumeAt||!part
  $('nbRestartStage').disabled=!ready||scanning
  if(part)setText('nbRestartStage','Проверить '+({gpu:'видеокарту',mb:'плату',ram:'память',cpu:'процессор'}[part]||names[part])+' заново')
  $('nbKept').hidden=$('nbResetCycle').hidden=!continuing||running
  $('nbResetCycle').disabled=scanning
  if(continuing)$('nbDisk').dataset.chosen='1'
  $('nbSize').disabled=$('nbDisk').disabled=$('nbLevel').disabled=$('nbArchive').disabled=running||continuing
  $('nbStart').innerHTML=icon('play',16)+(!ready?'Начать проверку':resumeAt?'Продолжить с '+clock(resumeAt):continuing?'Продолжить · '+(names[sequence[resumeIndex]]||'Паспорт'):'Начать проверку')
  if(!continuing)return
  const detail=changed?'Повторите опрос датчиков или начните этап GPU заново.':at?names[part]+' · '+clock(at)+' из '+clock(secondsFor(part)+resumeWarmup)+'. При продолжении в паспорте будет отмечен перерыв.':''
  setText('nbKept','Готово этапов — '+resumeIndex+' из '+sequence.length+'. '+detail+' Срок сохранения — сутки с начала теста.')
  for(let n=0;n<resumeIndex;n++)$('nbSteps').children[n].className='step ok'
  if(sequence[resumeIndex]){
   $('nbReadings').hidden=false
   setText('nbStage',names[sequence[resumeIndex]])
   setText('nbElapsed',clock(at))
  }
  progress(Math.floor(100*(resumeIndex+(at?Math.max(0,at-resumeWarmup)/secondsFor(sequence[resumeIndex]):0))/sequence.length))
 }
 $('nbResetCycle').onclick=()=>{
  if(running||scanning)return
  modal('Начать весь тест ноутбука заново?','<p>При запуске все сохранённые этапы этого цикла будут заменены. Проверка начнётся с материнской платы.</p>',[
   ['Отмена',null,'secondary'],['Начать заново',()=>{
    resumeIndex=resumeAt=resumeMode=resumeWarmup=0
    if(!gpuWidths.includes(+$('nbSize').value))$('nbSize').innerHTML=gpuSizeOptions()
    plan();showProgress()
    if(ready)setTimeout(()=>begin(false),0)
    else status('Проверьте датчики перед запуском.')
   }]
  ])
 }
 let pairIssue=''
 let scanning=false,cpuMissing=false,blockedReason='',helpFocus=null
 const cpuTitle=$('nbCpuHeading').textContent
 function showHelp(reason='',custom=null,focus=null){
  helpFocus=focus
  const cpu=!reason&&!custom&&cpuMissing
  $('nbCpuAdvice').hidden=!cpu
  $('nbOtherAdvice').hidden=cpu
  $('nbMoreHelp').open=false
  const guide=cpu?null:custom||BBRecovery.resolve({reason})
  setText('nbCpuHeading',cpu?cpuTitle:guide.title)
  setText('nbRetryCpu',focus?'Перейти к настройке':cpu?'Проверить датчик ещё раз':['notebookPower','power'].includes(guide.id)?'Проверить питание ещё раз':'Проверить датчики ещё раз')
  if(!cpu){
   setText('nbReason',reason)
   $('nbFixes').replaceChildren(...guide.steps.map(text=>{
    const item=document.createElement('li');item.textContent=text;return item
   }))
  }
  if(!$('nbCpuHelp').open)$('nbCpuHelp').showModal()
  $('nbCpuHelp').scrollTop=0
 }
 function probe(){
  scanning=true;ready=false;cpuMissing=false;blockedReason=""
  $('nbConsent').checked=false
  $('nbRefresh').textContent='Отменить'
  setText('nbModeHint','Проверяем датчики процессора и видеокарты без нагрузки…')
  lock(false)
  send('laptopInfo')
 }
 $('nbRefresh').onclick=()=>{
  if(running||comparing)return
  if(scanning){send('cancel');return}
  probe()
 }
 $('nbMode').onchange=()=>{$('nbConsent').checked=false;showProgress()}
 function modes(m){
  scanning=false
  $('nbRefresh').textContent='Проверить датчики ещё раз'
  graphicsName=m.name||''
  setText('nbGpuModel',graphicsName)
  const errors=m.blocks||[]
  const groups=new Map()
  for(const [index,opt] of Array.from($('nbMode').options).entries()){
   opt.disabled=errors[index]!==null
   const label=modeLabels[index+1]
   opt.textContent=label+' · 100%'+(opt.disabled?' · недоступен':'')
   if(errors[index])groups.set(errors[index],[...(groups.get(errors[index])||[]),label])
  }
  const enabled=Array.from($('nbMode').options).filter(opt=>!opt.disabled)
  ready=enabled.length>0
  blockedReason=ready?'':m.reason||[...groups.keys()].join(' ')||'Нет доступных режимов видеокарты.'
  pairIssue=m.pairIssue||''
  if(!ready||pairIssue)$('nbPair').checked=false
  const pairLimits=ready&&Number.isInteger(m.cpuStop)&&Number.isInteger(m.gpuStop)?
   'Совместная проба · для старта CPU ниже '+(m.cpuStop-8)+' °C, GPU ниже '+(m.gpuStop-8)+' °C. Остановка при '+m.cpuStop+' °C и '+m.gpuStop+' °C соответственно.':''
  if(!running)setText('nbCooling',pairIssue?pairIssue+' Можно пройти обычную проверку или дать ноутбуку остыть и проверить датчики ещё раз.':pairLimits)
  const keep=continuingCycle()&&sequence[resumeIndex]==='gpu'&&resumeAt>0
  const best=enabled.at(-1)?.value||'1'
  $('nbMode').value=keep&&enabled.some(o=>+o.value===resumeMode)?String(resumeMode):best
  const selected=+$('nbMode').value
  if(!running)plan()
  const summary=!ready?'Нагрузка недоступна.':selected>=2?'Минута отдыха перед DirectX 11 → OpenGL (+10 мин) · цель 100%. При перегреве или потере температуры на 2 секунды тест остановится. Ошибки сверки попадут в отчёт.':'DirectX 11 без OpenGL · цель 100%.'
  const details=ready?[]:[...groups.keys()]
  const cpu=m.cpuSource&&Number.isFinite(m.peakCpu)&&m.peakCpu>0?'Пик при опросе · CPU '+m.peakCpu.toLocaleString('ru-RU')+' °C'+(m.peakGpu?' · GPU '+m.peakGpu.toLocaleString('ru-RU')+' °C':'')+'. ':''
  $('nbModeHint').title=cpu?m.cpuSource:''
  setText('nbModeHint',m.reason||cpu+[m.name+' · '+summary,...details].join(' '))
  if(!running){
   lock(false)
   status(ready?'Заполните осмотр ноутбука.':'Нажмите «Начать проверку», чтобы узнать причину и выбрать, что делать дальше.')
  }
 }
 const replan=()=>{$('nbConsent').checked=false;plan();showProgress()}
 $('nbDisk').onchange=()=>{$('nbDisk').dataset.chosen='1';replan()}
 $('nbLevel').onchange=$('nbPair').onchange=$('nbSize').onchange=replan
 $('nbReset').onclick=()=>{zoom=false;render?.view('front')}
 $('nbZoom').onclick=()=>{render?.zoom(zoom?1/1.35:1.35);zoom=!zoom}
 function hideFrame(){
  render?.warning?.clear()
  const wasHidden=$('nbLive').hidden
  clearPreview($('nbLive'))
  if(wasHidden)return
  panel.classList.remove('rendering')
  setText('nbPhase','Измерение показателей')
 }
 function lock(value){
  $('nbTools').hidden=value||comparing||conf.laptopCheck===true
  $('nbTools').inert=scanning
  if(!value){hideFrame();FlowHUD.end($('nbLive'))}
  else panel.classList.remove('nbPending')
  running=value;panel.classList.toggle('nbRunning',value)
  $('nbSurvey').disabled=value||comparing||scanning
  $('nbSurvey').hidden=$('nbSurveyNote').hidden=value||comparing
  $('nbPair').disabled=cpuMissing||value||!!pairIssue
  $('nbMode').disabled=value||!ready
  $('nbStart').disabled=value||comparing||scanning
  $('nbManual').hidden=value||comparing
  $('nbRefresh').hidden=value
  $('nbSize').disabled=$('nbLevel').disabled=$('nbDisk').disabled=$('nbSetup').disabled=value
  $('nbSetup').hidden=$('nbStart').hidden=value
  $('nbStop').hidden=!value;$('nbPick').replaceChildren()
  $('tabs').inert=value||comparing||scanning
  $('nbConsent').disabled=comparing
  // Keep the theme, profile and help usable. Only block competing workloads.
  for(const key of ['systemInfo','watch'])$(key).disabled=value||comparing||scanning
  panel.classList.toggle('testing',value||comparing||scanning)
  if(!comparing)showProgress()
 }
 function highlight(active){
  for(const b of $('tabs').children){
   const selected=active?b===tab:b.dataset.kind===kind
   b.classList.toggle('active',selected);b.setAttribute('aria-pressed',selected)
  }
  panel.hidden=!active
  document.querySelector('main').classList.toggle('notebookMode',active)
 }
 $('tabs').addEventListener('click',e=>{
  if(panel.hidden||!e.target.closest('[data-kind]'))return
  if(running||comparing||scanning){e.stopImmediatePropagation();return}
  highlight(false);render?.(null);toggleMotion()
 },true)
 tab.onclick=()=>{
  if(!local()||conf.notebookDetected!==true||running||!panel.hidden)return
  quick=false;latestInfo=null
  $('nbTools').hidden=!!conf.laptopCheck
  highlight(true);window.scrollTo(0,0);scene?.update(true,false);ready=false;zoom=false
  controls(false)
  for(const key of ['nbCpuModel','nbGpuModel','nbPower','nbBattery'])setText(key,'')

  cpuMissing=false;setText('nbName','Определяем модель…');$('nbStart').disabled=true
  $('nbSurveyResult').hidden=true
  $('nbConsent').checked=false;$('nbRetry').hidden=$('nbSave').hidden=true
 if(!continuingCycle()){
  notebookPorts=null
  inspectionTests=null
  setText('nbTestSummary','')
  $('nb-ports').disabled=false
  setText('nbPortSummary','Можно пропустить без снижения балла за разъёмы.')
  for(const key of Object.keys(fields))$('nb-'+key).value=conf.restartManual?.[key]||'unknown'
 }
  conf.fromSensorRestart=!!conf.restartManual
  delete conf.restartManual
  status('Заполните осмотр под показателями. Для оценки нужна полная проверка.')
  if(conf.laptopCheck){
   panel.classList.add('identityOnly')
   setText('nbTitle','Сверка с паспортом')
   $('nbMatch').hidden=false
   if(!requested){
    requested=comparing=true
    lock(false)
    setText('nbMatch','Сверяем производителя, модель и отпечаток ноутбука без нагрузки. Оставьте вкладку сайта открытой.')
    send('compareNotebook')
   }
   return
  }
  plan();probe()
 }
 $('nbStart').onclick=()=>{
  if(running||scanning||comparing||conf.laptopCheck)return
  if(!ready){showHelp(cpuMissing?'':blockedReason);return}
  begin(false)
 }
 let adminPending=false
 const accessHelp={
  denied:'Windows отказала тестеру в доступе к драйверу PawnIO. Можно перезапустить тестер от имени администратора. Подтвердите запрос Windows в той же учётной записи. Сначала мы повторно проверим датчики без нагрузки.',
  restricted:'Windows запретила доступ к PawnIO даже с правами администратора. Проверьте уведомления безопасности Windows или обратитесь к администратору. Не отключайте защиту.',
  inactive:'PawnIO установлен, но Windows не нашла работающее устройство драйвера. Сохраните работу и перезагрузите ноутбук. Если это не поможет, проверьте уведомления безопасности Windows.',
  occupied:'Драйвер занят. Закройте другие программы, которые показывают температуру, и повторите проверку.',
  open:'Доступ к PawnIO есть, но тестер не получил свежую температуру ядер или процессора. Проверьте показания в разделе «Мой компьютер» → «Датчики».',
  unknown:'Не удалось точно определить причину. Повторите проверку датчика после перезагрузки.'
 }
 function adminBusy(value){
  adminPending=value
  for(const key of ['nbAsAdmin','nbRetryCpu','nbEditManual','nbSkipCpu'])$(key).disabled=value
 }
 $('nbAsAdmin').onclick=()=>{
  if(adminPending||!cpuMissing||$('nbAsAdmin').hidden||running||scanning)return
  adminBusy(true)
  setText('nbAccessHelp','Подтвердите запрос Windows. Ждём открытия тестера…')
  send('restartForSensors',{manual:Object.fromEntries(Object.keys(fields).map(k=>[k,$('nb-'+k).value]))})
 }
 let installingPawn=false
 function pawnBusy(value){
  installingPawn=value
  for(const key of ['nbInstallPawn','nbRetryCpu','nbEditManual','nbSkipCpu'])$(key).disabled=value
 }
 $('nbCpuHelp').addEventListener('cancel',e=>{if(installingPawn||adminPending)e.preventDefault()})
 $('nbInstallPawn').onclick=()=>{
  if(installingPawn||!cpuMissing||$('nbPawnOffer').hidden||running||scanning)return
  pawnBusy(true)
  setText('nbPawnStatus','Подготовка к установке…')
  send('installPawn')
 }
 $('nbRetryCpu').onclick=()=>{
  $('nbCpuHelp').close()
  if(helpFocus)$(helpFocus).focus()
  else probe()
 }
 $('nbEditManual').onclick=()=>{$('nbCpuHelp').close();$('nb-charger').focus()}
 $('nbSkipCpu').onclick=()=>{$('nbCpuHelp').close();$('nbSurvey').click()}
 $('nbSurvey').onclick=()=>{
  if(scanning||running||comparing||conf.laptopCheck)return
  $('nbSurvey').disabled=$('nbStart').disabled=true
  send('surveyNotebook',{missing:cpuMissing,manual:getManual(),...inspectPayload()})
 }
 $('nbBasicSave').onclick=()=>send('saveBasic')
 $('nbBasicSend').onclick=()=>send('sendBasic')
 $('nbChecks').addEventListener('change',changedManual)
 $('nbSurveySave').onclick=()=>send('saveSurvey')
 $('nbRestartStage').onclick=()=>{
  if(!resumeAt||!ready||running||scanning)return
  modal('Начать текущий этап заново?','<p>Предыдущие этапы сохранятся. Время и замеры текущего этапа будут заменены при запуске.</p>',[
   ['Отмена',null,'secondary'],['Повторить этап',()=>{setTimeout(()=>begin(true),0)}]
  ])
 }
 function begin(restartStage){
  if(!restartStage&&modeChanged())return showHelp('Сохранённый этап нельзя продолжить с другой нагрузкой.',{
   title:'Изменился режим видеокарты',steps:['Дайте ноутбуку остыть и повторите опрос датчиков.','Если прежняя нагрузка недоступна, выберите «Проверить видеокарту заново».']
  },'nbRefresh')
  if(!ready||running||comparing||$('nbMode').selectedOptions[0]?.disabled)return
  if(!$('nbConsent').checked||$('nb-charger').value!=='ok'){
   const charger=$('nb-charger').value
   if(charger==='issue')return showHelp('Вы отметили проблему с зарядкой. Полный тест пока недоступен.',{
    title:'Проверьте зарядное устройство',steps:['Не используйте повреждённый блок питания. При перегреве или запахе гари выключите ноутбук и обратитесь в сервис.','Только после устранения проблемы проверьте зарядку и обновите результат осмотра.']
   },'nb-charger')
   if(charger!=='ok')return showHelp('Перед нагрузкой нужно убедиться, что зарядка работает.',{
    title:'Зарядка ещё не проверена',steps:['Подключите исправное зарядное устройство и проверьте значок батареи в Windows.','В строке «Зарядка» выберите результат осмотра.']
   },'nb-charger')
   return showHelp('Тест нагревает ноутбук и может занять несколько часов.',{
    title:'Подтвердите готовность к проверке',steps:['Сохраните работу, подключите питание и оставьте вентиляционные отверстия открытыми.','Прочитайте условия под осмотром. Если согласны, поставьте галочку и нажмите «Начать проверку».']
   },'nbConsent')
  }
  const manual=Object.fromEntries(Object.keys(fields).map(k=>[k,$('nb-'+k).value]))
  const portPayload=notebookPorts&&!continuingCycle()?{boardReview:notebookPorts}:{}
  $('nbSurveyResult').hidden=true
  plan();lock(true);$('nbRetry').hidden=$('nbSave').hidden=true;status('Повторно проверяем датчики GPU…')
  $('nbConsent').checked=false;setText('nbTitle','Идёт проверка')
  window.scrollTo(0,0)
  if(!continuingCycle())setText('nbCooling','')
  const payload={...inspectPayload(),...portPayload,gpuMode:+$('nbMode').value,disk:$('nbDisk').value,consent:true,manual}
  if(quick)send('quickNotebook',payload)
  else send('laptop',{...payload,paired:!continuingCycle()&&$('nbPair').checked,resume:continuingCycle(),restartStage,renderWidth:+$('nbSize').value,level:+$('nbLevel').value,archive:!!conf.history&&!conf.laptopId&&$('nbArchive').checked})
  $('nbPair').checked=false
 }
 $('nbRetry').onclick=()=>{send('retryNotebookHistory')}
 document.addEventListener('keydown',e=>{
  if(e.key==='Escape'&&running&&!document.querySelector('dialog[open]'))$('nbStop').click()
 })
 $('nbStop').onclick=()=>{stopClocks();send('cancel');status('Остановка…')}
 $('nbSave').onclick=()=>send('saveLaptop')
 function unlock(){
  comparing=false;lock(false)
 }
 window.notebookMessage=m=>{
  if(panel.hidden)return false
  if(conf.laptopCheck){
   if(!comparing||!['laptopReturn','problem','laptopEnd'].includes(m.type))return false
   unlock()
   setText('nbMatch',m.type==='laptopReturn'&&m.delivered
    ?'Данные переданы. Результат сверки появится в открытой вкладке ByteBridge.'
    :(m.reason||'Не удалось передать данные.')+' Повторите сверку из вкладки ByteBridge.')
   return true
  }
  switch(m.type){
   case 'gpuModes':
    cpuMissing=false
    modes(m);break
   case 'pawnInstall':
    pawnBusy(m.state==='working')
    setText('nbPawnStatus',m.message)
    $('nbInstallPawn').hidden=['restart','check','done'].includes(m.state)
    $('nbPawnOffer').querySelector('p').hidden=$('nbInstallPawn').hidden
    if(m.state==='done'){
     $('nbCpuHelp').close()
     status(m.message)
     probe()
    }
    break
   case 'sensorRestartError':
    adminBusy(false)
    setText('nbAccessHelp',m.reason)
    break
   case 'cpuUnavailable':
    $('nbInstallPawn').hidden=$('nbPawnOffer').querySelector('p').hidden=false
    cpuMissing=true;stopClocks();scanning=false;ready=false
    unlock();$('nbPair').checked=$('nbConsent').checked=false
    $('nbRefresh').textContent='Проверить датчики ещё раз'
    $('nbModeHint').title=''
    setText('nbModeHint','Нет температуры процессора. Доступна проверка без нагрузки.')
    setText('nbPhase','Нагрузка заблокирована')
    status('Нажмите «Начать проверку», чтобы узнать, как восстановить показания или продолжить без нагрузки.')
    $('nbMoreHelp').open=false
    adminBusy(false)
    const access=m.sensor==='legacyAmd'?'legacyAmd':m.access||(m.pawn===false?'missing':'unknown')
    $('nbAsAdmin').hidden=access!=='denied'
    $('nbAccessHelp').hidden=access==='missing'
    const details={
     noCpu:'Библиотека датчиков не обнаружила процессор.',
     noChannel:'Среди показаний процессора нет подходящего датчика температуры ядер или корпуса.',
     empty:'Датчик обнаружен, но не передаёт температуру.',
     stale:'Показания температуры устарели или время измерения некорректно. Проверьте часы Windows.',
     range:'Температура вне допустимого диапазона. Дождитесь остывания ноутбука и проверьте охлаждение.'
    }
    setText('nbAccessHelp',access==='legacyAmd'?(m.legacyHelp||'Для этого поколения AMD прямой опрос отключён.')+' Переустанавливать драйвер не нужно. Выберите «Продолжить без нагрузки».':access==='open'&&details[m.sensor]?'Доступ к PawnIO есть. '+details[m.sensor]:accessHelp[access]||accessHelp.unknown)
    const zones=(Array.isArray(m.firmware)?m.firmware:[]).filter(z=>Number.isFinite(z?.celsius)&&z.celsius>0&&z.celsius<150)
    const snapshot=zones.map((z,i)=>(z.cpuLabel?'Зона с меткой CPU':'Зона '+(i+1))+' · '+z.celsius.toLocaleString('ru-RU')+' °C')
    $('nbFirmware').hidden=!Array.isArray(m.firmware)
    setText('nbFirmware',snapshot.length?'BIOS/UEFI через ACPI при последнем опросе. '+snapshot.join(' / ')+'. Эти показания могут отличаться от температуры ядер и не используются для защиты от перегрева.':'Windows не передала подходящих показаний тепловых зон BIOS/UEFI через ACPI.')
    $('nbPawnOffer').hidden=access!=='missing'
    $('nbSensorSteps').hidden=$('nbMoreHelp').hidden=!['open','unknown'].includes(access)
    setText('nbPawnStatus','')
    setText('nbDriverHint',m.pawn===true?'Драйвер для чтения датчиков (PawnIO) уже установлен. Некоторые ноутбуки не передают температуру сторонним программам. Уточните у поддержки производителя, доступна ли эта функция для вашей модели.':'Тестеру не удалось узнать, установлен ли драйвер для чтения датчиков (PawnIO). Если вы не уверены, что делать, выберите проверку без нагрузки.')
    showHelp()
    break
   case 'surveyStart':
    stopClocks();hideFrame();lock(true)
    $('nbStop').hidden=true
    $('nbSurveyResult').hidden=true
    setText('nbTitle','Проверка без нагрузки')
    setText('nbPhase','Читаем данные Windows')
    status(m.missing?'Не удалось узнать температуру процессора. Продолжаем без нагрузки.':'Собираем сведения Windows…')
    break
   case 'basicSending':
    $('nbBasicSend').disabled=true
    setText('nbBasicStatus','Открываем объявление. Разрешите браузеру доступ к локальной сети для получения паспорта.');break
   case 'basicReturn':
    $('nbBasicSend').disabled=false
    setText('nbBasicStatus',m.delivered?'Паспорт передан в браузер. Проверьте данные в объявлении и подтвердите публикацию.':'Сохраните паспорт JSON и прикрепите его в том же объявлении.');break
   case 'surveyDone':
    unlock()
    $('nbConsent').checked=$('nbPair').checked=false
    setText('nbTitle','Проверка без нагрузки завершена')
    setText('nbPhase','Без нагрузки')
    $('nbBasic').hidden=!m.basic
    $('nbBasicSend').disabled=false
    setText('nbBasicStatus','')
    const help=m.basic?'Базовый паспорт готов. Нагрузка не проводилась, оценки нет. Для оценки позже запустите полную проверку из этого же объявления.':m.problem||'Чтобы выставить ноутбук, откройте тестер из объявления и повторите проверку без нагрузки. Этот текстовый отчёт останется на компьютере.'
    status(help)
    setText('nbSurveyHelp',help)
    setText('nbSurveyText',m.text)
    $('nbSurveyResult').hidden=false
    $('nbSurveyTitle').focus({preventScroll:true})
    $('nbSurveyResult').scrollIntoView({block:'start'})
    showCard(m.summary)
    break
   case 'cpuProbe':status('Проверяем датчики процессора и видеокарты…');break
   case 'coolingStart':status('Короткая совместная проба CPU и GPU. Оставайтесь рядом.');break
   case 'coolingDone':
    setText('nbCooling','Пики совместной пробы · CPU '+Math.round(m.peakCpu)+' °C · GPU '+Math.round(m.peakGpu)+' °C')
    status($('nbCooling').textContent+' · остывание 30 секунд');break
   case 'diskProbe':
    status('Проверяем SMART и температуру '+names[m.kind]+' до начала цикла…');break
   case 'gpuPick':
    status('Выберите устройство для всего цикла · '+names[m.kind||'gpu'])
    $('nbPick').replaceChildren()
    m.names.forEach((name,index)=>{
     const b=document.createElement('button')
     b.textContent=name;b.className='secondary'
     b.onclick=()=>{$('nbPick').replaceChildren();send('choose',{index})}
     $('nbPick').append(b)
    });$('nbPick').firstElementChild?.focus();break
   case 'laptopInfo':{
    const a=m.info,p=Laptop3D.identify(a)
    latestInfo=a
    $('nbHistoryOption').hidden=!conf.history||!!conf.laptopId
    $('nbPrivacy').hidden=!conf.laptopId
    setText('nbCpuModel',[a.cpu,a.cpuProfile].filter(Boolean).join(' · '))
    setText('nbCpuDetails',$('nbCpuModel').textContent)
    setText('nbName',NotebookView.model(a))
    try{render??=Laptop3D.viewer($('nbView'));render(p)}
    catch{status('3D недоступно. Диагностика работает отдельно.')}
    setText('nbBattery',a.batteries.map(b=>display(b.full)+' / '+display(b.design)+' мВт·ч').join(' · '))
    setText('nbPower',(a.online?'От сети':'Подключите зарядку')+' · '+NotebookView.power(a))
    if(m.cycle&&!continuingCycle()){
     const c=m.cycle
     quick=false;inspectionTests=c.inspectionTests||null;notebookPorts=c.boardReview||null
     setText('nbTestSummary',NotebookView.counts(inspectionTests))
     resumeAt=c.at||0;resumeMode=c.mode;resumeIndex=c.index;resumeWarmup=warmupSeconds(c.dxWarmupSec)
     $('nbSize').innerHTML=gpuSizeOptions(c.renderWidth||640)
     $('nbDisk').dataset.chosen='1';$('nbDisk').value=c.disk
     $('nbLevel').value=String(c.level);$('nbMode').value=String(c.mode)
     $('nbArchive').checked=c.archive
     for(const k of Object.keys(fields))if(k!=='charger'&&!conf.fromSensorRestart)$('nb-'+k).value=c.manual[k]||'unknown'
     $('nbConsent').checked=false
    }
    if(!$('nbDisk').dataset.chosen)$('nbDisk').value=a.disk;plan();break
   }
   case 'previewFrame':
    if(running&&sequence[i]==='gpu'){
     render?.warning?.clear()
     drawPreview($('nbLive'),m.bitmap)
     if($('nbLive').hidden){
      $('nbLive').hidden=false
      panel.classList.add('rendering')
      setText('nbPhase',preparing?'Прогрев 3D · вне зачёта':'DirectX 11 · сверка кадров')
     }
     FlowHUD.frame($('nbLive'))
    }
    break
   case 'laptopStep':
    graphicsStart=m.plan?.kind==='gpu'?m.plan.seconds*.3:0
    status('');$('nbPick').replaceChildren()
    hideFrame()
    stopClocks();i=m.index;warmup=warmupSeconds(m.counters?.profileWarmup??m.dxWarmupSec);preparing=false
    resetStage(m.plan,m.at||0)
    if(m.plan?.kind==='gpu'&&!quick)FlowHUD.begin($('nbLive'),m.plan.seconds,Math.max(0,secondsFor('gpu')-m.plan.seconds))
    else FlowHUD.reset($('nbLive'))
    for(const [index,row] of Array.from($('nbSteps').children).entries())
     row.className='step'+(index<i?(row.classList.contains('failed')?' failed':' ok'):index===i?' live':'')
    $('nbProcess').scrollTop=0
    setText('nbPhase','Измерение показателей');setText('nbStage',names[sequence[i]])
    setText('nbElapsed','0:00');setText('nbTemp','—')
    stageClock.start(m.at||0);break
   case 'laptopPick':
    stageClock.stop();status('Выберите устройство');$('nbPick').replaceChildren()
    m.names.forEach((n,index)=>{const b=document.createElement('button');b.textContent=n;b.className='secondary';b.onclick=()=>{$('nbPick').replaceChildren();stageClock.start();send('choose',{index})};$('nbPick').append(b)});$('nbPick').firstElementChild?.focus();break
   case 'laptopTick':
    if(running){stageClock.sync(m.sec);plot(m.sec)}
    break
   case 'laptopSample':
    if(running&&graphicsStart&&(m.sample.phase==='stress'||m.sample.phase==='gpuRest'))
     render?.warning?.sync(m.sample.phase==='gpuRest'?restTime(m.counters):graphicsStart-m.sample.sec+(m.counters?.gpuRestPlanSec||0),matchMedia('(prefers-reduced-motion: reduce)').matches)
    else if(m.sample.phase!=='gpuWarmup')render?.warning?.clear()
    if(m.sample.phase==='handoff')m.sample={...m.sample,phase:'gpuWarmup'}
    preparing=m.sample.phase==='gpuWarmup'
    warmup=warmupSeconds(m.counters?.profileWarmup??m.dxWarmupSec)
    if(!['gpuWarmup','render'].includes(m.sample.phase)&&!$('nbLive').hidden)hideFrame()
    if(m.sample.phase==='gpuRest')setText('nbPhase','Отдых до DirectX 11 · '+time(restTime(m.counters)))
    else if(m.counters?.handoff)setText('nbPhase','Переход к OpenGL')
    else if(m.counters?.glRunning)setText('nbPhase',preparing?'OpenGL · проверка стабильности':m.sample.phase==='afterGl'?'Подготовка к VRAM':'OpenGL · сверка кадров')
    else if(preparing)setText('nbPhase','Прогрев 3D · вне зачёта')
    else if(m.sample.phase==='render')setText('nbPhase',Number.isFinite(m.sceneFps)?'DirectX 11 · '+Math.round(m.sceneFps)+' FPS':'DirectX 11 · сверка кадров')
    else {if(!$('nbLive').hidden)hideFrame();setText('nbPhase','Измерение показателей')}
    const sec=gpuWallSec(m.sample,m.counters)
    if(running&&sequence[i]==='gpu'&&!quick){
     FlowHUD.sample($('nbLive'),{...m.sample,sec},m.counters||{sceneFps:m.sceneFps},+$('nbSize').value,graphicsName)
     FlowHUD.refresh()
    }
    if(running){
     stageClock.sync(sec)
     readings(m)
     if(recording){
      stageSamples.push(m.sample)
      plot(sec)
     }
    }
    break
   case 'laptopStage':
    FlowHUD.end($('nbLive'))
    hideFrame()
    stageClock.stop()
    if(Number.isFinite(m.stage.elapsed))setText('nbElapsed',clock(m.stage.elapsed))
    plot(m.stage.elapsed??stageSamples.at(-1)?.sec??0,'done')
    $('nbSteps').children[i].title=m.stage.model
    if(m.accepted===false)$('nbSteps').children[i].className='step failed'
    break
   case 'laptopHistory':
    if(running)break
    $('nbRetry').hidden=m.state!=='archiveRetry'
    status(m.state==='archived'?'Паспорт сохранён в «Мои тесты».':m.state==='archiving'?'Сохраняем паспорт. Оставьте вкладку открытой.':'Сохранение не подтверждено. Разрешите доступ к локальной сети и повторите сохранение.')
    break
   case 'laptopPause':
    i=m.index??i;restSeconds=m.seconds||120
    $('nbReadings').hidden=true;$('nbExtra').replaceChildren();latest=null
    $('nbSteps').children[i].className='step ok';progress(Math.floor((i+1)*100/sequence.length))
    setText('nbPhase','Охлаждение');stageClock.stop();restClock.start();break
   case 'problem':if(scanning){modes(m);break}if(!running&&!comparing&&ready)return false
   case 'laptopEnd':{
    hideFrame()
    stopClocks()
    if(m.type==='laptopEnd'){
     resumeIndex=m.resumeIndex||0;resumeAt=m.at||0;resumeMode=m.mode||0;resumeWarmup=warmupSeconds(m.dxWarmupSec)
    }
    const completedWithErrors=(m.cycleFindings||m.gpuFinishedWithErrors)&&!m.gpuProtectionStop
    const success=m.type==='laptopEnd'&&!m.reason&&m.canSave&&!m.gpuReport&&!completedWithErrors&&!m.gpuProtectionStop
    if(!success&&typeof i==='number'&&$('nbSteps').children[i])$('nbSteps').children[i].classList.remove('live')
    setText('nbTitle',success?'Проверка завершена':m.gpuProtectionStop?'Защитная остановка':completedWithErrors?'Завершено с ошибками':'Проверка прервана')
    setText('nbPhase',success?'Готово':completedWithErrors?'Сверка не пройдена':'Остановлено')
    plot(stageSamples.at(-1)?.sec??0,'done')
    unlock()
    if(success||completedWithErrors){
     progress(100)
     if(!m.cycleFindings)$('nbSteps').lastChild.className=success?'step ok':'step failed'
    }else if(!continuingCycle())progress(0)
    setText('nbSave',m.gpuReport?'Сохранить JSON видеокарты':'Сохранить JSON')
    $('nbSave').hidden=!m.canSave
    status(m.reason||(success?'Готово. Сохраните JSON.':'Проверка не завершена.'))
    if(m.summary)showCard(m.summary)
    else if(!success&&!completedWithErrors&&m.reason&&!/отменена|вручную/i.test(m.reason))showHelp(m.reason)
    break
   }
   case 'laptopReturn':
    status(m.delivered?'Отчёт передан. Проверьте черновик.':'Сохраните JSON и прикрепите его в черновике.');break
   default:return false
  }
  return true
 }
 window.restoreNotebook=function(m){
  if(!m.laptopId&&m.resumeKind!=='laptop')return
  if(m.notebookDetected===true){tab.click();return}
  if(m.laptopId){
   $('action').disabled=true
   $('tabs').inert=true
   setText('status','Запустите проверку на ноутбуке из объявления.')
  }
  modal('Нужен проверяемый ноутбук','<p>Windows не определила этот компьютер как ноутбук. Откройте объявление или заказ на самом ноутбуке и запустите проверку там. Данные этого компьютера не отправлены.</p>',[['Закрыть',null]])
 }
 if(conf.laptopId||conf.resumeKind==='laptop')window.restoreNotebook(conf)
})()

// Guided checks run only in the local WebView. No raw media or key events leave this dialog.
;(()=>{
 const dialog=document.createElement('dialog')
 dialog.id='nbInspect'
 dialog.innerHTML='<h2></h2><p></p><div class="nbSample"></div><div class="nbActions"></div><div class="nbActions"><button class="primary" value="ok">Работает</button><button class="secondary" value="issue">Есть проблема</button><button class="secondary" value="unknown">Не проверено</button><button class="secondary" value="">Закрыть</button></div>'
 document.body.append(dialog)
 const [title,hint,area,actions,answers]=dialog.children
 let dispose=()=>{}
 const checks={
  camera:['Камера','Проверьте изображение и фокус. Видео остаётся на устройстве.'],
  mic:['Микрофон','Произнесите несколько слов. Индикатор должен реагировать на голос. Это проверка уровня сигнала.'],
 }
 for(const [key,[name,help]] of Object.entries(checks)){
  const select=$('nb-'+key)
  const button=document.createElement('button')
  button.type='button';button.className='secondary';button.textContent=name
  button.setAttribute('aria-label','Проверить — '+name)
  select.setAttribute('aria-label',name)
  select.parentElement.firstElementChild.replaceWith(button)
  button.onclick=e=>{
   e.preventDefault()
   if(dialog.open)return
   title.textContent=name;hint.textContent=help;area.replaceChildren();actions.replaceChildren()
   let live=true,stream,audio,frame,timer
   function release(){
    clearTimeout(timer);cancelAnimationFrame(frame)
    stream?.getTracks().forEach(t=>t.stop());stream=null
    if(audio)audio.close().catch(()=>{})
    audio=null
   }
   dispose=()=>{live=false;release();area.replaceChildren();actions.replaceChildren();dialog.onkeydown=null}
   for(const answer of answers.children)answer.onclick=()=>{
    if(answer.value){select.value=answer.value;select.dispatchEvent(new Event('change',{bubbles:true}));$('nbConsent').checked=false}
    dialog.close()
   }
   function action(label,fn){
    const b=document.createElement('button')
    b.className='secondary';b.textContent=label;b.type='button'
    b.onclick=async()=>{
     try{await fn(b)}catch{
      if(!live)return
      release();area.replaceChildren();b.disabled=false
      hint.textContent='Устройство недоступно. Проверьте разрешения Windows и выбранное устройство. Если проверить не удалось, выберите «Не проверено».'
     }
    }
    actions.append(b)
   }
   dialog.showModal()
   {
    const video=key==='camera'
    action(video?'Включить камеру':'Включить микрофон',async b=>{
     b.disabled=true
     const input=await navigator.mediaDevices.getUserMedia({video,audio:!video})
     if(!live||!dialog.open||document.hidden){input.getTracks().forEach(t=>t.stop());return}
     stream=input;timer=setTimeout(()=>dialog.close(),60000)
     if(video){
      const preview=document.createElement('video')
      preview.muted=true;preview.srcObject=input;area.append(preview);await preview.play()
     }else{
      const ac=audio=new AudioContext(),meter=document.createElement('meter')
      const analyser=ac.createAnalyser(),samples=new Uint8Array(512)
      ac.createMediaStreamSource(stream).connect(analyser)
      meter.setAttribute('aria-label','Уровень микрофона');area.append(meter)
      await ac.resume()
      function update(){
       if(!live||!stream)return
       analyser.getByteTimeDomainData(samples)
       meter.value=Math.min(1,Math.max(...samples.map(v=>Math.abs(v-128)))/40)
       frame=requestAnimationFrame(update)
      }
      update()
     }
    })
   }
  }
 }
 dialog.addEventListener('close',()=>dispose())
 const close=()=>{if(dialog.open){dispose();dialog.close()}}
 document.addEventListener('visibilitychange',()=>{if(document.hidden)close()})
 window.addEventListener('pagehide',close)
})()
