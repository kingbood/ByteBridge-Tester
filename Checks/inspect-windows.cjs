// Exercise the actual Windows read-only mode. Never start a stress worker.
const {spawnSync}=require('node:child_process')
const path=require('node:path')
const assert=require('node:assert/strict')
const executable=path.resolve(process.argv[2]||'out/app/ByteBridge.exe')
function run(input){
  const child=spawnSync(executable,['--inspect'],{input,encoding:'utf8',timeout:30000,windowsHide:true})
  if(child.error)throw child.error
  assert.equal(child.status,0)
  return child.stdout.trim().split(/\r?\n/).filter(Boolean).map(s=>JSON.parse(s))
}
const [summary]=run('overview\n')
assert.ok(summary.facts?.['Система · ОС'])
assert.ok(summary.facts['Процессор · Производитель'])
assert.ok(summary.facts['ОЗУ · Видит Windows'])
assert.ok(!Object.keys(summary.facts).some(k=>/серийный|serial|uuid/i.test(k)))
const ticks=run('sensors\nnext\n')
assert.equal(ticks.length,2)
assert.ok(ticks[1].sec>=ticks[0].sec)
for(const tick of ticks){
  assert.ok(tick.rows?.some(r=>r.id==='ram-used'&&r.value>=0&&r.value<=100))
  assert.ok(tick.rows.length<=256)
  assert.ok(tick.rows.every(r=>r.source&&r.label&&r.id&&r.unit&&Number.isFinite(r.value)))
  assert.equal(tick.facts,undefined)
}
assert.equal(run('invalid\n').length,0)
console.log('Windows inventory, sensor polling and shutdown passed.')

const recovery=spawnSync('dotnet',['run','--project',path.resolve(__dirname,'../ResumeChecks'),'-c','Release'],{stdio:'inherit',timeout:120000})
if(recovery.error)throw recovery.error
assert.equal(recovery.status,0,'Windows recovery check')

// Download and verify only. No driver installation or elevation on the runner.
const pawn=spawnSync('dotnet',['run','--project',path.resolve(__dirname,'../PawnChecks'),'-c','Release'],{stdio:'inherit',timeout:150000})
if(pawn.error)throw pawn.error
assert.equal(pawn.status,0,'Windows PawnIO package validation')

// Exercise D3D11 with the CPU rasterizer only, never the tester's GPU worker.
const warp=spawnSync('dotnet',['run','--project',path.resolve(__dirname,'../WarpChecks'),'-c','Release'],{stdio:'inherit',timeout:120000})
if(warp.error)throw warp.error
assert.equal(warp.status,0,'Windows D3D11 software pipeline')

// Exercise the seller's URL on a clean, disposable Windows runner before publication.
if(process.env.GITHUB_ACTIONS==='true'&&process.env.RUNNER_ENVIRONMENT==='github-hosted'){
  const seller=spawnSync('pwsh',['-NoProfile','-File',path.join(__dirname,'seller-launch.ps1'),executable],{stdio:'inherit',timeout:195000})
  if(seller.error)throw seller.error
  assert.equal(seller.status,0,'Windows seller launch and repair')
}
