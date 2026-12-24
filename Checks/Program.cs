using ByteBridge;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
static byte[] Decode(byte[] plain) {
    using var gzip=new System.IO.Compression.GZipStream(new MemoryStream(plain),System.IO.Compression.CompressionMode.Decompress);
    using var decoded=new MemoryStream();
    gzip.CopyTo(decoded);
    return decoded.ToArray();
}
try{
if(args is ["--verify-stable",var envelopePath,var expectedVersion]){
    var manifest=Updates.Verify(File.ReadAllBytes(envelopePath),"http://127.0.0.1:39141/","stable");
    if(manifest.Version!=expectedVersion)throw new InvalidDataException("Unexpected signed release "+manifest.Version);
    Console.WriteLine($"Verified signed stable {manifest.Version} ({manifest.Files.Length} files)");
    return;
}
if(args is ["--ram"]){CpuRamTests.Run();RamBudgetTests.Run();RamEccTests.Run();ProgressTests.Run();return;}
if(args is ["--cpu"]){CpuRamTests.Run();CpuKernelTests.Run();VectorTests.Run();CpuTopologyTests.Run();FocusedTests.Run();ProgressTests.Run();return;}
Beta120Tests.Run();
Beta126Tests.Run();
Beta127Tests.Run();
Beta127Tests.Interlocks();
DualTests.Run();
DualLoadTests.Run();
if(args is ["--check-evidence",var evidence])DualLoadTests.Replay(evidence);
if(args is ["--dual-replay",var recordedDual])Beta127Tests.ReplayDual(recordedDual);
InventoryTests.Run();
ProgressTests.Run();
GraphicsInfoTests.Run();
GpuThermalTests.Run();
ContinuousTests.Run();
ContinuousSimulationTests.Run();
GpuLoadTests.Run();
GpuTimingTests.Run();
Boundary32.Run();
SaturationTests.Run();
FlowTests.Run();
GraphicsBenchmarkTests.Run();
BoardReportTests.Run();
ScenarioTests.Run().GetAwaiter().GetResult();
VramTests.Run();
VramCapacityTests.Run();
Dx12Tests.Run();
VulkanTests.Run();
FirmwareTests.Run();
AdvancedGpuTests.Run();
BootRamImportTests.Run();
FocusedTests.Run();
CpuRamTests.Run();
VectorTests.Run();
CpuTopologyTests.Run();
CpuKernelTests.Run();
LevelTests.Run();
BoardObservationTests.Run();
StorageTests.Run();
SmartTests.Run();
BoardProbeTests.Run();
BoardPortsTests.Run();
NotebookProbeTests.Run();
NotebookChecksTests.Run();
StorageEvidenceTests.Run();
PassportTests.Run();
TabTests.Run().GetAwaiter().GetResult();
int count=0;
void Check(bool v,string label) { if(!v) throw new Exception(label); count++; }
{
    var idle=new Sample(0,"idle",45,56,52,Load:0);
    foreach(var (reading,available) in new[]{(idle,3),(idle with{Load=null},3),(idle with{MemoryC=null},2),
        (idle with{Hotspot=null},2),(idle with{Temp=null},0),(idle with{Temp=73},0),(idle with{Temp=69},2)}){
        var blocks=RenderControl.ModeBlocks([idle,reading,idle],80);
        Check(blocks.Select(x=>x==null).SequenceEqual(Enumerable.Range(1,3).Select(i=>i<=available)),"notebook mode availability");
    }
    var a=new Card(1,"GPU",0x10de,4096,1,"driver",12);
    var b=a with{Bus=2,Luid=13};
    Check(GpuSelection.Pinned([b,a with{Id=5}],GpuSelection.Key(a)).Bus==1,"same GPU after reorder");
    foreach(var cards in new[]{new[]{b},new[]{a,a}})try{GpuSelection.Pinned(cards,GpuSelection.Key(a));throw new Exception("ambiguous GPU");}catch(Stop){}
}
Check(Laptop.IsNotebook(2,[10],false)&&Laptop.IsNotebook(0,[137],false)&&Laptop.IsNotebook(2,[],false),"notebook without battery");
Check(!Laptop.IsNotebook(1,[3],true)&&!Laptop.IsNotebook(0,[30],true)&&!Laptop.IsNotebook(0,[],false),"desktop UPS, tablet and unknown");
foreach(int l in new[]{1,2})foreach(string disk in new[]{"ssd","hdd","both"}){
    for(int mode=1;mode<=3;mode++){
        var selected=Laptop.Plans(l,disk,mode);
        Check(selected.All(p=>p.Valid()&&p.GpuMode==(p.Kind=="gpu"?mode:0)),"laptop DirectX modes");
    }
    foreach(int invalid in new[]{-1,0,4})try{Laptop.Plans(l,disk,invalid);throw new Exception("bad laptop GPU mode");}catch(Stop){}
    var suite=Laptop.Plans(l,disk);
    Check(suite.All(p=>p.Valid()&&p.Level==l)&&suite[0].Kind=="mb"&&suite[^1].Kind=="gpu"&&suite[^1].GpuMode==1,"safe laptop sequence");
}
{
    var expected=Laptop.Plans(1,"ssd")[0];
    var board=new Report(expected){Model="Board",Elapsed=300,UnitHash="do-not-include"};
    board.Field("Серийный номер платы","do-not-include");
    board.Finish("completed","");
    var raw=JsonSerializer.SerializeToElement(board,Wire.Opt);
    Check(Laptop.Passed(expected,raw),"completed board");
    var plans=Laptop.Plans(1,"ssd");
    var cycle=new LaptopProgress(plans,"gpu",null,"machine",1000);
    Check(cycle.Accept(expected,raw)&&cycle.Next==1&&cycle.CoolingMs==0,"keep board before SSD");
    Check(!cycle.Accept(expected,raw)&&!cycle.Accept(plans[1],raw)&&cycle.Next==1,"cannot skip SSD");
    Check(!cycle.Matches(plans,"other","machine",1100)&&!cycle.Matches(plans,"gpu","changed",1100)&&
        !cycle.Matches(plans,"gpu","machine",86401001)&&!cycle.Matches(Laptop.Plans(1,"both"),"gpu","machine",1100),"reject mismatches");
    var retry=Laptop.Plans(1,"ssd",2);
    Check(cycle.Matches(retry,"gpu","machine",1200),"can change pending GPU mode");
    cycle.SelectMode(2);
    foreach(var step in retry.Skip(1)){
        var attempt=new Report(step){Model="Fixture",Elapsed=step.Seconds};
        attempt.Finish("incomplete","cancelled");
        int next=cycle.Next;
        Check(!cycle.Accept(step,JsonSerializer.SerializeToElement(attempt,Wire.Opt))&&cycle.Next==next,"incomplete never advances");
        var done=new Report(step){Model="Fixture",Elapsed=step.Seconds};
        if(done.Plan.Kind=="gpu") {
            var window=RenderControl.Schedule(done.Plan.Seconds);
            for(int tick=0;tick<window.Render;tick++)
                done.Samples.Add(new Sample(window.Vram+window.Compute+tick,"render",55,Load:92));
        }
        done.Finish("completed","");
        Check(cycle.Accept(step,JsonSerializer.SerializeToElement(done,Wire.Opt)),"retry from failed stage");
    }
    Check(cycle.Complete&&cycle.Next==5&&!cycle.Accept(expected,raw),"all stages exactly once");
    var diagnostic=new LaptopProgress(plans,"gpu",null,"machine",1000);
    foreach(var p in plans.Take(2)){
        var normal=new Report(p){Model="fixture",Elapsed=p.Seconds};
        normal.Finish("completed","");
        Check(diagnostic.Accept(p,JsonSerializer.SerializeToElement(normal,Wire.Opt)),"clean stage");
    }
    var cpuError=new Report(plans[2]){Model="cpu",Elapsed=plans[2].Seconds};
    cpuError.AssertCorrect(3);
    cpuError.Finish("completed","");
    var recorded=JsonSerializer.SerializeToElement(cpuError,Wire.Opt);
    Check(!diagnostic.Accept(plans[2],recorded)&&diagnostic.KeepFindings(plans[2],recorded)&&
        diagnostic.DiagnosticOnly&&diagnostic.Current==plans[3],"continue to RAM without accepting CPU fault for sale");
    var stoppedRam=new Report(plans[3]){Model="ram",Elapsed=plans[3].Seconds};
    stoppedRam.AssertCorrect(1);stoppedRam.Finish("incomplete","temperature",true);
    Check(!diagnostic.KeepFindings(plans[3],JsonSerializer.SerializeToElement(stoppedRam,Wire.Opt)),"protection still stops");
    Check(!Wire.Json(PagesJob.LaptopStage(raw)).Contains("do-not-include"),"private laptop fields");
    foreach(var flag in new[]{"thermalFlags","sensorLosses","wheaEvents","displayResets","pending","mediaErrors"}){
        board.Results[flag]=1;
        Check(!Laptop.Passed(expected,JsonSerializer.SerializeToElement(board,Wire.Opt)),"halt after "+flag);
        board.Results.Clear();
    }
    try{Laptop.Plans(3,"both");throw new Exception("unsafe laptop plan");}catch(Stop){}
}
{
 var uuid=Guid.NewGuid().ToString();
 var nbHash=NotebookIdentity.Fingerprint("a",uuid,"","Default String");
 Check(nbHash.Length==64&&nbHash==NotebookIdentity.Fingerprint("a",uuid.ToUpperInvariant(),"",""),"stable notebook hash");
 Check(nbHash!=NotebookIdentity.Fingerprint("b",uuid,"","")&&nbHash!=NotebookIdentity.Fingerprint("a",Guid.NewGuid().ToString(),"",""),"instance and listing separation");
 try{NotebookIdentity.Fingerprint("a",Guid.Empty.ToString(),"To be filled by O.E.M.","Default String");throw new Exception("placeholder accepted");}catch(Stop){}
 var key=RandomNumberGenerator.GetBytes(32);
 var file=PagesJob.LaptopJob("a",Convert.ToHexString(key)).NotebookPacket(JsonSerializer.SerializeToElement(new{test=42}));
 var auth=HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("bb-nb-export/a"));
 Check(Convert.ToHexStringLower(HMACSHA256.HashData(auth,file.GetProperty("payload").GetBytesFromBase64()))==file.GetProperty("mac").GetString(),"notebook export authentication");
}
Check(Launch.Parse(["bytebridge://laptop/"+new string('a',32)+"/"+new string('b',64)]).Notebook?.Kind=="laptop","laptop job");
var nh=PagesJob.ForNotebookHistory();
Check(nh.History&&!nh.Buyer&&nh.HistoryUrl.StartsWith(PagesJob.Site+"#bb-history/laptop/"+nh.Id+"/")&&nh.Id!=PagesJob.ForNotebookHistory().Id,"private notebook archive");
var notebookUri="bytebridge://laptop/"+new string('a',32)+"/"+new string('b',64);
Check(Launch.Parse([notebookUri]).Notebook is {Buyer:false},"seller must not auto-compare");
Check(Launch.Parse([notebookUri+"/check"]).Notebook is {Buyer:true,Kind:"laptop"},"buyer identity only");
Reject(()=>Launch.Parse([notebookUri+"/check/other"]));
Reject(()=>Launch.Parse([notebookUri+"/check?url=https://example.com"]));
{
    var integrated=new Card(1,"Intel(R) HD Graphics 4000",0x8086,0,null,"");
    var mobile=new Card(2,"GeForce GT 720M",0x10de,0,1,"");
    Check(GpuSelection.Preferred([integrated,mobile])==mobile,"HD 4000 + GT 720M");
    Check(GpuSelection.Preferred([mobile,integrated with {Shared=true}])==mobile,"shared memory");
    Check(GpuSelection.Preferred([integrated])==integrated,"single integrated");
    Check(GpuSelection.Preferred([mobile,mobile with {Bus=2}])==null,"multiple discrete");
    Check(GpuSelection.Preferred([mobile,integrated with {Name="Intel Arc A750"}])==null,"Arc discrete");
}

