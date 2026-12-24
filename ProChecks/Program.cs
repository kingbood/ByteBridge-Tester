using ByteBridge;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

try{
if(args is ["--join",var ticket])return ProRunGuard.Join(ticket)?0:1;

int checks=0;
void Require(bool ok,string name){
    if(!ok)throw new Exception(name);
    checks++;
}
void Rejected(Action test,string name){
    try{test();}
    catch(Stop){checks++;return;}
    throw new Exception("Expected rejection: "+name);
}
JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value,Wire.Opt);
var cpuTime=new ProActivity();
var gpuTime=new ProActivity();
cpuTime.Observe(new Sample(0,"idle",37),2);
cpuTime.Anchor(14,0,60);
gpuTime.Anchor(4,10,60);
for(int i=0;i<=60;i++){
    cpuTime.Observe(new Sample(i,"stress",64),14+i+.07);
    gpuTime.Observe(new Sample(i+10,"render",77){GpuTelemetryGap=i==10},14+i+.3);
}
Require(ProActivity.Common([cpuTime.Windows,gpuTime.Windows])==60,"60 s simultaneous after 10 s warmup");
Require(ProActivity.Common([cpuTime.Intervals,gpuTime.Intervals])==58,"telemetry gaps separate from clocks");
var sync=new ProStart(["cpu","dx","gl"],Stopwatch.GetTimestamp());
var cpuClock=sync.Ready("cpu",0,default);
var gpuClock=sync.Ready("dx",10,default);
Require(!cpuClock.IsCompleted&&!gpuClock.IsCompleted,"wait for all prepared workers");
var glClock=await sync.Ready("gl",10,default);
Require(await gpuClock==glClock&&await cpuClock==glClock+10*Stopwatch.Frequency,"same measured start after warmup");
var sync2=new ProStart(["ram","dx"],Stopwatch.GetTimestamp());
var stopped=sync2.Ready("ram",0,default);
sync2.Withdraw("dx");
Require(await stopped>sync2.Epoch,"cancelled peer releases group");
Rejected(()=>sync2.Ready("ram",0,default).GetAwaiter().GetResult(),"duplicate readiness");
var ram=new ProTask("memory",new Plan("ram",60){LocalTask="ram",RamMiB=256},null);
var cpu=new ProTask("processor",new Plan("cpu",60){LocalTask="cpu",CpuProfile="auto"},null);
var dx=new ProTask("dx",new Plan("gpu",60){LocalGpu="dx",GpuMode=1,RenderWidth=1920},new string('a',64));
var vram=new ProTask("vram",new Plan("gpu",60){LocalGpu="vram",VramMiB=512,GpuMode=1},dx.GraphicsKey);
var other=dx with{Id="other",GraphicsKey=new string('b',64)};
var card=new ProAdapter(dx.GraphicsKey,"same name",4096,true,true,true,null,null,"vendor","id",1,"a",false,null,4096,true,true,true,true,null);
var hybrid=card with{Key=other.GraphicsKey,Integrated=true,SharedMiB=1500,DedicatedMiB=0,Luid="b"};
var memory=new SystemMemory(16384,12000,12000);
ProGroup Group(params ProTask[] tasks)=>new(tasks,1,0);
ProSuite Suite(params ProTask[] tasks)=>new("scenario","Session",1,false,[Group(tasks)]);
ProSuite Parse(ProSuite suite)=>ProRunner.Parse(Json(suite),true);
var suite=Suite(cpu,ram,dx,vram,other) with{Cycles=2};
var parsed=Parse(suite);
Require(parsed.Duration==120,"parallel time is maximum");
Require(ProRunner.RequiredFeatures(parsed).ToHashSet().SetEquals(["multiTest","multiGpu","scenario","loops"]),"nested access");
Require(ProRunner.RequiredFeatures(Parse(Suite(dx,other) with{Mode="multiGpu"})).SequenceEqual(["multiGpu"]),"independent multi GPU grant");
Require(ProRunner.RequiredFeatures(Parse(Suite(cpu) with{Mode="queue"})).Single()=="queue","queue permission");
Require(Parse(Suite(cpu) with{Cycles=1440}).Duration==86400,"24h inclusive");
Require(Parse(Suite(cpu) with{Groups=[new([cpu],1,300,true)]}).Duration==360,"timed cooling after final task");
Require(Parse(Suite(cpu) with{Groups=[new([cpu],1,300)]}).Duration==60,"ordinary pauses between tasks only");
Rejected(()=>Parse(Suite(cpu) with{Groups=[new([cpu],1,0,true)]}),"no zero cooldown");
Rejected(()=>Parse(Suite(cpu) with{Groups=[new([cpu],1,86400,true)]}),"cooldown counts towards the limit");
Rejected(()=>Parse(Suite(cpu) with{Cycles=1440,Groups=[new([cpu],1,1)]}),"pauses count");
Rejected(()=>Parse(Suite(cpu,cpu with{Id="again"})),"two CPUs");
Rejected(()=>Parse(Suite(dx,dx with{Id="again"})),"duplicate engine");
Rejected(()=>Parse(Suite(ram,ram with{Id="duplicate"})),"two RAM allocations");
Rejected(()=>Parse(Suite(cpu,ram with{Id=cpu.Id})),"duplicate identifier");
Rejected(()=>Parse(Suite(cpu with{Plan=new("cpu",900)})),"standard signed profile");
Rejected(()=>Parse(Suite(cpu with{Plan=new("ssd",60,true){LocalTask="file"}})),"writes");
Rejected(()=>Parse(Suite(dx,vram) with{Mode="multiGpu"}),"one GPU masked as two");
Rejected(()=>ProRunner.Parse(Json(suite)),"missing user consent");
Rejected(()=>ProRunner.Parse(Json(new{suite.Mode,suite.Name,suite.Cycles,suite.StopOnError,suite.Groups,consent=true,share=true})),"export to marketplace");
Rejected(()=>ProRunner.Parse(Json(new{suite.Mode,suite.Name,suite.Cycles,suite.StopOnError,suite.Groups,path="bad"}),true),"unknown import property");
var command=Json(new{action="proStart",suite.Mode,suite.Name,suite.Cycles,suite.StopOnError,suite.Groups,consent=true,share=false});
Require(ProRunner.Parse(command).Groups[0].Tasks.Length==5,"approved local start");
var bound=ProRunner.Bind(parsed,[card,hybrid]);
Require(bound.Groups[0].Tasks[4].GraphicsKey==hybrid.Key,"same-name stable pin");
Rejected(()=>ProRunner.Bind(parsed,[card]),"disconnected GPU");
Rejected(()=>ProRunner.Bind(Suite(dx with{GraphicsKey=null}),[card,hybrid]),"ambiguous GPU");
Rejected(()=>ProRunner.Bind(Suite(dx),[card with{Dx11=false}]),"unsupported API");
Require(ProRunner.Bind(Suite(dx),[card with{OpenCl=false}]).Groups.Length==1,"DXGI without OpenCL");
Rejected(()=>ProRunner.Bind(Suite(vram),[card with{OpenCl=false}]),"VRAM requires OpenCL");
var b=ProRunner.Budget(bound.Groups[0],[card,hybrid],memory);
Require(b.VideoMiB.Count==2&&b.VideoMiB[card.Key!]==576&&b.VideoMiB[hybrid.Key!]==64,"independent video pools");
Require(b.PlannedRamMiB==320&&b.PlannedCommitMiB==896,"UMA counted exactly once");
Rejected(()=>ProRunner.Budget(bound.Groups[0],[card,hybrid],memory with{AvailableMiB=640}),"RAM shortage");
Rejected(()=>ProRunner.Budget(bound.Groups[0],[card,hybrid],memory with{CommitMiB=1100}),"commit shortage");
Rejected(()=>ProRunner.Budget(bound.Groups[0],[card with{DedicatedMiB=512},hybrid],memory),"same GPU pressure");
Rejected(()=>ProRunner.Budget(bound.Groups[0],[card with{FreeMiB=530},hybrid],memory),"free VRAM is distinct from installed capacity");
var pct=vram with{Plan=vram.Plan with{VramMiB=0,VramPercent=50}};
var pctBudget=ProRunner.Budget(Group(dx,pct),[card with{FreeMiB=1024}],memory);
Require(pctBudget.VideoMiB[card.Key!]==544,"deduct render surface once before percentage estimate");
var integrated=ProRunner.Budget(Group(other,pct with{GraphicsKey=other.GraphicsKey}),[hybrid],memory);
Require(integrated.PlannedRamMiB==integrated.PlannedCommitMiB&&integrated.PlannedRamMiB==192,"shared memory uses approved UMA allowance");
var activity=new ProActivity();
foreach(var (sec,phase) in new[]{(0,"idle"),(1,"render"),(2,"render"),(3,"gpuRest"),(6,"render"),(7,"render"),(15,"render")})
    activity.Observe(new Sample(sec,phase),5+sec);
