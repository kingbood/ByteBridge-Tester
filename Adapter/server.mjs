import {createServer} from 'node:http'
import {DatabaseSync} from 'node:sqlite'
import {createHash,createPrivateKey,createPublicKey,generateKeyPairSync,randomBytes,randomUUID,sign,verify,timingSafeEqual} from 'node:crypto'
import {readFileSync,writeFileSync,existsSync,mkdirSync,statSync,createReadStream} from 'node:fs'
import {join,resolve} from 'node:path'
import {fileURLToPath} from 'node:url'

const profiles={gpu:1200,cpu:900,ram:900,ssd:60,hdd:120,mb:0}
const sha=s=>createHash('sha256').update(s).digest('hex')
const b64=data=>Buffer.from(data,'base64')
const valid=(ok,status=400)=>{if(!ok)throw Object.assign(new Error('Rejected'),{status})}
const isId=s=>typeof s==='string'&&/^[a-zA-Z0-9_-]{1,80}$/.test(s)
const verifySignature=(pub,data,sig)=>verify('sha256',data,{key:pub,dsaEncoding:'ieee-p1363'},b64(sig))
const signRaw=(key,str)=>sign('sha256',Buffer.from(str),{key,dsaEncoding:'ieee-p1363'}).toString('base64')
function publicKey(text) {
  try {
    const k=createPublicKey({key:b64(text),type:'spki',format:'der'})
    valid(k.asymmetricKeyType==='ec'&&k.asymmetricKeyDetails.namedCurve==='prime256v1')
    return k
  } catch {valid(false)}
}
function checkReport(r,j,now){
  const durations={gpu:[1200,2700,5400],cpu:[900,2700,5400],ram:[1800,5400,14400],ssd:[300,1200,86400],hdd:[900,3600,86400],mb:[300,1800,3600]}
  const plan=r?.plan,level=plan?.level??0
  valid([0,1,2,3].includes(level)&&!plan?.combined&&!plan?.scenario&&!plan?.localSensors&&!plan?.dxProbe&&!plan?.cpuProfile&&!plan?.cpuThreads)
  if(level){
    valid(plan.seconds===durations[j.kind][level-1]&&!plan.write)
    valid(j.kind==='gpu'||(!plan.renderWidth&&!plan.gpuMode))
    j.seconds=plan.seconds
  }else if(j.kind==='gpu'){
    valid([1200,1800].includes(r?.plan?.seconds)&&!r.plan.dxProbe)
    j.seconds=r.plan.seconds
  }
  valid(r?.version==='0.8.0'&&[false,undefined].includes(r.plan?.extended)&&r.plan?.kind===j.kind&&r.plan.seconds===j.seconds)
  valid(typeof r.plan.write==='boolean'&&(!r.plan.write||j.kind==='ssd'))
  valid(['completed','incomplete','fault'].includes(r.state))
  valid(Number.isSafeInteger(r.errors)&&r.errors>=0&&Number.isSafeInteger(r.passes)&&r.passes>=0)
  valid(typeof r.model==='string'&&r.model.length<512&&typeof r.reason==='string'&&r.reason.length<1024)
  valid(Array.isArray(r.samples)&&r.samples.length<=(level?19210:2404)&&Array.isArray(r.missing)&&r.missing.length<=128)
  valid(r.results&&r.facts&&typeof r.results==='object'&&typeof r.facts==='object')
  valid(Object.values(r.results).every(Number.isFinite)&&Object.values(r.facts).every(v=>typeof v==='string'&&v.length<=512))
  valid(/^[a-f0-9]{64}$/.test(r.snapshot))
  valid(Number.isFinite(r.elapsed)&&r.elapsed>=0&&r.elapsed<=j.seconds+5)
  const start=Date.parse(r.started), finish=Date.parse(r.finished)
  valid(start>=j.claimed-120000&&finish>=start&&Math.abs(now-finish)<120000&&finish-start+1500>=r.elapsed*1000)
  valid(now-j.claimed+1500>=r.elapsed*1000)
  let prev=-1
  const loaded=['gpu','cpu','ram'].includes(j.kind)
  const max={gpu:80,cpu:82,ram:70,ssd:60,hdd:48}[j.kind]
  for(const s of r.samples){
    valid(Number.isFinite(s.sec)&&s.sec>=prev&&s.sec<=j.seconds+5&&typeof s.phase==='string')
    if(r.state==='completed'&&max){
      valid(Number.isFinite(s.temp)&&s.temp>=5&&s.temp<max&&s.temp<r.results.stopC)
      valid(s.hotspot==null||(Number.isFinite(s.hotspot)&&s.hotspot<92))
      valid(s.memoryC==null||(Number.isFinite(s.memoryC)&&s.memoryC<(j.kind==='ram'?65:88)))
      if(loaded)valid(s.sec-prev<4)
    }
    prev=s.sec
  }
  if(r.state==='completed'){
    valid(!r.errors&&r.model.length>0&&r.configuration?.length===64)
    if(loaded) valid(r.elapsed>=j.seconds&&prev>=j.seconds-3&&r.passes>0&&r.samples.length>j.seconds/2)
    const p=r.results
    valid(['wheaEvents','displayResets','diskEvents','thermalFlags','slowdownFlags','sensorLosses'].every(key=>p[key]==null||p[key]===0))
    if(loaded) valid(p.tempSamples===r.samples.length-1&&p.activeSec>0&&p.activeSec<=r.elapsed+.05)
    if(j.kind==='gpu')valid(p.gpuPreflightErrors===0&&p.vramErrors===0&&p.computeErrors===0&&p.integerErrors===0&&p.integerRuns>0&&p.vramInitialRounds>=12&&p.vramWarmRounds>=12&&p.vramRounds>=p.vramInitialRounds+p.vramWarmRounds&&p.vramBufferMiB>=32&&p.vramBufferMiB<=8192&&(p.thermalFlags??0)===0)
    if(j.kind==='gpu')valid(r.results.checkedGflops>0&&['vram','stress','render','warmVram','bench'].every(p=>r.samples.some(s=>s.phase===p)))
    if(j.kind==='gpu'){
      valid(p.vramPatterns===12&&p.vramSegments===p.vramBufferMiB/16&&Number.isInteger(p.vramSegments)&&p.vramHostWords>=p.vramRounds*p.vramSegments*256&&p.vramHostWords%256===0)
      valid([1,2,3].includes(p.dxMode)&&p.dxMode===r.plan.gpuMode)
      const dx=r.samples.filter(s=>s.phase==='render')
      valid(dx.length>0&&dx.every(s=>(p.dxMode===1||Number.isFinite(s.load)&&s.load>=0&&s.load<=100)&&(p.dxMode!==3||s.hotspot>=5&&s.memoryC>=5)))
      const loads=dx.map(s=>s.load).filter(Number.isFinite)
      valid(loads.length?Math.abs(p.dxLoad-loads.reduce((sum,n)=>sum+n,0)/loads.length)<=.0051:p.dxLoad==null)
      valid([640,960,1280,1600,1920,2560,3840].includes(p.dxWidth)&&p.dxHeight===p.dxWidth*9/16&&p.dxWidth===(r.plan.renderWidth??640)&&Number.isSafeInteger(p.dxFrames)&&p.dxFrames>=60&&p.dxPixels===p.dxFrames*p.dxWidth*p.dxHeight&&p.dxFps>0&&p.dxErrors===0&&p.dxHresult==null&&p.dxActiveSec>0&&p.dxActiveSec<=p.renderSec&&p.renderSec>=j.seconds/2&&p.renderSec<=j.seconds/2+3)
    }
    if(j.kind==='cpu')valid(p.cpuIntegerErrors===0&&p.cpuIntegerChecks===r.passes*16&&p.cpuIntegerChecks===p.cpuFloatChecks&&p.sha256MiBs>0&&p.shaErrors===0&&p.cpuFloatErrors===0&&p.cpuFloatChecks>0)
    if(j.kind==='ram')valid(p.ramPatterns===12&&r.passes>=12&&p.ramVerifiedMiB===r.passes*p.bufferMiB&&p.ramErrors===0&&p.bufferMiB>=64)
    if(['ssd','hdd'].includes(j.kind)){
      valid(p.smartSamples>=2&&!(p.availableSpare<p.spareThreshold)&&(!p.sampleMiB||p.readErrors===0)&&r.facts.SMART==='Good'&&r.samples.length>=2)
      if(level){
        valid(p.readErrors===0&&p.readCoveragePct>0&&p.readCoveragePct<=100)
        valid(level===3?p.extendedComplete===1&&p.readCoveragePct===100:r.elapsed>=j.seconds)
        if(j.kind==='hdd')valid(p.pending===0&&p.reallocated===0)
      }
      if(!level&&j.kind==='hdd')valid(r.results.sampleMiB===256&&r.results.pending===0&&r.results.reallocated===0)
      if(!level&&j.kind==='ssd')valid(r.results.sampleMiB===128||r.results.fileReadMiBs>0)
      if(r.plan.write)valid(r.results.writtenMiB===64&&r.results.writeMiBs>0)
    }
    if(level&&j.kind==='mb')valid(p.boardObservationSec>=j.seconds&&p.boardPnpScans>=2&&p.pnpGroupErrors===0)
    if(j.kind==='mb')valid(Object.keys(r.facts).length>0)
  }
}
async function body(req,limit) {
  valid(Number(req.headers['content-length']||0)<=limit,413)
  let bytes=0, list=[]
  for await (const chunk of req) {bytes+=chunk.length;valid(bytes<=limit,413);list.push(chunk)}
  return Buffer.concat(list).toString('utf8')
}
function parse(str){try{return JSON.parse(str)}catch{valid(false)}}
export function createAdapter({dir,secret,installer,clock=Date.now}){
  if(!secret||secret.length<32) throw Error('BB_SERVICE_KEY должен содержать не менее 32 случайных символов')
  mkdirSync(dir,{recursive:true,mode:0o700})
  const keyPath=join(dir,'signing.pem')
  if(!existsSync(keyPath)){
    const pair=generateKeyPairSync('ec',{namedCurve:'prime256v1'})
    writeFileSync(keyPath,pair.privateKey.export({type:'pkcs8',format:'pem'}),{mode:0o600,flag:'wx'})
  }
  const key=createPrivateKey(readFileSync(keyPath))
  const pub=createPublicKey(key)
  writeFileSync(join(dir,'public.pem'),pub.export({type:'spki',format:'pem'}))
  const db=new DatabaseSync(join(dir,'tester.db'))
  db.exec(readFileSync(new URL('./schema.sql',import.meta.url),'utf8'))
  const stmt=sql=>db.prepare(sql)
  const log=(job,name)=>stmt('INSERT INTO events(job,at,event) VALUES(?,?,?)').run(job,clock(),name)
  const limits=new Map()
  const server=createServer(async(req,res)=>{
    const send=(code,data)=>{res.writeHead(code,{'Content-Type':'application/json; charset=utf-8'});res.end(JSON.stringify(data))}
    res.setHeader('Cache-Control','no-store');res.setHeader('X-Content-Type-Options','nosniff')
    try{
      const path=req.url,method=req.method
      const auth=req.headers.authorization||''
      const trusted=timingSafeEqual(Buffer.from(sha(auth)),Buffer.from(sha('Bearer '+secret)))
      const addr=req.socket.remoteAddress, minute=Math.floor(clock()/60000)
      if(!trusted){
        const rate=limits.get(addr)
        const n=rate?.minute===minute?rate.n+1:1
        limits.set(addr,{minute,n});valid(n<=240,429)
      }
      if(method==='POST'&&path==='/v1/download'){
        const ticket=new URLSearchParams(await body(req,512)).get('ticket')
        valid(/^[a-f0-9]{48}$/.test(ticket)&&stmt('SELECT 1 FROM jobs WHERE ticket_hash=? AND expires>?').get(sha(ticket),clock()),403)
        valid(installer&&existsSync(installer),503)
        const size=statSync(installer).size
        res.writeHead(200,{'Content-Type':'application/octet-stream','Content-Disposition':'attachment; filename="ByteBridge-'+ticket+'.exe"','Content-Length':size})
        createReadStream(installer).on('error',()=>res.destroy()).pipe(res);return
      }
      valid(!req.headers.origin,403)
      if(path.startsWith('/v1/jobs'))valid(trusted,403)
      if(method==='GET'&&/^\/v1\/jobs\/[0-9a-f-]{36}$/.test(path)){
        const j=stmt('SELECT * FROM jobs WHERE id=?').get(path.split('/').pop());valid(j,404)
        const out={job:j.id,listing:j.listing,kind:j.kind,seconds:j.seconds,
          state:j.received?'received':j.expires<=clock()?'expired':j.claimed?'claimed':'created'}
        if(j.received){
          valid(verifySignature(pub,Buffer.from(j.receipt),j.seal),409)
          const receipt=parse(j.receipt)
          valid(receipt.digest===sha(b64(j.payload))&&receipt.job===j.id&&receipt.listing===j.listing&&receipt.kind===j.kind,409)
          Object.assign(out,{report:parse(b64(j.payload).toString()).report,receipt:j.receipt,seal:j.seal,payload:j.payload})
        }
        return send(200,out)
      }
      valid(method==='POST'&&req.headers['content-type']?.startsWith('application/json'),400)
      const data=parse(await body(req,path==='/v1/reports'?12_000_000:4096)),now=clock()
      if(path==='/v1/jobs'){
        valid(isId(data?.listing)&&Object.hasOwn(profiles,data.kind)&&typeof data.kind==='string')
        const id=randomUUID(),ticket=randomBytes(24).toString('hex'),expires=now+15*60*1000
        stmt('UPDATE jobs SET expires=0, ticket_hash=NULL WHERE listing=? AND received IS NULL').run(data.listing)
        stmt('INSERT INTO jobs(id,listing,kind,seconds,created,expires,ticket_hash) VALUES(?,?,?,?,?,?,?)')
          .run(id,data.listing,data.kind,profiles[data.kind],now,expires,sha(ticket))
        log(id,'issued')
        return send(201,{job:id,ticket,expires})
      }
      if(path==='/v1/claim'){
        valid(/^[a-f0-9]{48}$/.test(data?.ticket)&&typeof data.publicKey==='string'&&data.publicKey.length<512)
        publicKey(data.publicKey)
        const challenge=randomBytes(32).toString('hex')
        const job=stmt('UPDATE jobs SET claimed=?,expires=?,challenge=?,public_key=?,ticket_hash=NULL WHERE ticket_hash=? AND expires>? AND claimed IS NULL RETURNING id AS job, listing,kind,seconds,challenge')
          .get(now,now+26*60*60*1000,challenge,data.publicKey,sha(data.ticket),now)
        valid(job,409);log(job.job,'claimed');return send(200,job)
      }
      if(path==='/v1/reports'){
        valid(typeof data?.payload==='string'&&typeof data.signature==='string'&&b64(data.signature).length===64)
        const raw=b64(data.payload),msg=parse(raw.toString())
        valid(isId(msg?.job))
        const j=stmt('SELECT * FROM jobs WHERE id=?').get(msg.job)
        valid(j&&j.claimed&&!j.received&&j.expires>now&&j.challenge===msg.challenge,409)
        valid(verifySignature(publicKey(j.public_key),raw,data.signature),403)
        checkReport(msg.report,j,now)
        const receipt=JSON.stringify({job:j.id,listing:j.listing,kind:j.kind,received:now,digest:sha(raw),status:'unverified'})
        const seal=signRaw(key,receipt)
        valid(stmt('UPDATE jobs SET seconds=?,received=?,payload=?,proof=?,receipt=?,seal=? WHERE id=? AND received IS NULL AND expires>?')
          .run(j.seconds,now,data.payload,data.signature,receipt,seal,j.id,now).changes===1,409)
        log(j.id,'received')
        return send(201,{receipt,seal})
      }
      valid(false,404)
    }catch(e){if(!res.headersSent)send(e.status||400,{error:'Запрос не принят'})}
  })
  server.on('close',()=>db.close())
  return server
}
if(process.argv[1]&&resolve(process.argv[1])===fileURLToPath(import.meta.url)){
  createAdapter({dir:process.env.BB_DATA||'data',secret:process.env.BB_SERVICE_KEY,installer:process.env.BB_SETUP})
    .listen(39141,'127.0.0.1',()=>console.log('ByteBridge · 127.0.0.1:39141'))
}