void Reject(Action f) {
    try { f(); } catch(Exception e) when(e is Stop or ArgumentException) {count++;return;}
    throw new Exception("A guard failed");
}
foreach(var (ram,commit,video,expected) in new (long,long,double?,int)[]{
 (512,512,null,32),(600,900,1024,96),(800,4096,1024,208),(4096,600,1024,96),
 (16384,16384,8192,4096),(65536,65536,32000,8192),(4096,8192,256,128),(4096,8192,null,256)})
    Check(GpuMemoryBudget.BufferMiB(ram,commit,video)==expected,"adaptive VRAM / host budget");
foreach(var (ram,commit) in new (long,long)[]{(511,4096),(4096,511),(0,4096),(4096,0)})
    Reject(()=>GpuMemoryBudget.BufferMiB(ram,commit,1024));
foreach(double video in new[]{double.NaN,double.PositiveInfinity,-1,0,64})
    Reject(()=>GpuMemoryBudget.BufferMiB(800,800,video));
Check(GpuMemoryBudget.Budget(512,4000,1600,false,true)==(64,1),"dedicated low RAM");
Check(GpuMemoryBudget.Budget(1000,512,1600,false,true)==(64,2),"commit reserve");
Check(GpuMemoryBudget.Budget(800,2000,96,false,true)==(32,3),"video limit");
Check(GpuMemoryBudget.Budget(512,4000,1600,true,true).Size==32,"keep UMA conservative");
Check(GpuMemoryBudget.AfterDeviceMiB(416,4096,1600,false)==32,"post-device reserve");
Reject(()=>GpuMemoryBudget.AfterDeviceMiB(415,4096,1600,false));
GpuMemoryBudget.Check(256,256);
Reject(()=>GpuMemoryBudget.Check(255,8192));
Reject(()=>GpuMemoryBudget.Check(8192,255));
string id=new string('b',32),secret=new string('c',64);
Reject(()=>Launch.Parse(["bytebridge://pages/psu/"+id+"/"+secret]));
Reject(()=>Launch.Parse(["ByteBridge-pages-gpu-"+id+"-"+secret[..42]+".exe"]));
Reject(()=>Launch.Parse(["bytebridge://pages/ram/"+id+"/"+secret+"?url=http://localhost"]));
Reject(()=>Launch.Parse(["bytebridge://pages/gpu/"+id+"/"+secret+"/other"]));
foreach(var kind in Plan.Options.Keys) {
    var job=Launch.Parse([$"ByteBridge-pages-{kind}-{id}-{secret} (3).exe"]).Pages!;
    Check(job.Id==id&&job.Kind==kind&&job.Seconds==Plan.Options[kind][0],"Pages profile");
    var link=Launch.Parse([$"bytebridge://pages/{kind}/{id}/{secret}"]).Pages!;
    Check(job.Id==link.Id&&job.Kind==link.Kind,"same task after installation");
    var example=new Report(new Plan(kind,link.Seconds)){Model="Пример",UnitHash="private-serial",Elapsed=link.Seconds};
    if(kind=="gpu"){
        example.Results["dxMode"]=2;
        example.Results["dxLoad"]=76.36;
    }
    example.Field("VRAM, МиБ",8192);example.Field("SN","private");
    example.Samples.Add(new(12,"load",57,71,55,1910,8400,137,1235,65,null));
    example.Samples.Add(new(21,"load",69,70,53,1890,8390,183,1200,89,null));
    for(int i=0;i<60;i++)example.Miss(new string('ш',100)+i);
    example.Finish("incomplete",new string('я',200));
    var packet=JsonSerializer.SerializeToElement(example,Wire.Opt);
    var archiveJob=PagesJob.ForHistory(kind);
    Check(archiveJob.HistoryUrl.StartsWith(PagesJob.Site+"#bb-history/"+kind+"/")&&archiveJob.ReturnLink(packet).StartsWith(PagesJob.Site+"#bb-result/"+archiveJob.Id+"."),"standalone history handoff");
    string url=link.ReturnLink(packet);
    Check(url.Length<1900&&url.StartsWith(PagesJob.Site+"#bb-result/"+id+".")&&!url.Contains(secret),"bounded fragment");
    Check(url!=link.ReturnLink(packet),"random IV");
    string token=url.Split('.').Last().Replace('-','+').Replace('_','/');
    var bytes=Convert.FromBase64String(token.PadRight((token.Length+3)/4*4,'='));
    var plain=new byte[bytes.Length-28];
    using var aes=new AesGcm(Convert.FromHexString(secret),16);
    aes.Decrypt(bytes.AsSpan(0,12),bytes.AsSpan(12,plain.Length),bytes.AsSpan(12+plain.Length),plain,Encoding.ASCII.GetBytes("bb1/"+id+"/"+kind));
    plain=Decode(plain);
    using var parsed=JsonDocument.Parse(plain);
    Check(parsed.RootElement.GetProperty("peaks").GetProperty("temp").GetDouble()==69&&!Encoding.UTF8.GetString(plain).Contains("private"),"peaks / privacy");
    if(kind=="gpu"){
        var values=parsed.RootElement.GetProperty("values");
        Check(values.GetProperty("dxMode").GetInt32()==2&&values.GetProperty("dxLoad").GetDouble()==76.36,"GPU mode and measured average in encrypted passport");
    }
    if(kind is "ssd" or "hdd"){
        // A map and optional vendor counters can exceed the old URL budget.
        // The local receiver must retain the facts and missing-field list.
        var sale=new Report(new Plan(kind,kind=="ssd"?300:900){Level=1}){Model="Test drive"};
        sale.Field("SMART","Good");sale.Field("Ёмкость, байт",120034123776L);
        sale.Results["diskReadVersion"]=2;
        sale.Results["readWorstOffset"]=1048576;
        for(int i=0;i<16;i++){
            sale.Results[$"area{i}Ops"]=1500+i;
            sale.Results[$"area{i}MaxMs"]=24.46+i;
        }
        var rng=new Random(31);
        for(int i=0;i<92;i++)sale.Results["vendor"+rng.Next()]=rng.Next();
        for(int i=0;i<16;i++)sale.Miss("Недоступен параметр "+rng.Next());
        sale.Finish("completed","");
        string full=link.ReturnLink(JsonSerializer.SerializeToElement(sale,Wire.Opt));
        Check(full.Length>=1900&&link.BrowserDestination(full)==link.ListingUrl,"storage returns via browser listener");
        string mapped=full.Split('.').Last().Replace('-','+').Replace('_','/');
        Check(mapped.Length<=8040,"bounded map");
        var cipher=Convert.FromBase64String(mapped.PadRight((mapped.Length+3)/4*4,'='));
        var decoded=new byte[cipher.Length-28];
        aes.Decrypt(cipher.AsSpan(0,12),cipher.AsSpan(12,decoded.Length),cipher.AsSpan(12+decoded.Length),decoded,Encoding.ASCII.GetBytes("bb1/"+id+"/"+kind));
        using var unpacked=JsonDocument.Parse(Decode(decoded));
        var diskSummary=unpacked.RootElement;
        Check(!diskSummary.GetProperty("truncated").GetBoolean()&&diskSummary.GetProperty("absent").GetArrayLength()==16&&
            diskSummary.GetProperty("facts").GetProperty("SMART").GetString()=="Good"&&
            diskSummary.GetProperty("values").GetProperty("area15Ops").GetInt32()==1515&&
            !diskSummary.GetProperty("values").TryGetProperty("readWorstOffset",out _),"storage map retained, offsets private");
    }
    foreach(int seconds in Plan.Options[kind]) Check(new Plan(kind,seconds).Valid(),kind);
    Check(Launch.Parse([$"ByteBridge-{kind}.exe"]).Local==kind,"setup");
    Check(Launch.Parse([$"bytebridge://local/{kind}"]).Local==kind,"link");
}
Reject(()=>Launch.Parse(["bytebridge://local/gpu?seconds=9999"]));
Reject(()=>Launch.Parse(["bytebridge://test/invalid"]));
Reject(()=>Launch.Parse(["ByteBridge-cpu.exe","--worker"]));
Check(Launch.Parse(["ByteBridge-"+new string('a',48)+" (2).exe"]).Ticket?.Length==48,"ticket");
Check(!new Plan("gpu",601).Valid()&&!new Plan("ssd",-1).Valid()&&!new Plan("hdd",120,true).Valid(),"plan");
Check(Guard.Limit("gpu",82)==82&&Guard.Limit("cpu",105)==100&&Guard.Limit("ram",95)==95,"device caps");
Guard.Check(new(0,"stress",99.9),Guard.Limit("cpu"));
Reject(()=>Guard.Check(new(0,"stress",100),Guard.Limit("cpu")));
foreach(double? temp in new double?[]{null,double.NaN,0,80,100,190}) Reject(()=>Guard.Check(new(0,"gpu",temp),80));
Reject(()=>Guard.Check(new(0,"gpu",72),80,true));
Reject(()=>Guard.Check(new(0,"gpu",70,100),80));
Reject(()=>Guard.Check(new(0,"gpu",70,null,100),80));
Check(typeof(RenderControl).IsAbstract&&typeof(RenderControl).IsSealed&&typeof(Guard).GetMethod("Duty")==null&&new[]{"AdaptiveDuty","ContinuousGovernor","FlightGovernor"}.All(
    name=>typeof(Engine).Assembly.GetType("ByteBridge."+name)==null),"no adaptive controllers in production");