Require(activity.Total==2&&activity.Intervals.Length==2,"no rest or telemetry gap");
Require(ProActivity.Common([activity.Intervals,[new(6.5,11.5)]])==1,"interval intersection");
var lagged=new ProActivity();
foreach(var (sec,at) in new[]{(0d,7d),(1d,7.5),(2d,8.5),(3d,10d)})
    lagged.Observe(new Sample(sec,"render"),at);
Require(lagged.Total==3&&lagged.Intervals is [{Start:6.5,End:9.5}],"IPC jitter does not clip every interval");
lagged.Observe(new Sample(4,"render"){GpuTelemetryGap=true},10.5);
lagged.Observe(new Sample(5,"render"),11.5);
Require(lagged.Total==3,"gaps do not count as verified activity");

var root=Directory.CreateTempSubdirectory("bb-pro-test-").FullName;
var copies=Directory.CreateTempSubdirectory("bb-pro-copy-").FullName;
try{
    var simple=Suite(cpu,ram) with{Cycles=2,Groups=[new([cpu,ram],2,0)]};
    var runtime=new TestRuntime();
    var ui=new ConcurrentQueue<JsonElement>();
    var done=await new ProRunner(root,v=>ui.Enqueue(Json(v)),runtime).Run(simple,default);
    var rows=done.GetProperty("results");
    Require(done.GetProperty("state").GetString()=="completed"&&rows.GetArrayLength()==8,"all iterations");
    Require(runtime.Peak==2&&runtime.Current==0,"parallel processes released");
    Require(runtime.Entries==1&&runtime.Exits==1,"one guard per suite");
    Require(ui.Any(x=>x.GetProperty("type").GetString()=="proStarted")&&ui.Any(x=>x.GetProperty("type").GetString()=="proSample"),"UI stream");
    Require(!rows[0].GetProperty("report").TryGetProperty("samples",out _),"compact in-memory result");
    var file=Directory.GetFiles(root,"pro-*.json").Single();
    var saved=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file));
    Require(saved.GetProperty("results")[0].GetProperty("report").GetProperty("samples").GetArrayLength()==2,"full disk result");
    Require(!Directory.EnumerateFiles(root,"*.part").Any(),"fragments removed after successful merge");
    var portable=Path.Combine(copies,"report.json");
    ProHistory.Export(file,portable);
    Require(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(portable)),"finished export copies original bytes");
    Rejected(()=>ProHistory.Export(file,file),"cannot overwrite source");

    var partial=new TestRuntime{Block="processor"};
    var runner=new ProRunner(root,_=>{},partial);
    var run=runner.Run(Suite(cpu,ram),default);
    await partial.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
    await Task.Delay(5300);
    var recovery=Directory.GetFiles(root,"pro-*.json").Single(f=>f!=file);
    var checkpoint=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(recovery));
    Require(checkpoint.GetProperty("state").GetString()=="incomplete"&&checkpoint.GetProperty("results").GetArrayLength()==2,"crash-readable checkpoint");
    Rejected(()=>ProHistory.Export(recovery,file),"cannot overwrite other history");
    ProHistory.Export(recovery,portable);
    var exported=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(portable));
    var kept=exported.GetProperty("results")[1];
    Require(kept.GetProperty("report").GetProperty("samples").GetArrayLength()==2&&!kept.TryGetProperty("trace",out _),"crash export reassembles finished traces");
    Require(Directory.EnumerateFiles(root,"*.part").Any(),"manual recovery leaves trace intact");
    Require(!runner.Stop("bad")&&runner.Stop("processor"),"individual cancellation");
    var interrupted=await run.WaitAsync(TimeSpan.FromSeconds(10));
    Require(interrupted.GetProperty("results")[1].GetProperty("state").GetString()=="completed","sibling completed");
    Require(interrupted.GetProperty("results")[0].GetProperty("state").GetString()=="cancelled","target cancelled");
    Require(partial.Current==0&&partial.Exits==1,"individual cleanup");
    Require(interrupted.GetProperty("limitations").EnumerateArray().Any(v=>v.GetString()!.Contains("пересечение")),"warn on absent confirmed overlap");

    var id=Guid.NewGuid().ToString("N");
    var history=new ProHistory(root,id);
    var source=Path.Combine(root,"pro-"+id+".json");
    var detail=Json(new{state="completed",samples=new[]{1,2}});
    var first=history.SaveReport(0,detail);
    string Part(int i)=>"pro-"+id+"-"+i+".part";
    var compact=first.Summary;
    File.WriteAllText(Path.Combine(root,Part(1)),"{broken");
    var forged=Json(new{format="ByteBridge.pro.v1",sessionId=id,state="incomplete",results=new object[]{
        new{trace=first.Trace,report=compact,pad=new string('x',150000)},
        new{trace=Part(1),report=compact},
        new{trace=Part(2),report=compact},
        new{trace=Path.Combine(root,first.Trace),report=compact},
        new{trace=first.Trace,report=compact},
        new{state="incomplete"},
        new{trace=(string?)null,report=(object?)null}
    },overlaps=new[]{new{group=1,seconds=0}}});
    history.Save(forged,false);
    var original=File.ReadAllBytes(source);
    ProHistory.Export(source,portable);
    var recovered=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(portable));
    var restored=recovered.GetProperty("results");
    Require(restored[0].GetProperty("report").GetProperty("samples").GetArrayLength()==2,"reassembly crosses buffer boundaries");
    Require(restored.EnumerateArray().All(r=>!r.TryGetProperty("trace",out _)),"no local paths in recovered report");
    Require(restored.EnumerateArray().Skip(1).Take(4).All(r=>JsonElement.DeepEquals(r.GetProperty("report"),compact)),"corrupt, missing or untrusted parts retain compact data");
    Require(restored[6].GetProperty("report").ValueKind==JsonValueKind.Null&&!restored[5].TryGetProperty("report",out _),"missing and null fields accepted");
    Require(original.SequenceEqual(File.ReadAllBytes(source))&&File.Exists(Path.Combine(root,Part(0))),"recovery never mutates history");
    Require(recovered.GetProperty("overlaps").GetArrayLength()==1,"preserve metadata after results");
    history.Save(forged,true);
    Require(JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(source)).GetProperty("results").GetArrayLength()==7,"assembly handles absent or null trace fields");

    using var cancellation=new CancellationTokenSource();
    var held=new TestRuntime{Block="all"};
    var hold=new ProRunner(root,_=>{},held).Run(simple,cancellation.Token);
    await held.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
    cancellation.Cancel();
    var halted=await hold.WaitAsync(TimeSpan.FromSeconds(10));
    Require(halted.GetProperty("state").GetString()=="cancelled"&&held.Current==0&&held.Exits==1,"stop all");
    var policy=Suite(cpu) with{Cycles=3};
    var fault=new TestRuntime{Fault=true};
    var faults=await new ProRunner(root,_=>{},fault).Run(policy,default);
    Require(faults.GetProperty("state").GetString()=="fault"&&fault.Total==3,"continue on findings");
    var strict=new TestRuntime{Fault=true};
    await new ProRunner(root,_=>{},strict).Run(policy with{StopOnError=true},default);
    Require(strict.Total==1,"stop on error");
    var danger=new TestRuntime{Protect=true};
    await new ProRunner(root,_=>{},danger).Run(policy,default);
    Require(danger.Total==1&&danger.Current==0,"mandatory safety stop");
    var crash=new TestRuntime{Crash=true};
    var result=await new ProRunner(root,_=>{},crash).Run(policy,default);
    Require(crash.Total==1&&result.GetProperty("state").GetString()=="incomplete","do not retry technical failure");
    Require(result.GetProperty("results")[0].GetProperty("report").GetProperty("state").GetString()=="incomplete","recover last sample");
    if(OperatingSystem.IsWindows()){
        Require(!ProRunGuard.Join("invalid"),"malformed ticket denied");
        var key=ProRunGuard.Ticket();
        using var pipe=ProRunGuard.Channel(key);
        var psi=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
        if(Path.GetFileNameWithoutExtension(Environment.ProcessPath)=="dotnet")psi.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        psi.ArgumentList.Add("--join");psi.ArgumentList.Add(key);
        using var child=Process.Start(psi)!;
        await ProRunGuard.Admit(pipe,child,default);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Require(child.ExitCode==0,"private child handshake");
    }
}finally{Directory.Delete(root,true);Directory.Delete(copies,true);}
Console.WriteLine($"PASS {checks} Pro checks, simulated packets only, no hardware diagnostics");
return 0;
}catch(Exception error){
    Console.Error.WriteLine(error);
    return 1;
}

