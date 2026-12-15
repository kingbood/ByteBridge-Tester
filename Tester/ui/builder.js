'use strict'
// The editor stores only a validated plan. Consent never leaves the open dialog.
const Builder=(()=>{
 const key='bb.tester.scenario.v1',limit=6,budget=3600
 const titles={cpu:'Процессор',gpu:'Видеокарта',ram:'Оперативная память',combined:'CPU + GPU',ssd:'SSD',hdd:'HDD',mb:'Материнская плата'}
 const durations={cpu:[120,300,600,900],gpu:[1200,1800],ram:[300,600,900],combined:[60],ssd:[60],hdd:[120],mb:[0]}
 const widths=[640,960,1280,1600,1920,2560,3840],pauses=[30,60,120]
 const cpuNames={auto:'Авто',fpu:'FPU',avx:'AVX',avx2:'AVX2',avx512:'AVX-512'}
 const cpuModes=()=>Object.keys(cpuNames).filter(m=>m==='auto'||(conf.cpuProfiles||['fpu']).includes(m))
 const maxThreads=()=>Number.isInteger(conf.maxCpuThreads)&&conf.maxCpuThreads>0?conf.maxCpuThreads:0
 const type=p=>p.combined?'combined':p.kind
 const fresh=k=>k==='combined'?{kind:'gpu',seconds:60,combined:true}:
   {kind:k,seconds:durations[k][0],...k==='gpu'?{gpuMode:1,renderWidth:640}:k==='cpu'?{cpuProfile:'auto',cpuThreads:0}:{}}
 const templates={
   quick:()=>[fresh('mb'),fresh('cpu')],
   gaming:()=>[{...fresh('cpu'),seconds:300},fresh('ram'),fresh('gpu')],
   memory:()=>[{...fresh('cpu'),seconds:600},{...fresh('ram'),seconds:900}],
   custom:()=>[fresh('cpu')]
 }
 const duration=s=>s===0?'Без нагрузки':[(s>=60?Math.floor(s/60)+' мин':''),(s%60?s%60+' с':'')].filter(Boolean).join(' ')
 const total=(ps,rest)=>ps.reduce((s,p)=>s+p.seconds,0)+(ps.length-1)*rest
 // Only recognised fields are allowed through to the local runner, including
 // when the configuration came from an older or edited localStorage entry.
 function validate(ps,rest){
   if(!Array.isArray(ps)||!ps.length||ps.length>limit||!pauses.includes(rest))return null
   const clean=[]
   for(const p of ps){
     if(!p||typeof p.kind!=='string'||p.kind==='combined'||p.combined!==undefined&&(p.combined!==true||p.kind!=='gpu'))return null
     const k=type(p)
     if(!Object.hasOwn(durations,k)||!durations[k].includes(p.seconds))return null
     const step={...fresh(k),seconds:p.seconds}
     if(k==='cpu'){
       if(!cpuModes().includes(p.cpuProfile)||!Number.isInteger(p.cpuThreads)||p.cpuThreads<0||p.cpuThreads>maxThreads())return null
       step.cpuProfile=p.cpuProfile;step.cpuThreads=p.cpuThreads
     }
     if(k==='gpu'){
       if(!widths.includes(p.renderWidth)||![1,2,3].includes(p.gpuMode))return null
       step.renderWidth=p.renderWidth;step.gpuMode=p.gpuMode
     }
     clean.push(step)
   }
   if(clean.filter(p=>p.combined).length>1||total(clean,rest)>budget)return null
   return clean
 }
 const dlg=document.createElement('dialog')
 dlg.id='scenarioBuilder';dlg.setAttribute('aria-labelledby','sb-title')
 dlg.innerHTML=`
 <div class="sb-head">
   <h2 id="sb-title">Конструктор проверок</h2>
   <button id="sb-close" class="icon" aria-label="Закрыть конструктор" autofocus>×</button>
 </div>
 <div class="sb-body">
   <div class="sb-toolbar">
     <label>Сценарий<select id="sb-preset">
       <option value="quick">Быстрая проверка</option>
       <option value="gaming">Игровой ПК</option>
       <option value="memory">Процессор и память</option>
       <option value="custom">Свой сценарий</option>
       <option value="saved" disabled>Сохранённый сценарий</option>
     </select></label>
     <label>Пауза между этапами<select id="sb-pause">
       <option value="30">30 с</option><option value="60">1 мин</option><option value="120">2 мин</option>
     </select></label>
     <button id="sb-save" class="secondary">Сохранить на ПК</button>
   </div>
   <p role="status" id="sb-message"></p>
   <div class="sb-editor">
     <section aria-labelledby="sb-sequence">
       <div class="line"><h3 id="sb-sequence">Порядок проверок</h3><span id="sb-count"></span></div>
       <ol id="sb-list"></ol>
       <div class="sb-add-row">
         <select id="sb-add-kind" aria-label="Новый этап"></select>
         <button id="sb-add" class="secondary">＋ Добавить</button>
       </div>
     </section>
     <section class="sb-panel" aria-labelledby="sb-current">
       <h3 id="sb-current"></h3>
       <div id="sb-fields"></div>
       <p id="sb-tip"></p>
     </section>
   </div>
   <div class="sb-notes" id="sb-safety">
     <p>Проверки идут по очереди. При перегреве или ошибке серия остановится.</p>
     <p id="sb-extra"></p>
     <p>Сохраните работу, подключите питание и проверьте охлаждение. Оставайтесь у компьютера. При неисправности возможны зависание и потеря данных.</p>
     <p>Модели устройств, показания датчиков и результаты останутся на этом компьютере.</p>
   </div>
 </div>
 <div class="sb-foot">
   <div>
     <div class="sb-total" role="status"><strong id="sb-total"></strong><span id="sb-rest"></span></div>
     <p id="sb-error" role="alert"></p>
     <label class="sb-consent"><input type="checkbox" id="sb-allow" aria-describedby="sb-safety"><span id="sb-confirm"></span></label>
   </div>
   <button id="sb-start" class="primary" disabled>Запустить серию</button>
 </div>`
 document.body.append(dlg)
 const el=id=>dlg.querySelector('#sb-'+id)
 const preset=el('preset'),pause=el('pause'),list=el('list'),addKind=el('add-kind'),allow=el('allow'),start=el('start')
 let plans=[],active=0,saved=null,draft=null
 const options=(values,current,label=x=>x)=>values.map(v=>`<option value="${v}"${v===current?' selected':''}>${esc(label(v))}</option>`).join('')
 const kinds=except=>Object.keys(titles).filter(k=>k!=='combined'||!plans.some((p,i)=>i!==except&&p.combined))
 const allowed=()=>local()&&state!=='running'&&!conf.pages&&!conf.buyer
 function open(){
   if(!allowed()||dlg.open)return
   saved=null;draft=null
   el('message').textContent=''
   try{
     const raw=localStorage.getItem(key)
     if(raw!==null){
       const entry=JSON.parse(raw)
       const clean=validate(entry.plans,entry.restSeconds)
       if(!clean)throw new Error()
       saved={plans:clean,restSeconds:entry.restSeconds}
     }
   }catch{el('message').textContent='Не удалось восстановить сценарий. Проверьте настройки перед запуском.'}
   preset.querySelector('[value="saved"]').disabled=!saved
   preset.value=saved?'saved':'quick'
   load()
   dlg.showModal()
   dlg.querySelector('.sb-body').scrollTop=0
   scene?.update(true,false)
 }
 function load(){
   const source=preset.value==='saved'?saved:preset.value==='custom'?draft:null
   plans=source?source.plans.map(p=>({...p})):templates[preset.value]()
   pause.value=String(source?.restSeconds??60)
   active=0;addKind.replaceChildren()
   refresh()
 }
 function edited(){
   preset.value='custom'
   draft={plans:plans.map(p=>({...p})),restSeconds:+pause.value}
   el('message').textContent=''
   refresh()
 }
 function refresh(){
   allow.checked=false
   const rest=+pause.value,seconds=total(plans,rest)
   el('count').textContent=plans.length+' / '+limit
   el('total').textContent=seconds?'По плану · '+duration(seconds):'Только сбор сведений'
   el('rest').textContent=plans.length>1?'Из них на паузы · '+duration((plans.length-1)*rest):'Без пауз'
   const valid=!!validate(plans,rest)
   el('error').textContent=valid?'':seconds>budget?'Предел с паузами — 60 мин. Сократите серию на '+duration(seconds-budget)+'.':'Проверьте параметры этапов.'
   start.disabled=true;el('save').disabled=allow.disabled=!valid
   pause.disabled=plans.length<2
   el('confirm').textContent=plans.some(p=>p.combined)?
     'Я сохранил работу и согласен на сбор показаний и все проверки, включая одновременную нагрузку на CPU и GPU.':
     'Я сохранил работу и согласен на все выбранные проверки и сбор показаний.'
   el('extra').textContent=[
     plans.some(p=>p.combined)?'Совместный тест одновременно нагружает CPU и GPU. Нужны оба датчика температуры.':'',
     plans.some(p=>['ssd','hdd'].includes(p.kind))?'Диски проверяются только на чтение. Сделайте резервную копию. Если диск уже сбоит, откажитесь от проверки.':''
   ].filter(Boolean).join(' ')
   const available=kinds()
   addKind.innerHTML=options(available,available.includes(addKind.value)?addKind.value:'ram',k=>titles[k])
   el('add').disabled=addKind.disabled=plans.length===limit
   renderList();renderFields()
 }
 function renderList(){
   list.innerHTML=plans.map((p,i)=>{
     const name=titles[type(p)],n=i+1
     const tool=(action,title,disabled)=>`<button data-action="${action}" aria-label="${title} этап ${n}" title="${title}"${disabled?' disabled':''}>${icon(action==='remove'?'close':'right',17)}</button>`
     return `<li data-index="${i}"><button data-action="select" aria-pressed="${i===active}" aria-controls="sb-fields">
       <span class="sb-number">${String(n).padStart(2,'0')}</span>${icon(p.combined?'watts':p.kind)}
       <span class="sb-name">${name}<small>${duration(p.seconds)}</small></span></button>
       ${tool('up','Поднять',!i)}${tool('down','Опустить',n===plans.length)}${tool('remove','Удалить',plans.length===1)}
     </li>`
   }).join('')
 }
 function renderFields(){
   const p=plans[active],k=type(p)
   const field=(id,title,values,current,label)=>`<label>${title}<select id="sb-${id}" data-field="${id}"${values.length===1?' disabled':''}>${options(values,current,label)}</select></label>`
   el('current').textContent='Этап '+(active+1)+' · Настройки'
   el('fields').innerHTML=field('kind','Проверка',kinds(active),k,v=>titles[v])+
     field('seconds','Длительность',durations[k],p.seconds,duration)+
     (k==='cpu'?field('cpuProfile','Инструкции CPU',cpuModes(),p.cpuProfile,v=>cpuNames[v])+
       field('cpuThreads','Потоки',Array.from({length:maxThreads()+1},(_,i)=>i),p.cpuThreads,v=>v||'Авто'):
     k==='gpu'?field('gpuMode','Цель в DirectX 11',[1,2,3],p.gpuMode,v=>modeLabels[v]+' · '+modeTargets[v])+
       field('renderWidth','Разрешение',widths,p.renderWidth,v=>v+' × '+v*9/16):'')
   el('tip').textContent={
     cpu:'«Авто» доверяет тестеру выбор инструкций или числа потоков. Для первого запуска оставьте оба параметра в этом режиме.',
     gpu:p.gpuMode===3?'Интенсивный режим требует датчиков загрузки, Hotspot и видеопамяти. Для ноутбука начните со щадящего режима.':'Цель относится к этапу DirectX 11. При нагреве нагрузка снижается. Разрешение экрана не изменится.',
     combined:'Совместная нагрузка длится одну минуту. Можно добавить один такой этап. Результат не подтверждает исправность блока питания.',
     ram:'Тестер запишет и сверит шаблоны в доступной части оперативной памяти.',
     ssd:'SMART и выборочное чтение SSD. Запись отключена.',
     hdd:'SMART и выборочное чтение HDD. Запись отключена.',
     mb:'Сведения о плате, BIOS и контроллерах без нагрузки. Время сбора сведений в план не входит.'
   }[k]
 }
 function focusRow(action='select'){
   const row=list.children[active]
   ;(row.querySelector('[data-action="'+action+'"]:enabled')||row.firstElementChild).focus()
 }
 list.onclick=e=>{
   const b=e.target.closest('button')
   if(!b||b.disabled)return
   active=+b.parentElement.dataset.index
   const action=b.dataset.action
   if(action==='select'){
     renderList();renderFields()
     if(matchMedia('(max-width:690px)').matches)el('kind').focus()
     else focusRow()
     return
   }
   if(action==='remove'){
     if(plans.length===1)return
     plans.splice(active,1);active=Math.min(active,plans.length-1)
   }else{
     const to=active+(action==='up'?-1:1)
     if(!plans[to])return
     ;[plans[active],plans[to]]=[plans[to],plans[active]]
     active=to
   }
   edited();focusRow(action==='remove'?'select':action)
 }
 el('fields').onchange=e=>{
   const {field}=e.target.dataset
   if(field==='kind')plans[active]=fresh(e.target.value)
   else plans[active][field]=field==='cpuProfile'?e.target.value:+e.target.value
   edited();el(field).focus()
 }
 el('add').onclick=()=>{
   if(plans.length>=limit||!kinds().includes(addKind.value))return
   plans.push(fresh(addKind.value));active=plans.length-1
   edited();el('kind').focus()
 }
 pause.onchange=edited
 preset.onchange=()=>{el('message').textContent='';load()}
 el('save').onclick=()=>{
   const clean=validate(plans,+pause.value)
   if(!clean)return
   const entry={plans:clean,restSeconds:+pause.value}
   try{
     localStorage.setItem(key,JSON.stringify(entry));saved=entry
     preset.querySelector('[value="saved"]').disabled=false
     preset.value='saved'
     el('message').textContent='Сценарий сохранён. При следующем открытии он загрузится автоматически.'
   }catch{el('message').textContent='Не удалось сохранить сценарий на этом компьютере.'}
 }
 allow.onchange=()=>{start.disabled=!allow.checked||!validate(plans,+pause.value)}
 start.onclick=()=>{
   const rest=+pause.value,clean=validate(plans,rest)
   if(!dlg.open||!allowed()||!allow.checked||!clean)return
   allow.checked=false;start.disabled=true
   dlg.close()
   startScenario(clean,rest)
 }
 el('close').onclick=()=>dlg.close()
 dlg.onclose=()=>{if(state!=='running')scene?.update(paused,false)}
 return {open}
})()