Check(new Plan("ssd",3600,false,true).Valid()&&new Plan("hdd",3600,false,true).Valid(),"long reads");
foreach(var p in new[]{new Plan("cpu",3600,false,true),new Plan("ssd",60,false,true),new Plan("ssd",3600,true,true),new Plan("hdd",3600)}) Check(!p.Valid(),"no unsafe extension");
Reject(()=>Guard.Check(new(1,"stress",51,Hotspot:double.NaN),80));
Reject(()=>Guard.Check(new(1,"stress",51,MemoryC:double.NegativeInfinity),80));
foreach(ulong a in new ulong[]{0,1,uint.MaxValue,1ul<<32,ulong.MaxValue,0x8515f700a426781c}) {
    foreach(ulong b in new ulong[]{0,1,uint.MaxValue,ulong.MaxValue,0x123456789abcedf0}) {
        var (hi,lo)=CpuIntegers.Reference(a,b);
        Check((((UInt128)hi<<64)|lo)==(UInt128)a*b,"independent product reference");
    }
}
Check(Enumerable.Range(0,20000).All(i=>CpuIntegers.Verify((ulong)i)),"integer arithmetic");
var dr=new Report(new Plan("gpu",900));
var monitor=new ThrottleMonitor(dr);
monitor.Observe("test",ThrottleFlags.Nvidia(4));
Check(dr.Results["powerFlags"]==1&&dr.Results["thermalFlags"]==0,"power isn't heat");
monitor.Observe("test",null);
monitor.Observe("test",ThrottleFlags.Nvidia(0x20));
monitor.Observe("test",ThrottleFlags.Nvidia(0x80));
Check(ThrottleFlags.IntelPackage(0)==null&&ThrottleFlags.IntelPackage(0x80000002)?.Thermal==false,"Intel valid bit and sticky status");
monitor.Observe("test",ThrottleFlags.IntelGpu(8));
Check(dr.Results["gpuThrottleWarnings"]==4&&dr.Results["thermalFlags"]==2&&dr.Results["slowdownFlags"]==1&&
      !dr.Results.ContainsKey("sensorLosses"),"throttle flags and unavailable flags are warnings");
