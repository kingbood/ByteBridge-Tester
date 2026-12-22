using ByteBridge;
using System.Text.Json;
static class ProgressTests {
    public static void Run(){
        int checks=0;
        void Require(bool ok){if(!ok)throw new Exception("Recovery check "+checks);checks++;}
        T RoundTrip<T>(T v)=>JsonSerializer.Deserialize<T>(Wire.Json(v),Wire.Opt)!;
        var now=DateTimeOffset.UtcNow;
        foreach(var p in Laptop.Plans(1,"both")){
            bool disk=p.Kind is "ssd" or "hdd";
            var profile=new DiskReadProfile(300L*1048576,512,true,false,true);
            for(int i=0;i<137;i++)profile.Advance(i+1);
            var cp=RoundTrip(new TestProgress(p,"A",now.AddHours(-2),now.AddHours(-1),75,disk?137:p.Kind=="ram"?2:0,
                p.Kind=="ram"?new(){["stopC"]=70,["bufferMiB"]=64,["ramPatterns"]=12,
                    ["ramVerifiedMiB"]=128,["ramInversions"]=2,["ramRestoredMiB"]=64,["ramErrors"]=0,
                    ["availableRamMiB"]=512,["availableCommitMiB"]=987}:new(){["stopC"]=70},[new Sample(73,"test",40)],disk?profile.Save():null));
            var r=new Report(p);
            cp.Apply(r,"A",now);
            Require(r.Elapsed==75&&r.Samples.Count==1&&r.Results["resumeCount"]==1&&r.Resume!=null);
            Require(!Wire.Json(r).Contains("written"));
            foreach(var bad in new[]{cp with{Device="B"},cp with{Written=now.AddDays(-2)},cp with{Seconds=p.Seconds},cp with{Plan=p with{Seconds=8}}}){
                try{bad.Apply(new Report(p),"A",now);Require(false);}catch(Stop){Require(true);}
            }
            if(disk){
                var after=new DiskReadProfile(300L*1048576,512,true,false,true);
                after.Restore(cp.Disk!);
                Require(after.Next()==profile.Next()&&after.Completed==137&&after.Rate==profile.Rate);
                var a=new Dictionary<string,double>();var b=new Dictionary<string,double>();
                profile.Publish(a,false);after.Publish(b,false);Require(Wire.Json(a)==Wire.Json(b));
            }
            if(p.Kind=="mb"){
                var board=new BoardObservation(r);
                void Scan()=>board.Scan([new("id",0,true)]);
                Scan();Require(board.Tick(75)!=null);
                for(int s=76;s<=300;s++){board.Tick(s);if(board.Due)Scan();}
                board.Complete((0,0));Require(r.Results["boardPnpScans"]==6);
            }
            if(p.Kind=="gpu"){
                Require(TestProgress.LastPoint(p)==870);
                GpuWarnings.ObservePower(r,false);
                GpuWarnings.ObservePower(r,false);
                GpuWarnings.ObservePower(r,true);
                Require(r.Results["gpuPowerLost"]==1);
                try{GpuWarnings.ObservePower(r,false,paired:true);Require(false);}catch(Stop){Require(true);}
                foreach(string key in new[]{"thermalFlags","slowdownFlags","gpuClockMissing","gpuLoadMissing","gpuThrottleWarnings"})
                    r.Results[key]=2;
                var warning=RoundTrip(cp with{Values=r.Results});
                Require(TestProgress.Safe(r)&&warning.WithinWindow());
                var recovered=new Report(p);
                warning.Apply(recovered,"A",now);
                Require(recovered.Results["gpuPowerLost"]==1&&recovered.Results["thermalFlags"]==2&&
                    recovered.Results["gpuLoadMissing"]==2&&recovered.Results["gpuClockMissing"]==2);
                foreach(string name in new[]{"gpuPreflightErrors","computeErrors","integerErrors","vramErrors",
                        "dxErrors","glErrors","gfxErrors","gpuProtectionStop","gpuIncompleteStages"}){
                    var bad=new Report(p);
                    bad.Results[name]=1;
                    Require(TestProgress.GpuFault(bad)&&!TestProgress.Safe(bad));
                    var corrupted=warning with{Values=bad.Results};
                    Require(!corrupted.WithinWindow());
                    try{corrupted.Apply(new Report(p),"A",now);Require(false);}catch(Stop){Require(true);}
                }
            }else{
                try{GpuWarnings.ObservePower(r,false);Require(false);}catch(Stop){Require(true);}
                r.Results["thermalFlags"]=1;
                Require(!TestProgress.Safe(r));
            }
            if(p.Kind=="ram"){
                var sweep=new RamSweep(false);sweep.Restore(8);
                var buf=new uint[256];
                for(int i=0;i<4;i++)sweep.Step(buf,r);
                Require(r.Passes==10);
            }
        }
        foreach(bool ssd in new[]{false,true}){
            var d=new DiskReadProfile(2048L*1048576,4096,ssd,true);
            for(int i=0;i<640;i++)d.Advance(.4);
            var after=new DiskReadProfile(d.Size,4096,ssd,true);
            after.Restore(RoundTrip(d.Save()));Require(d.Next()==after.Next());
        }
        var plans=Laptop.Plans(1,"both");
        var job=PagesJob.ForNotebookHistory();
        var c=new LaptopProgress(plans,"GPU",job,"device",1000);
        var boardReport=new Report(plans[0]){Elapsed=300,Model="Board"};
        boardReport.Finish("completed","");
        Require(c.Accept(plans[0],JsonSerializer.SerializeToElement(boardReport,Wire.Opt)));
        c.Disks["ssd"]="disk A";
        var snapshot=RoundTrip(c.Capture(new(){["screen"]="ok"}));
        var back=LaptopProgress.Open(snapshot,null,2000)!;
        Require(back.Next==1&&back.Target?.Id==job.Id&&back.Target.History&&back.Disks["ssd"]=="disk A");
        Require(back.Matches(plans,"GPU","device",2500)&&!back.Matches(plans,"GPU","wrong",2500));
        Require(LaptopProgress.Open(snapshot,null,90000000)==null);
        Require(LaptopProgress.Open(snapshot,job,3000)==null);
        var suite=Laptop.Plans(2,"both",2);
        var started=now.AddHours(-7).ToUnixTimeMilliseconds();
        var notebook=new LaptopProgress(suite,"GPU",job,"device",started);
        notebook.Disks["ssd"]="A";notebook.Disks["hdd"]="B";
        var keys=new HashSet<string>();
        foreach(var plan in suite){
            var boot=LaptopProgress.Open(RoundTrip(notebook.Capture(new())),null,now.ToUnixTimeMilliseconds())!;
            Require(boot.StageKey==notebook.StageKey&&keys.Add(boot.StageKey)&&boot.Current==plan);
            if(plan.Kind=="mb")Require(boot.CoolingMs==0);
            var at=plan.Kind=="gpu"?TestProgress.LastPoint(plan):40;
            var point=new TestProgress(plan,"fixture",now.AddMinutes(-42),now.AddMinutes(-5),at,10,
                plan.Kind=="ram"?new(){["activeSec"]=20,["bufferMiB"]=64,["ramPatterns"]=12,
                    ["ramVerifiedMiB"]=640,["ramInversions"]=10,["ramRestoredMiB"]=320,["ramErrors"]=0,
                    ["availableRamMiB"]=512,["availableCommitMiB"]=987}:new(){["activeSec"]=20},[new Sample(at,"test",42)],null);
            Require(boot.CanResume(point,now)&&!boot.CanResume(point with{Started=now.AddDays(-1)},now));
            Require(!boot.CanResume(point with{Plan=plan with{Seconds=8}},now));
            if(plan.Kind=="gpu"){
                Require(at==2070&&!boot.CanResume(point with{Seconds=2400},now));
                var gpu=new Report(plan){Model="GPU"};
                point.Apply(gpu,"fixture",now);
                Require(gpu.Elapsed==2070&&gpu.Results["resumeCount"]==1);
                var key=boot.StageKey;
                boot.SelectMode(1);
                Require(key!=boot.StageKey&&!boot.CanResume(point,now));
                boot.SelectMode(2);
            }
            var completed=new Report(plan){Model="Fixture",Elapsed=plan.Seconds};
            if(completed.Plan.Kind=="gpu") {
                var window=RenderControl.Schedule(completed.Plan.Seconds);
                for(int tick=0;tick<window.Render;tick++)
                    completed.Samples.Add(new Sample(window.Vram+window.Compute+tick,"render",55,Load:92));
                completed.Results["thermalFlags"]=1;
                completed.Results["slowdownFlags"]=1;
                GpuWarnings.ObservePower(completed,false);
            }
            completed.Finish("completed","");
            if(plan.Kind=="gpu"){
                Require(completed.State=="completed"&&completed.Severity=="warning");
                completed.Results["glErrors"]=1;
                Require(!boot.Accept(plan,JsonSerializer.SerializeToElement(completed,Wire.Opt)));
                completed.Results.Remove("glErrors");
            }
            Require(boot.Accept(plan,JsonSerializer.SerializeToElement(completed,Wire.Opt)));
            notebook=boot;
        }
        Require(notebook.Complete&&notebook.Next==6);
        Console.WriteLine($"{checks} recovery checks passed");
    }
}
