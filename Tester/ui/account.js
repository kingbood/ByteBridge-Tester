'use strict'
// A projection of native state. The WebView never receives the session secret,
// downloads a proof or grants itself access. All start checks run in .NET.
const TesterAccount=(()=>{
 let data=null,redraw,restricted=false
 const labels={scenario:'Конструктор сценариев',queue:'Автоматическая очередь',multiGpu:'MULTI-GPU',multiTest:'MULTI TEST',loops:'Циклические испытания',pdf:'Отчёты PDF',cloudHistory:'Облачная история',compare:'Сравнение результатов'}
 const statuses={FREE:'Бесплатный режим',TRIAL:'Пробный период',ACTIVE:'Активна',CANCELLED:'Продление отключено',EXPIRED:'Срок подписки истёк',SUSPENDED:'Приостановлена'}
 const view=document.createElement('dialog')
 view.id='accountPanel'
 view.setAttribute('aria-labelledby','accountTitle')
 document.body.append(view)
 const number=n=>String(n).padStart(3,'0')
 const date=t=>new Date(t).toLocaleDateString('ru-RU',{year:'numeric',month:'long',day:'numeric'})
 const time=t=>new Date(t).toLocaleString('ru-RU',{dateStyle:'short',timeStyle:'short'})
 const active=()=>data?.confirmedUntil>Date.now()&&(!data.endsAt||data.tier==='FREE'||data.endsAt>Date.now())
 const has=id=>active()&&data.features?.includes(id)
 const mayBuild=()=>!data||data.legacyScenario===true||has('scenario')
 const command=(name,target)=>send('account',{command:name,...(target?{target}:{})})
 const medal='<svg class="bbFounder" width="32" height="36" viewBox="0 0 56 60" aria-hidden="true"><path d="M28 1 52 15v29L28 59 4 44V15z" fill="#0b477e" stroke="#f5c675" stroke-width="1.5"/><path d="m28 6 19 11v24L28 53 9 41V17z" fill="#126cba" stroke="#73bfff"/><path d="M20 17h9a6 6 0 1 1 0 12h-9zm0 12h10a6.5 6.5 0 1 1 0 13H20zm4-9v19" fill="none" stroke="white" stroke-width="3.3" stroke-linejoin="round"/><path d="m42 3 2.4 7.6L52 13l-7.6 2.5L42 23l-2.4-7.5L32 13l7.6-2.4z" fill="#ffdb83" stroke="#133d68"/></svg>'
 function decorate(){
   if(!data)return
   const profile=$('profile'),founder=has('badges')&&data.founder
   profile.innerHTML=founder?medal:icon('profile',21)
   profile.title='Аккаунт ByteBridge · '+(active()?data.tier:'FREE')+(founder?' · Основатель #'+number(founder.number):'')
   profile.setAttribute('aria-label',profile.title)
   const builder=$('deskScenario')
   if(builder){
     builder.dataset.locked=String(!mayBuild())
     builder.title=mayBuild()?'Открыть конструктор проверок':'Узнать об условиях доступа к конструктору'
     const svg=builder.querySelector('svg')
     if(svg)svg.outerHTML=icon(mayBuild()?'play':'lock',18)
   }
 }
 function update(value){
   data=value
   clearTimeout(redraw)
   if(!data)return
   decorate()
   if(view.open)paint()
   if(active()){
     const until=Math.min(data.confirmedUntil,data.tier!=='FREE'&&data.endsAt||Infinity)
     redraw=setTimeout(()=>update(data),Math.max(100,until-Date.now()+100))
   }
 }
 function button(action,label,cls='secondary',target=''){
   return '<button class="'+cls+'" data-act="'+action+'"'+(target?' data-target="'+esc(target)+'"':'')+(data.busy&&!['cancel','open','close'].includes(action)?' disabled':'')+'>'+label+'</button>'
 }
 function paint(){
   const a=data,ok=active(),f=ok&&a.founder
   const last=view.scrollTop
   let details='',buttons=''
   if(a.pairing){
     details='<p>Войдите на сайте ByteBridge и подтвердите этот код, только если он совпадает с кодом в браузере.</p><strong class="accountCode">'+esc(a.pairing.code)+'</strong><p>Код действует до '+time(a.pairing.expiresAt)+'. Не сообщайте его другим людям.</p>'
     buttons=button('cancel','Отменить вход')+button('open','Открыть сайт','primary')
   }else{
     if(restricted&&!mayBuild())details+='<p class="notice">Для запуска сценария нужны подтверждённые права на этом компьютере. Сохранённые сценарии останутся на месте.</p>'
     if(!a.signedIn){
       details+='<p>Локальная диагностика бесплатна. Запускайте отдельные проверки и сохраняйте результаты без входа и интернета.</p>'
       if(a.available)details+='<p>Для профессиональных функций подтвердите вход в браузере. На сайт передаётся случайный номер этой установки. Отчёты остаются на компьютере.</p>'
       else details+='<p>Подключение аккаунта в этой сборке недоступно.</p>'
       buttons=button('profile','Открыть профиль')+(a.available?button('pair','Войти через сайт','primary'):'')
     }else{
       if(f&&has('badges'))details+='<section class="accountMember" title="Один из первых участников программы. Статус не подтверждает надёжность продавца.">'+medal+'<div><b>Основатель ByteBridge #'+number(f.number)+'</b><small>С '+date(f.joinedAt)+' · пожизненная скидка '+f.discount+'% на PRO</small></div></section>'
       else if(f)details+='<p>Ваша постоянная скидка на PRO · '+f.discount+'%</p>'
       if(!ok)details+='<p class="notice">Срок подтверждения прав истёк. Подключитесь к интернету и обновите данные. Локальная диагностика доступна.</p>'
       else{
         const features=Object.keys(labels).filter(has)
         if(features.length)details+='<h3>Доступно на этом устройстве</h3><div class="accountList">'+features.map(id=>'<span>'+icon('check',16)+labels[id]+(a.experimental?.includes(id)?'<em>BETA</em>':'')+'</span>').join('')+'</div>'
         details+='<p class="accountFine">'+(a.offline?'Офлайн. ':'')+'Права подтверждены до '+time(a.confirmedUntil)+'.</p>'
       }
       details+='<h3>Активированные устройства</h3>'
       if(!a.activated)details+='<p>'+esc(a.label)+' · этот компьютер не активирован.</p>'
       for(const d of a.devices||[])details+='<div class="accountDevice"><span>'+esc(d.label)+(d.current?' · этот компьютер':'')+'</span>'+button('deactivate','Отключить','link',d.id)+'</div>'
       if(!a.activated&&ok)details+=button('activate','Активировать этот компьютер','secondary')
       buttons=button('logout','Выйти')+button('profile','Профиль на сайте')+button('sync','Обновить','primary')
     }
   }
   const name=ok&&a.displayName||'Аккаунт ByteBridge'
   const explanation=ok?(statuses[a.state]||'')+(a.tier!=='FREE'&&a.endsAt?' до '+date(a.endsAt):a.state==='ACTIVE'?' · бессрочно':''):'Локальный режим'
   view.innerHTML='<div class="accountHead"><div><h2 id="accountTitle">'+esc(name)+'</h2><p>'+esc(explanation)+'</p></div><b class="planName">'+esc(ok?a.tier:'FREE')+'</b><button class="icon" data-act="close" aria-label="Закрыть аккаунт">'+icon('close',18)+'</button></div><div class="accountBody">'+details+'<p class="accountStatus" role="status">'+esc(a.busy&&!a.pairing?'Обновляем данные…':a.notice||'')+'</p></div><div class="accountFoot">'+buttons+'</div>'
   view.scrollTop=last
 }
 function open(lock=false){
   if(!data||state==='running')return false
   restricted=lock
   paint()
   if(!view.open)view.showModal()
   return true
 }
 view.onclose=()=>{if(data?.pairing||data?.busy&&!data?.signedIn)command('cancel')}
 view.onclick=e=>{
   const b=e.target.closest('button[data-act]')
   if(!b||b.disabled)return
   const action=b.dataset.act
   if(action==='close'){view.close();return}
   if(action==='profile'){view.close();send('openProfile');return}
   if(action==='deactivate'){
     b.dataset.act='confirm'
     b.textContent='Подтвердить отключение'
     return
   }
   command(action==='confirm'?'deactivate':action,b.dataset.target)
 }
 return {open,update,decorate,mayBuild,has}
})()