var packageReport=new Report(new Plan("cpu",900));
var packageMonitor=new ThrottleMonitor(packageReport);
packageMonitor.Observe("test",ThrottleFlags.IntelPackage(0x80000001));
packageMonitor.Observe("test",null);
Check(packageReport.Results["thermalFlags"]==1&&packageReport.Results["throttleMissing"]==1,"CPU throttle evidence");
var folder=Directory.CreateTempSubdirectory("bb-log-test-");
try {
    for(int i=0;i<21;i++){
        using var log=new RunJournal(folder.FullName,new("gpu",900));
        log.Observe(JsonSerializer.SerializeToElement(new{type="identified",model="test",vendor="test",facts=new{test="sensitive"}},Wire.Opt));
        log.Observe(JsonSerializer.SerializeToElement(new{type="sample",sample=new Sample(500,"render",61),counters=new{dxFrames=20},passes=24,ticket="private"},Wire.Opt));
        var lost=log.Recover("timeout",-1);
        Check(lost?.State=="incomplete"&&lost.Elapsed==500&&lost.Results["dxFrames"]==20&&lost.Passes==24&&lost.Reason.Contains("FFFFFFFF"),"worker failure recovery");
        log.Interrupt("timeout");
    }
    using(var crashed=new RunJournal(folder.FullName,new("gpu",60){LocalGpu="dx",GpuMode=3,RenderWidth=1920})){
        crashed.Observe(JsonSerializer.SerializeToElement(new{type="identified",model="test",vendor="test",facts=new{}},Wire.Opt));
        crashed.Observe(JsonSerializer.SerializeToElement(new{type="sample",sample=new Sample(38,"render",81),counters=new{dxFrames=72,localErrors=3},passes=24},Wire.Opt));
        var interrupted=crashed.Recover("timeout",-1);
        Check(interrupted?.Errors==3&&interrupted.State=="fault"&&interrupted.Elapsed==38&&interrupted.Reason.Contains("timeout"),"fault retained after termination");
        crashed.Interrupt("timeout");
    }
    using(var interruptedSale=new RunJournal(folder.FullName,new("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920})){
        interruptedSale.Observe(JsonSerializer.SerializeToElement(new{type="identified",model="test",vendor="test",facts=new{}},Wire.Opt));
        interruptedSale.Observe(JsonSerializer.SerializeToElement(new{type="sample",sample=new Sample(900,"render",82),counters=new{dxErrors=3,glErrors=2,vramErrors=2,vramInitialErrors=2},passes=24},Wire.Opt));
        var salvage=interruptedSale.Recover("timeout",-1);
        Check(salvage?.Errors==7&&salvage.State=="fault"&&salvage.Elapsed==900,"recover all stages without double-counting VRAM");
        interruptedSale.Interrupt("timeout");
    }
    var files=folder.GetFiles("*.jsonl");
    Check(files.Length==20,"journal retention");
    var content=File.ReadAllText(files[0].FullName);
    Check(content.Contains("timeout")&&content.Contains("render")&&!content.Contains("private")&&!content.Contains("sensitive"),"parent failure journal and privacy");
} finally {folder.Delete(true);}
var data=new uint[21333];
for(uint i=0;i<12;i++) {
    Patterns.Fill(data,79137,i); Check(Patterns.Verify(data,79137,i)==0,"memory");
    data[137]^=1;Check(Patterns.Verify(data,79137,i)==1,"bit flip");
}
var r=new Report(new("ram",600)){Model="DDR4"};
r.AssertCorrect(1); r.Finish("completed",""); Check(r.State=="fault"&&r.DeviceId==null,"no false pass");
Check(Wire.Id("0000000")==null&&Wire.Id("0123-345end")?.Length==64,"ids");
Console.WriteLine($"{count} checks passed");
if(args.Contains("--opencl")) {
    var card=OpenCl.Devices(2).First();
    Console.WriteLine(card);
    using var gpu=new OpenCl(card,32);
    for(int i=0;i<48;i++) Check(gpu.MemoryStep()==0,"VRAM");
    Check(gpu.Rounds==12,"rounds");
    Check(gpu.IntegerStep(0)==0&&gpu.IntegerStep(uint.MaxValue)==0,"host-verified integer lanes");
    gpu.MemoryStep();gpu.BeginMemoryCycle();
    for(int i=0;i<48;i++) Check(gpu.MemoryStep()==0,"VRAM after warmup");
    Check(gpu.Rounds==24,"second set of twelve");
    foreach(uint salt in new uint[]{0,129,255,12345}) Check(gpu.ComputeStep(salt,2)==0,"FMA");
    gpu.MemoryStep();gpu.MemoryStep();gpu.CorruptFirstWord();
    Check(gpu.MemoryStep()==1,"detect corruption");
    Console.WriteLine($"{count} checks with OpenCL including injected error");
}
Check(Specifications.Nvidia("GeForce RTX 2080")?.MaxC==88&&Specifications.Nvidia("GeForce RTX 2070")?.MaxC==89,"20 series reference");
Check(Specifications.Nvidia("NVIDIA GeForce RTX 2060 SUPER")?.MaxC==89,"2060 Super reference");
Check(Specifications.Nvidia("NVIDIA GeForce RTX 4060 Laptop GPU")==null,"mobile GPU isolation");
Check(Specifications.Nvidia("NVIDIA GeForce GTX 780")?.Memory=="GDDR5","legacy GPU");
Check(Specifications.Nvidia("NVIDIA GeForce RTX 5090")?.Memory=="GDDR7","new GPU");
Check(Specifications.Nvidia("GeForce RTX 5090 Laptop GPU")==null,"avoid desktop data on mobile");
Check(Specifications.Nvidia("GeForce RTX 4070")?.Memory.Contains("или")==true,"ambiguous memory");
int writes=0,reads=0;
var probe=new Report(new("cpu",120));
var eng=new Engine(probe,_=>{},()=>{});
Reject(()=>eng.Run(()=>new(0,"",++reads==1?50:null),80,_=>"load",_=>{writes++;return null;}));
Check(writes==0,"no work after lost sensor");
Reject(()=>eng.Run(()=>new(0,"",79),80,_=>"load",_=>{writes++;return null;}));
Check(writes==0,"no hot start");
var power=new Engine(probe,_=>{},()=>throw new Stop("power"));
Reject(()=>power.Run(()=>new(0,"",50),80,_=>"load",_=>{writes++;return null;}));
Check(writes==0,"no work on battery");
int stepCount=0;
double? Increment(double t){stepCount++;return 1;}
var completed=new Report(new Plan("cpu",1));
new Engine(completed,_=>{},()=>{}).Run(()=>new(0,"",45),80,_=>"load",Increment);
Check(stepCount>0&&completed.Samples.Count>=3&&completed.Elapsed>=1,"sensor cycle");
Console.WriteLine($"Total {count} checks passed");

int memoryChecks=0,memorySteps=0;
var lowRamRun=new Report(new Plan("gpu",2));
var lowRamEngine=new Engine(lowRamRun,_=>{},()=>GpuMemoryBudget.Check(++memoryChecks>2?255:600,4096));
Reject(()=>lowRamEngine.Run(()=>new(0,"",50),80,_=>"stress",_=>{memorySteps++;return 1;}));
Check(memoryChecks==3&&memorySteps>0,"stop running GPU workload when RAM falls below reserve");
Console.WriteLine($"Total {count} checks passed including GPU memory pressure");

// Reconstruct a legacy split multiply/add without depending on CPU FMA support.
static float Sim(float v,bool split) {
    for(int j=0;j<256;j++) {
        double product=(double)v*1.0009765625;
        v=(float)((split?(float)product:product)+0.0009765625);
    }
    return v;
}
var broken=Enumerable.Range(0,256).Select(i=>Sim(1+i/256f,false)!=Sim(1+i/256f,true)).ToArray();
int vectorErrors=Enumerable.Range(0,65536).Count(i=>new[]{0,71,143,199}.Any(j=>broken[(i+j)&255]));
Check(broken.Count(v=>v)==11&&vectorErrors==10496,"legacy rounding regression");
var reference=Patterns.Reference(0);
Check(BitConverter.SingleToUInt32Bits(reference[0])==1070115738&&
      BitConverter.SingleToUInt32Bits(reference[42])==1070557475&&
      BitConverter.SingleToUInt32Bits(reference[255])==1072797687,"binary32 known answers");
for(int i=0;i<256;i++) Check(reference[i]==Sim(1+i/1024f,true)&&reference[i]==Sim(1+i/1024f,false)&&reference[i]<2,"exact across CPU and legacy OpenCL");
Check(Engine.MixedCpuBuffer(516,3680)==64&&Engine.MixedCpuBuffer(32768,32768)==4096,"unchanged CPU + RAM profile");
RamBudgetTests.Run();
RamEccTests.Run();
var ramRun=new Report(new Plan("ram",300));
int budgetReads=0;
Reject(()=>new Engine(ramRun,_=>{},()=>{}).Ram(()=>new(0,"",null),()=>(++budgetReads==1?516:255,3680),true));
Check(budgetReads==2&&ramRun.Passes==0&&ramRun.Results["bufferMiB"]==0&&ramRun.Results["ramPlannedMiB"]==64,"RAM pressure at runtime");
Console.WriteLine($"{count} checks passed including 10496 legacy rounding regression and low-memory RAM profile");

foreach (var kind in Plan.Options.Keys) {
    var sale=Launch.Parse([$"ByteBridge-pages-{kind}-{id}-{secret}.exe"]).Pages!;
    var buy=Launch.Parse([$"ByteBridge-order-{kind}-{id}-{secret} (2).exe"]).Pages!;
    if(kind=="gpu"){
        var pinned=new Plan("gpu",1800){RenderWidth=1920,GpuMode=2};
        Check(Launch.Parse([$"bytebridge://order/gpu/{id}/{secret}/1800/2/1920"]).Pages!.SellerPlan==pinned,"order profile");
        Check(Launch.Parse([$"ByteBridge-order-gpu-{id}-{secret}-1800-2-1920 (2).exe"]).Pages!.SellerPlan==pinned,"order installer profile");
        Check(PagesJob.Parse($"bytebridge://order/gpu/{id}/{secret}/1200/2/4000")==null&&PagesJob.Parse($"bytebridge://pages/gpu/{id}/{secret}/1200/1/640")==null,"reject invalid profiles");
    }
    Check(!sale.Buyer&&buy.Buyer&&Launch.Parse([$"bytebridge://order/{kind}/{id}/{secret}"]).Pages!.Buyer,"order binding");
    var report=new Report(new Plan(kind,buy.Seconds)){Model="Fixture",UnitHash=Wire.Id("AA03B12345")};
    report.Finish("incomplete","Unavailable");
    var url=buy.ReturnLink(JsonSerializer.SerializeToElement(report,Wire.Opt));
    var part=url.Split('.').Last().Replace('-','+').Replace('_','/');
    var enc=Convert.FromBase64String(part.PadRight((part.Length+3)/4*4,'='));
    var dataOut=new byte[enc.Length-28];
    using var aes=new AesGcm(Convert.FromHexString(secret),16);
    aes.Decrypt(enc.AsSpan(0,12),enc.AsSpan(12,dataOut.Length),enc.AsSpan(12+dataOut.Length),dataOut,Encoding.ASCII.GetBytes("bb-order1/"+id+"/"+kind));
    using var packet=JsonDocument.Parse(Decode(dataOut));
    Check(packet.RootElement.GetProperty("unit").GetString()==report.UnitHash&&packet.RootElement.GetProperty("buyer").GetBoolean()&&!url.Contains(report.UnitHash!),"private buyer return");
}
Check(Wire.Id("GPU-00000000-0000-0000-0000-000000000000")==null,"reject empty hardware UUID");
Console.WriteLine($"{count} checks passed with buyer jobs");

var thermal=new Report(new("gpu",900)){Elapsed=900};
thermal.Results["stopC"]=80;
thermal.Samples.Add(new(0,"idle",40));
for(int i=0;i<900;i++)thermal.Samples.Add(new(i,i<180?"vram":i<450?"stress":i<675?"render":i<765?"warmVram":"bench",i<600?55:70,Rate:i<400?100:75));
thermal.Finish("completed","");
Check(thermal.Results["idleC"]==40&&thermal.Results["marginC"]==10&&thermal.Results["minute15"]==70&&thermal.Results["rateChangePct"]==-25,"measured trend");
Check(Plan.Options["gpu"][0]==1200,"20 minute GPU default");
foreach(string k in new[]{"cpu","ram"})Check(Plan.Options[k][0]==900,"15 minute default");
if(args.Contains("--profile")) {
    // PoCL on a CPU, with simulated sensor input. Never identify this as an actual GPU report.
    int duration=args.Contains("--long")?1800:1200;
    var test=new Report(new("gpu",duration)){Model="PoCL CPU simulation"};
    using var card=new OpenCl(OpenCl.Devices(2).First(),32);
    var log="";
    new Engine(test,s=>{if(s.Phase!=log)Console.WriteLine($"{s.Sec}s {log=s.Phase}");},()=>{}).Gpu(card,()=>new(0,"",55),80,_=>{
        // Only the scheduler and the OpenCL kernels are exercised here, not DirectX.
        var pairs=test.Results["dxFrames"]=test.Results.GetValueOrDefault("dxFrames")+1;
        test.Results["dxPixels"]=pairs*230400;
        test.Results["dxErrors"]=0;
        Thread.Sleep(3);
        return 333;
    });
    test.Finish("completed","Simulated input");
    Console.WriteLine(Wire.Json(test.Results));
    Check(test.Passes>0&&test.Results["vramWarmRounds"]>=12&&test.Results["computeErrors"]==0&&test.Results["integerRuns"]>0,"full profile");
}
Console.WriteLine($"{count} checks passed");

// Use real phase boundaries with deterministic batches. A two-second
// synthetic run had a 400 ms SHA window that cooling could consume entirely.
var cpuReport=new Report(new Plan("cpu",120));
cpuReport.Results["stopC"]=82;
var cpuCycle=new CpuCycle(cpuReport);
foreach(var (at,phase) in new[]{(0d,"ramp"),(29.99,"ramp"),(30,"stress"),(95.99,"stress")}){
    cpuReport.Samples.Add(new(at,phase,45));
    Check(cpuCycle.Phase(at)==phase&&cpuCycle.Step(at)>0,"CPU phase "+phase);
}
Reject(cpuCycle.Finish); // Stress throughput cannot substitute for a benchmark.
long matrixElements=4L*(int)cpuReport.Results["workers"]*CpuMatrix.Elements;
Check(cpuReport.Results["cpuFp64Checks"]==matrixElements&&cpuReport.Results["cpuFp64Errors"]==0,"CPU FP64 totals");
cpuReport.Samples.Add(new(96,"bench",45));
Check(cpuCycle.Phase(96)=="bench"&&cpuCycle.Step(96)>0,"CPU SHA phase");
cpuCycle.Finish();
Check(cpuReport.Results["sha256MiBs"]>0&&cpuReport.Results["cpuFp64Checks"]==matrixElements,"SHA window excludes matrices");
var hotCpu=new Report(new Plan("cpu",120));
Reject(()=>new Engine(hotCpu,_=>{},()=>{}).Cpu(()=>new(0,"",82),82));
Check(hotCpu.Passes==0&&!hotCpu.Results.ContainsKey("sha256MiBs"),"hot CPU cannot start");
Check(cpuReport.Results["shaErrors"]==0&&cpuReport.Results["cpuFloatErrors"]==0&&cpuReport.Results["cpuFloatChecks"]>0,"CPU FP32 reference");
Console.WriteLine($"{count} checks passed with CPU");

Check(cpuReport.Results["cpuIntegerChecks"]==cpuReport.Passes*16 && cpuReport.Results["cpuIntegerErrors"]==0,"CPU integer reference");
Console.WriteLine($"{count} checks passed with CPU integer reference");
foreach(var sector in new[]{512,4096})foreach(bool ssd in new[]{true,false}){
    const long m=DiskReadProfile.BlockBytes;
    foreach(bool full in new[]{true,false}) {
        var p=new DiskReadProfile(1024*m+sector,sector,ssd,full);
        long prev=-1;
        while(!p.Complete){
            var (off,n)=p.Next();
            Check(off>prev&&off%sector==0&&n>0&&off+n<=p.Size&&(full?off==p.Bytes:off>=m),"read only schedule");
            prev=off;
            p.Advance(p.Completed==1?250:10);
        }
        var stats=new Dictionary<string,double>();
        p.Publish(stats);
        Check(stats["readErrors"]==0&&stats["readMaxMs"]==250&&stats["slowReads"]==1&&
            (full?stats["extendedComplete"]==1&&stats["readCoveragePct"]==100:stats["sampleMiB"]==(ssd?128:256)),"disk coverage and latency");
    }
}
var health=new Dictionary<string,double>{{"criticalWarning",0},{"mediaErrors",0},{"percentageUsed",99},{"availableSpare",90},{"spareThreshold",10}};
DiskHealth.Check(health,true,true,true,0);
foreach(var (key,value) in new (string,double)[]{("criticalWarning",1),("mediaErrors",1),("percentageUsed",100),("availableSpare",10),("spareThreshold",101)}) {
    var bad=new Dictionary<string,double>(health){[key]=value};
    Reject(()=>DiskHealth.Check(bad,true,true,true,0));
    bad.Remove(key);
    Reject(()=>DiskHealth.Check(bad,true,true,true,0));
}
using (var http=new HttpClient(new ManifestStub())){
    var site=new Uri("https://example.org/ByteBridge/");
    Check(ReleaseCheck.Latest(http,site).GetAwaiter().GetResult()==new Version(0,9,2),"manifest");
    Check(ReleaseCheck.Latest(http,new Uri(site,"bad/")).GetAwaiter().GetResult()==null,"bad version");
    Check(ReleaseCheck.Latest(http,new Uri("http://example.org/ByteBridge/")).GetAwaiter().GetResult()==null,"no plaintext");
}
Console.WriteLine($"{count} checks passed");
if(args is ["--updates",var feedDir,var appDir])UpdateTests.Run(feedDir,appDir).GetAwaiter().GetResult();
}catch(Exception failure){
    Console.Error.WriteLine(failure);
    Environment.ExitCode=1;
}
sealed class ManifestStub:HttpMessageHandler {
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken cancel){
        string path=message.RequestUri!.PathAndQuery;
        if(!path.EndsWith("/tester-release.json")||message.Method!=HttpMethod.Get)throw new Exception("unexpected request");
        return Task.FromResult(new HttpResponseMessage(){Content=new StringContent(path=="/ByteBridge/tester-release.json"?"{\"version\":\"0.9.2\"}":"{\"version\":\"0.9.2.exe\"}")});
    }
}