namespace ByteBridge {
    internal static class Slots {public const string Current="tests";}
    // No hardware backend is linked into this executable.
    internal sealed class ProProcess:TestRuntime {}
    internal class TestRuntime:IProRuntime {
        public int Current,Peak,Entries,Exits,Total;
        public bool Protect,Fault,Crash;
        public string? Block;
        public TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        sealed class Lease(TestRuntime runtime):IDisposable{public void Dispose()=>runtime.Exits++;}
        public Task<IDisposable> Enter(CancellationToken cancel){
            Entries++;return Task.FromResult<IDisposable>(new Lease(this));
        }
        public SystemMemory Memory()=>new(16384,11200,10240);
        public Task<ProAdapter[]> Inventory(CancellationToken token)=>throw new InvalidOperationException();
        public async Task<JsonElement> Run(ProTask task,Action<JsonElement> observe,CancellationToken cancel,ProStart? start){
            int concurrent=Interlocked.Increment(ref Current);
            Interlocked.Increment(ref Total);
            lock(this)Peak=Math.Max(Peak,concurrent);
            if(concurrent>=2||Block==task.Id)Ready.TrySetResult();
            try{
                JsonElement Packet(object value)=>JsonSerializer.SerializeToElement(value,Wire.Opt);
                observe(Packet(new{type="identified",model="test",vendor="test",facts=new{}}));
                var counters=new{counter=1};
                var sample=new Sample(0,"stress",40);
                observe(Packet(new{type="sample",sample,counters,passes=1}));
                if(Block is "all"||Block==task.Id)await Task.Delay(Timeout.Infinite,cancel);
                if(Crash)throw new IOException();
                await Task.Delay(50,cancel);
                var last=sample with{Sec=.05};
                observe(Packet(new{type="sample",sample=last,counters,passes=2}));
                var end=Packet(new{type="done",protection=Protect,report=new{
                    plan=task.Plan,samples=new[]{sample,last},state=Protect?"incomplete":Fault?"fault":"diagnostic",
                    reason="test",severity=Fault?"critical":"ok",elapsed=.05,results=counters,errors=Fault?1:0}});
                observe(end);
                return end;
            }finally{Interlocked.Decrement(ref Current);}
        }
    }
}
