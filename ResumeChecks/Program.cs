using ByteBridge;
using System.Diagnostics;
// Exercise Windows DPAPI across two distinct processes. No hardware workloads.
static IEnumerable<PagesJob> Drafts(string seed){
    foreach(var kind in Plan.Options.Keys.Append("laptop")){
        var id=Wire.Hash(seed+kind)[..32];
        var secret=Wire.Hash("test/"+seed+kind);
        yield return kind=="laptop"?PagesJob.LaptopJob(id,secret):PagesJob.Parse("bytebridge://pages/"+kind+"/"+id+"/"+secret)!;
    }
}
if(args.Length==0){
    MainForm.CheckTransition();
    // Observe the actual previous state returned by the Win32 call.
    // Use this same thread and restore the host's state even on test failure.
    const uint continuous=0x80000000,system=1,display=2;
    uint saved=GpuAwake.SetThreadExecutionState(continuous|system);
    if(saved==0)throw new Exception("Cannot set initial thread state");
    try{
        using(var request=new GpuAwake()){
            if(!request.Accepted||
               (GpuAwake.SetThreadExecutionState(continuous|system|display)&3)!=3)
                throw new Exception("Windows did not register display and system requests");
        }
        if((GpuAwake.SetThreadExecutionState(continuous)&3)!=system)
            throw new Exception("Worker did not restore the prior execution state");
        Console.WriteLine("Windows GPU idle sleep and display requests, previous state restoration passed");
    }finally{GpuAwake.SetThreadExecutionState(continuous|saved);}
}
if(args.Length==1){
    var server=ProgressStore.ServerRecords<ServerFixture>(v=>"seller/online-"+v.Job).Single(v=>v.Job==args[0]);
    if(server.SigningKey!=Wire.Hash(args[0]))throw new InvalidDataException();
    var found=ProgressStore.Sellers().ToArray();
    foreach(var draft in Drafts(args[0])){
        var item=found.Single(x=>(x.Start.Pages??x.Start.Notebook)?.Id==draft.Id);
        var job=item.Start.Pages??item.Start.Notebook!;
        if(job.SellerLaunch()!=draft.SellerLaunch()||item.Data.Browser!="Edge"||job.Buyer)throw new InvalidDataException();
        if(job.Kind=="laptop"&&job.NotebookRecovery().ProfileFragment!=draft.NotebookRecovery().ProfileFragment)throw new InvalidDataException();
    }
    Console.WriteLine("Recovered six seller component launches and one notebook in second Windows process");
    var saved=ProgressStore.Read<TestProgress>(args[0])??throw new InvalidDataException();
    var report=new Report(new Plan("gpu",1200){Level=1,GpuMode=1,RenderWidth=640});
    saved.Apply(report,"fixture",DateTimeOffset.UtcNow);
    if(report.Passes!=16||report.Elapsed!=120||report.Results["resumeCount"]!=1)throw new InvalidDataException();
    var book=ProgressStore.Read<BookPoint>(args[0]+"/book")!;
    var cycle=LaptopProgress.Open(book,null,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())!;
    var inside=ProgressStore.Read<TestProgress>(cycle.StageKey)!;
    if(cycle.Next!=4||!cycle.CanResume(inside,DateTimeOffset.UtcNow))throw new InvalidDataException();
    var gpu=new Report(cycle.Current!){Model="GPU"};
    inside.Apply(gpu,"fixture",DateTimeOffset.UtcNow);
    if(gpu.Elapsed!=2082.34||GpuTiming.Warmup(gpu)!=12.34||gpu.Results["resumeCount"]!=1)throw new InvalidDataException();
    Console.WriteLine("Recovered notebook GPU at 34:42.34 including 12.34s warm-up in second Windows process");
    return;
}
string scope=Guid.NewGuid().ToString("N");
string? key=null;
try{
    if(!ProgressStore.Write("seller/online-"+scope,new ServerFixture(scope,Wire.Hash(scope))))throw new IOException();
    foreach(var draft in Drafts(scope))if(!ProgressStore.Remember(draft,"Edge"))throw new IOException();
    if(ProgressStore.Remember(PagesJob.ForNotebookHistory(),"Edge")||
       ProgressStore.Remember(PagesJob.LaptopJob(scope,Wire.Hash(scope),true),"Edge"))throw new InvalidDataException();
    var t=DateTimeOffset.UtcNow;
    var plan=new Plan("gpu",1200){Level=1,GpuMode=1,RenderWidth=640};
    var state=new TestProgress(plan,"fixture",t.AddMinutes(-3),t,120,16,new(),[new Sample(120,"stress",48)],null);
    if(!ProgressStore.Write(scope,state)||!ProgressStore.Write(scope,state))throw new IOException();
    var suite=Laptop.Plans(2,"ssd",2);
    var cycle=new LaptopProgress(suite,"GPU",PagesJob.ForNotebookHistory(),"device",t.AddHours(-6).ToUnixTimeMilliseconds());
    foreach(var stage in suite.SkipLast(1)){
        var r=new Report(stage){Model="Fixture",Elapsed=stage.Seconds};
        if(r.Plan.Kind=="gpu") {
            var window=RenderControl.Schedule(r.Plan.Seconds);
            for(int tick=0;tick<window.Render;tick++)
                r.Samples.Add(new Sample(window.Vram+window.Compute+tick,"render",55,Load:92));
        }
        r.Finish("completed","");
        if(!cycle.Accept(stage,System.Text.Json.JsonSerializer.SerializeToElement(r,Wire.Opt)))throw new InvalidDataException();
    }
    key=cycle.StageKey;
    var at=TestProgress.LastPoint(suite[^1],12.34);
    var point=new TestProgress(suite[^1],"fixture",t.AddMinutes(-42),t.AddMinutes(-6),at,20,new(){["dxWarmupSec"]=12.34},[new Sample(816,"gpuWarmup",58),new Sample(at,"render",61)],null);
    if(!ProgressStore.Write(scope+"/book",cycle.Capture(new()))||!ProgressStore.Write(key,point))throw new IOException();
    using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,scope){UseShellExecute=false})!;
    if(!child.WaitForExit(20000)||child.ExitCode!=0)throw new Exception("Recovery failed");
}finally{ProgressStore.Clear("seller/online-"+scope);foreach(var draft in Drafts(scope))ProgressStore.Clear("seller/"+draft.Id);ProgressStore.Clear(scope);ProgressStore.Clear(scope+"/book");if(key!=null)ProgressStore.Clear(key);}
if(ProgressStore.Read<TestProgress>(scope)!=null)throw new Exception("Cleanup failed");
Console.WriteLine("Windows encrypted checkpoint and server binding survived process restart");
sealed record ServerFixture(string Job,string SigningKey);
