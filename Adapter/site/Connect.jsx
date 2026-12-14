import React,{useEffect,useState} from "react"

export const testerTypes=["gpu","cpu","ram","ssd","hdd","mb"]
async function request(listing,job){
 const r=await fetch("/api/tester",{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({listing,job}),cache:"no-store"})
 if(!r.ok)throw Error("Проверка недоступна. Проверьте авторизацию или подключение сервера.")
 return r.json()
}
export function Connect({lot}){
 const [active,setActive]=useState(null),[status,setStatus]=useState(""),[busy,setBusy]=useState(false)
 const [summary,setSummary]=useState(null)
 const local=typeof document!=="undefined"&&!!document.querySelector('meta[name="bytebridge-build"][content="mono-web-v1"]')
 useEffect(()=>{
   if(!active?.job||summary)return
   let closed=false
   const timer=setInterval(async()=>{
     try{
       const reply=await request(lot.id,active.job)
       if(closed)return
       if(reply.state==="received"){setSummary(reply.summary);setStatus("Отчёт получен. Сертификация не выдана.");clearInterval(timer)}
       if(reply.state==="expired"){setStatus("Задание истекло. Запустите проверку снова.");clearInterval(timer)}
       if(reply.state==="claimed")setStatus("Задание в клиенте. После проверки результат появится здесь.")
     }catch{if(!closed)setStatus("Не удалось обновить состояние. Повторяем подключение…")}
   },5000)
   return ()=>{closed=true;clearInterval(timer)}
 },[active,lot.id,summary])
 async function open(download){
   if(busy)return
   setBusy(true);setSummary(null)
   try{
     if(local){
       if(download){
         const a=document.createElement("a")
         a.href=new URL("ByteBridge-Setup.exe",document.baseURI).href
         a.download="ByteBridge-"+lot.cat+".exe";document.body.append(a);a.click();a.remove()
       }else location.href="bytebridge://local/"+lot.cat
       setStatus("Автономный режим. GitHub Pages не принимает отчёты.")
       return
     }
     const task=await request(lot.id)
     setActive(task)
     if(download){
       const form=document.createElement("form"),input=document.createElement("input")
       form.action=task.download;form.method="post";input.type="hidden";input.name="ticket";input.value=task.ticket
       form.append(input);document.body.append(form);form.submit();form.remove()
       setStatus("Откройте скачанный установщик в течение 15 минут.")
     }else{
       location.href="bytebridge://test/"+task.ticket
       setStatus("Разрешите браузеру открыть ByteBridge. Если клиента нет, скачайте его.")
     }
   }catch(e){setStatus(e.message)}finally{setBusy(false)}
 }
 return <div className="stack">
   <strong>ByteBridge Hardware Tester</strong>
   <small>Windows 10/11 x64 · {local?"Локальный запуск без отправки отчётов":"Категория из объявления"}</small>
   <button className="primary" disabled={busy} onClick={()=>open(true)}>Проверить комплектующее</button>
   <button className="secondary" disabled={busy} onClick={()=>open(false)}>Уже установлен · Открыть</button>
   <p role="status">{status}</p>
   {summary&&<div className="notice"><strong>{summary.model}</strong><p>{summary.reason}</p>
     <small>Время под нагрузкой или наблюдением {summary.elapsed} с · {summary.count} замеров</small>
     {summary.missing.length>0&&<p>Нет данных или не проверено · {summary.missing.join(", ")}</p>}
   </div>}
 </div>
}
