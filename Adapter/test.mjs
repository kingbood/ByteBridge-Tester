import test from 'node:test'
import assert from 'node:assert/strict'
import {once} from 'node:events'
import {tmpdir} from 'node:os'
import {mkdtempSync,writeFileSync,readFileSync} from 'node:fs'
import {join} from 'node:path'
import {randomBytes,generateKeyPairSync,sign,verify} from 'node:crypto'
import {createAdapter} from './server.mjs'
import {connect} from './site/proxy.js'
import {DatabaseSync} from 'node:sqlite'

test('One-time jobs, typed reports, receipt and storage integrity',async t=>{
 const dir=mkdtempSync(join(tmpdir(),'tester-')),installer=join(dir,'fixture.bin')
 writeFileSync(installer,'setup test')
 let now=Date.now()
 const secret=randomBytes(32).toString('hex')
 const server=createAdapter({dir,installer,secret,clock:()=>now})
 server.listen(0,'127.0.0.1')
 await once(server,'listening')
 t.after(()=>server.close())
 const url='http://127.0.0.1:'+server.address().port
 const request=async(endpoint,body,code=200,auth=false)=>{
   const r=await fetch(url+'/v1/'+endpoint,{method:body?'POST':'GET',headers:{'Content-Type':'application/json',...(auth?{Authorization:'Bearer '+secret}:{})},body:body?JSON.stringify(body):undefined})
   assert.equal(r.status,code,endpoint)
   return r.json()
 }
 const job=(kind,listing='42')=>request('jobs',{kind,listing},201,true)
 const {privateKey,publicKey}=generateKeyPairSync('ec',{namedCurve:'prime256v1'})
 const pub=publicKey.export({format:'der',type:'spki'}).toString('base64')
 const claim=(ticket,code=200)=>request('claim',{ticket,publicKey:pub},code)
 const submit=(a,report,expected=201,tamper=false)=>{
   const payload=Buffer.from(JSON.stringify({job:a.job,challenge:a.challenge,report}))
   const signature=sign('sha256',payload,{key:privateKey,dsaEncoding:'ieee-p1363'}).toString('base64')
   return request('reports',{payload:Buffer.concat([payload,Buffer.from(tamper?' ':'')]).toString('base64'),signature},expected)
 }
 await request('jobs',{kind:'gpu',listing:'42'},403)
 await request('jobs',{kind:'psu',listing:'42'},400,true)
 const old=await job('gpu')
 const second=await job('ram')
 await claim(old.ticket,409)
 now+=901000
 await claim(second.ticket,409)
 for(const kind of ['gpu','cpu','ram','ssd','hdd','mb']){
   const j=await job(kind)
   const download=await fetch(url+'/v1/download',{method:'POST',body:new URLSearchParams({ticket:j.ticket})})
   assert.equal(download.status,200)
   assert.match(download.headers.get('content-disposition'),new RegExp(j.ticket))
   assert.equal(await download.text(),'setup test')
   const a=await claim(j.ticket)
   assert.equal(a.kind,kind)
   await claim(j.ticket,409)
   const elapsed=['gpu','cpu','ram'].includes(kind)?a.seconds:kind==='mb'?0:2
   const started=new Date(now)
   const report={version:'0.8.0',started,finished:new Date(now+elapsed*1000),elapsed,plan:{kind,seconds:a.seconds,write:false,...(kind==="gpu"?{gpuMode:1}:{})},
      state:'completed',model:'fixture',reason:'test',passes:16,errors:0,missing:[],configuration:'b'.repeat(64),snapshot:'a'.repeat(64),
      facts:{SMART:'Good'},results:{stopC:40,gpuPreflightErrors:0,vramPatterns:12,vramSegments:4,vramHostWords:24576,dxFrames:600,dxPixels:138240000,dxWidth:640,dxHeight:360,dxFps:20,dxActiveSec:30,dxErrors:0,dxMode:1,vramSec:120,stressSec:240,renderSec:600,warmVramSec:120,benchSec:120,vramRounds:24,vramInitialRounds:12,vramWarmRounds:12,vramBufferMiB:64,integerRuns:8,integerErrors:0,vramErrors:0,computeErrors:0,activeSec:99,tempSamples:elapsed,shaErrors:0,cpuFloatErrors:0,cpuIntegerChecks:256,cpuIntegerErrors:0,cpuFloatChecks:256,rampSec:30,stressSec:690,benchSec:180,fillSec:400,verifySec:400,ramPatterns:12,ramVerifiedMiB:1024,ramErrors:0,bufferMiB:64,checkedGflops:100,sha256MiBs:100,smartSamples:2,readErrors:0,readMaxMs:42,slowReads:0,readCoveragePct:.0128,sampleReadMiBs:133,sampleMiB:kind==='ssd'?128:256,pending:0,reallocated:0},
      samples:kind==='mb'?[]:Array.from({length:elapsed+1},(_,i)=>({sec:i,temp:31,phase:i<120?'vram':i<360?'stress':i<960?'render':i<1080?'warmVram':'bench'}))}
   if(elapsed>0)await submit(a,report,400)
   now+=elapsed*1000
   await submit(a,{...report,errors:1},400)
   if(kind==='gpu')await submit(a,{...report,results:{...report.results,gpuPreflightErrors:1}},400)
   await submit(a,{...report,plan:{...report.plan,kind:'other'}},400)
   await submit(a,report,403,true)
   if(kind==='gpu'){
     await submit(a,{...report,samples:report.samples.slice(0,20)},400)
     await submit(a,{...report,samples:[{sec:0,phase:'vram',temp:90},...report.samples]},400)
   }
   await submit(a,report)
   await submit(a,report,409)
   await request('jobs/'+j.job,null,403)
   const out=await request('jobs/'+j.job,null,200,true)
   assert.equal(out.state,'received')
   assert.equal(out.report.plan.kind,kind)
   assert.ok(verify('sha256',Buffer.from(out.receipt),{key:readFileSync(join(dir,'public.pem')),dsaEncoding:'ieee-p1363'},Buffer.from(out.seal,'base64')))
   const db=new DatabaseSync(join(dir,'tester.db'))
   db.prepare("UPDATE jobs SET payload='tampered' WHERE id=?").run(a.job);db.close()
   await request('jobs/'+j.job,null,409,true)
 }
})
test('Website gets category from authenticated draft, no client override',async()=>{
 const api='https://adapter.example/'
 const env={BB_TESTER_API:api,BB_SERVICE_KEY:'server',DB:{prepare:sql=>({bind:(id,seller)=>({first:async()=>id==='draft'&&seller==='owner'&&sql.includes("state='draft'")?{data:JSON.stringify({cat:'ram'})}:null})})}}
 const req=()=>new Request('https://site.example/api/tester',{method:'POST',body:JSON.stringify({listing:'draft',kind:'gpu'}),headers:{Origin:'https://site.example','Content-Type':'application/json'}})
 assert.equal((await connect(req(),env,null)).status,403)
 assert.equal((await connect(req(),env,{userId:'other'})).status,403)
 const original=global.fetch
 try{
   global.fetch=async(url,params)=>{assert.equal(url,api+'v1/jobs');assert.equal(JSON.parse(params.body).kind,'ram');return Response.json({job:'job',ticket:'ticket'})}
   assert.equal((await connect(req(),env,{userId:'owner'})).status,201)
 }finally{global.fetch=original}
})
