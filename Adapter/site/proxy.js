// Server-only handler for the ByteBridge Worker. The browser supplies a listing ID only.
export async function connect(req,env,user){
  const reply=(status,data={})=>Response.json(data,{status,headers:{"Cache-Control":"no-store"}})
  if(!user?.userId||req.method!=="POST"||req.headers.get("origin")!==new URL(req.url).origin||
     !req.headers.get("content-type")?.startsWith("application/json"))return reply(403)
  if(Number(req.headers.get("content-length"))>1024)return reply(413)
  if(!env.BB_SERVICE_KEY||!env.BB_TESTER_API)return reply(503)
  const origin=new URL(env.BB_TESTER_API)
  if(origin.protocol!=="https:"||origin.href!==origin.origin+"/")return reply(503)
  try {
    const {listing,job}=await req.json()
    if(typeof listing!=="string"||listing.length>80||job!==undefined&&!/^[a-f0-9-]{36}$/.test(job))return reply(400)
    const lot=await env.DB.prepare("SELECT l.data FROM lots l JOIN members m ON m.id=l.seller WHERE l.id=? AND l.seller=? AND l.state='draft' AND m.blocked=0").bind(listing,user.userId).first()
    if(!lot)return reply(403)
    const {cat}=JSON.parse(lot.data)
    if(!["gpu","cpu","ram","ssd","hdd","mb"].includes(cat))return reply(400)
    const r=await fetch(origin.origin+"/v1/jobs"+(job?"/"+job:""),{method:job?"GET":"POST",redirect:"error",headers:{authorization:"Bearer "+env.BB_SERVICE_KEY,"content-type":"application/json"},body:job?undefined:JSON.stringify({listing,kind:cat})})
    if(!r.ok)return reply(r.status)
    const data=await r.json()
    if(!job)return reply(201,{...data,download:origin.origin+"/v1/download"})
    if(data.listing!==listing||data.kind!==cat)return reply(403)
    const out={state:data.state}
    if(data.report){
      const {model,reason,elapsed,missing,samples}=data.report
      out.summary={model,reason,elapsed,missing,count:samples.length}
    }
    return reply(200,out)
  }catch{return reply(503)}
}
