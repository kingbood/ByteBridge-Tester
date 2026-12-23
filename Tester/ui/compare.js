'use strict'
window.ProCompare=(()=>{
 const view=document.createElement('dialog')
 view.id='proComparison'
 view.setAttribute('aria-labelledby','comparisonTitle')
 document.body.append(view)
 const labels={temp:'Температура, °C',hotspot:'Hotspot, °C',memoryC:'Температура памяти, °C',mhz:'Ядро, МГц',
  memoryMhz:'Память, МГц',watts:'Мощность, Вт',rpm:'Вентилятор, об/мин',load:'Загрузка, %',fps:'Кадры в секунду'}
 const other={elapsed:'Время, с',errors:'Ошибки',sceneFps:'Сцена, FPS',checkedGflops:'Вычисления, GFLOPS',
  sha256MiBs:'CPU SHA-256, МиБ/с',fileReadMiBs:'Чтение файла, МиБ/с',writeMiBs:'Запись, МиБ/с',
  sampleReadMiBs:'Чтение, МиБ/с',extendedReadMiBs:'Полное чтение, МиБ/с',
  vramBufferMiB:'Буфер GPU, МиБ',vramWrittenMiB:'Записано в буфер, МиБ',vramComparedMiB:'Сверено в буфере, МиБ',
  vramCheckedMiB:'Проверено полным проходом, МиБ',
  vramCoveragePct:'Покрытие физической VRAM, %',vramBudgetCoveragePct:'Покрытие бюджета GPU, %',
  ramCheckedMiB:'Проверено ОЗУ, МиБ',ramCoveragePct:'Покрытие ОЗУ, %'}
 const context={kind:'Компонент',model:'Модель',api:'Движок',profile:'Параметры',driver:'Драйвер',
  build:'Сборка тестера',version:'Версия отчёта',mode:'Режим',planned:'План, с',state:'Завершение'}
 const states={completed:'Завершено',fault:'Ошибки',incomplete:'Не завершено',diagnostic:'Диагностика',cancelled:'Остановлено'}
 const colors=['var(--blue)','#d68318','#139873','#b66bd9','#cb515c','#589795','#888f32','#8e79ef']
 const valid=Number.isFinite,fmt=n=>valid(n)?n.toLocaleString('ru-RU',{maximumFractionDigits:2}):'Нет данных'
 const date=r=>valid(Date.parse(r.started))?new Date(r.started).toLocaleString('ru-RU',{dateStyle:'short',timeStyle:'medium'}):'Дата неизвестна'
 const esc=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]))
 const stamp=s=>Math.floor(s/60)+':'+String(Math.floor(s%60)).padStart(2,'0')
 let items=[],selected=[],channel='temp',notice='',pending=false
 function delta(key,n,base){
  if(!valid(n)||!valid(base))return ''
  const d=n-base,sign=d>0?'+':''
  const percent=base>0&&!/^(temp|hotspot|memoryC|load|errors)|Pct$/.test(key)
  return '<small>Δ '+sign+fmt(d)+(percent?' · '+sign+fmt(100*d/base)+'%':'')+'</small>'
 }
 function graph(rows){
  const samples=rows.map(r=>{const i=r.channels.indexOf(channel);return i<0?[]:r.series.map(v=>[v[0],v[1+i]])})
  let low=Infinity,high=-Infinity,end=1
  for(const series of samples)for(const [sec,v] of series){
   if(valid(sec))end=Math.max(end,sec)
   if(valid(v)){low=Math.min(low,v);high=Math.max(high,v)}
  }
  if(!valid(low))return '<p>Нет измерений для этого графика.</p>'
  const margin=Math.max(1,(high-low)*.1)
  low-=margin;high+=margin
  let svg='<svg class="cmpChart" role="img" aria-label="'+labels[channel]+' по времени" viewBox="0 0 840 210">'
  for(let i=0;i<5;i++){
   const y=12+i*42,x=72+i*182
   svg+='<path d="M72 '+y+'h728"/><text x="63" y="'+(y+4)+'" text-anchor="end">'+fmt(high-(high-low)*i/4)+'</text><text x="'+x+'" y="201" text-anchor="middle">'+stamp(end*i/4)+'</text>'
  }
  samples.forEach((s,i)=>{
   let d='',gap=true
   for(const [t,v] of s){
    if(!valid(t)||!valid(v)){gap=true;continue}
    const x=(72+728*t/end).toFixed(2),y=(12+168*(high-v)/(high-low)).toFixed(2)
    d+=(gap?'M':'L')+x+' '+y+(gap?'l.01 0':'');gap=false
   }
   if(d)svg+='<path style="stroke:'+colors[i]+';stroke-width:2.5;stroke-linecap:round" d="'+d+'"/>'
  })
  return svg+'</svg>'
 }
 function content(){
  const rows=selected.map(i=>items[i])
  if(rows.length<2)return '<p>Выберите от двух до восьми проверок для сравнения.</p>'
  const different=key=>new Set(rows.map(r=>r[key]??'')).size>1
  const warnings=Object.keys(context).filter(different).map(k=>context[k])
  if(different('device'))warnings.push('идентификатор устройства')
  if(different('cycle'))warnings.push('цикл')
  const times=rows.map(r=>r.metrics.elapsed).filter(valid)
  if(times.length>1&&Math.max(...times)-Math.min(...times)>1)warnings.push('фактическая длительность')
  if(rows.some(r=>r.kind==='gpu'&&(!r.api||!r.driver||!r.device)||!r.build))warnings.push('часть условий неизвестна')
  if(rows.some(r=>!['completed','diagnostic'].includes(r.state)))warnings.push('не все тесты завершены без замечаний')
  const warning=warnings.length?'<p class="cmpWarn">Сопоставимость ограничена. '+esc(warnings.join(' · '))+'.</p>':''
  const fields={...other}
  for(const [key,name] of Object.entries(labels)){
   fields[key]=name+' · среднее'
   fields[key+'Max']=name+' · пик'
  }
  const header='<tr><th>Отчёт</th>'+rows.map((r,i)=>'<th><span style="color:'+colors[i]+'">● '+(i+1)+'</span> '+esc(date(r))+'</th>').join('')+'</tr>'
  const measures=Object.entries(fields).filter(([k])=>rows.some(r=>valid(r.metrics[k]))).map(([k,name])=>
   '<tr><th>'+name+'</th>'+rows.map((r,i)=>'<td>'+fmt(r.metrics[k])+(i?delta(k,r.metrics[k],rows[0].metrics[k]):'')+'</td>').join('')+'</tr>').join('')
  const config=Object.entries(context).filter(([k])=>rows.some(r=>r[k]!=null&&r[k]!=='')).map(([k,title])=>
   '<tr><th>'+title+'</th>'+rows.map(r=>'<td>'+esc((k==='state'?states[r.state]:r[k])||'Нет данных')+'</td>').join('')+'</tr>').join('')
  return warning+'<div class="cmpRow"><label>Динамика <select id="cmpMetric">'+Object.entries(labels).map(([k,name])=>
   '<option value="'+k+'" '+(k===channel?'selected':'')+'>'+name+'</option>').join('')+'</select></label><small>Время от старта · мин:с</small></div>'+
   '<div id="cmpGraph">'+graph(rows)+'</div><p>По датам от ранних к поздним. Δ показывает изменение относительно первого отчёта. Различия сами по себе не доказывают неисправность или износ.</p>'+
   '<div class="cmpScroll"><table><thead>'+header+'</thead><tbody>'+config+measures+'</tbody></table></div>'
 }
 function paint(){
  view.innerHTML='<div class="cmpRow"><h2 id="comparisonTitle">Сравнение <small>PRO</small></h2><button data-cmp="close" aria-label="Закрыть">×</button></div>'+
   '<div class="cmpRow"><p>Загрузите сохранённые отчёты или одну сессию с несколькими этапами. Файлы останутся на этом ПК.</p>'+
   '<button class="primary" data-cmp="files" '+(pending?'disabled':'')+'>'+(pending?'Чтение…':'Выбрать JSON')+'</button></div>'+
   '<p role="status">'+esc(notice)+'</p>'+
   (items.length?'<div class="cmpList">'+items.map((r,i)=>{
     const n=selected.indexOf(i)
     return '<label><input type="checkbox" value="'+i+'" '+(n>=0?'checked':selected.length>=8?'disabled':'')+'><span style="color:'+(n>=0?colors[n]:'var(--muted)')+'">'+(n>=0?n+1:'–')+'</span>'+
     '<b>'+esc(r.model)+'</b> '+esc([r.api,r.profile,r.cycle?'Цикл '+r.cycle:null,r.step,date(r)].filter(Boolean).join(' · '))+'</label>'
   }).join('')+'</div><section>'+content()+'</section>':'')
 }
 view.addEventListener('change',e=>{
  if(e.target.id==='cmpMetric'){
   channel=e.target.value;view.querySelector('#cmpGraph').innerHTML=graph(selected.map(i=>items[i]));return
  }
  if(e.target.type==='checkbox'){
   const scroll=view.querySelector('.cmpList').scrollTop
   selected=Array.from(view.querySelectorAll('input:checked'),el=>+el.value).slice(0,8)
   paint();view.querySelector('.cmpList').scrollTop=scroll
  }
 })
 view.addEventListener('click',e=>{
  const action=e.target.closest('button')?.dataset.cmp
  if(action==='close')view.close()
  if(action==='files'){pending=true;notice='';paint();send('proCompare')}
 })
 view.onclose=()=>{pending=false;items=[];selected=[];notice='';view.replaceChildren()}
 function open(){
  if(!TesterAccount.has('compare')){TesterAccount.open();return}
  paint();if(!view.open)view.showModal()
 }
 function receive(m){
  if(!view.open)return
  pending=false;notice=m.reason||''
  if(Array.isArray(m.reports)){
   items=m.reports.slice().sort((a,b)=>(Date.parse(a.started)||0)-(Date.parse(b.started)||0))
   selected=items.slice(0,8).map((_,i)=>i)
   channel=Object.keys(labels).find(k=>items.some(r=>valid(r.metrics[k])))||'temp'
  }
  paint()
 }
 return {open,receive}
})()
