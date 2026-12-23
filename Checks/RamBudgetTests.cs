using ByteBridge;
using System.Text.Json;

static class RamBudgetTests {
    public static void Run(){
        int checks=0;
        void Require(bool expected,string message){
            if(!expected)throw new InvalidOperationException("RAM: "+message);
            checks++;
        }
        void Reject(Action action,string message){
            try{action();}catch(Stop){checks++;return;}
            throw new InvalidOperationException("Expected stop: "+message);
        }
        var plan=new Plan("ram",1800){Level=1};
        var local=new Plan("ram",60){LocalTask="ram"};
        Require(plan.Valid()&&local.Valid()&&!Wire.Json(plan).Contains("ramPercent"),"signed default unchanged");
        Require(!(plan with{RamPercent=80}).Valid()&&!(plan with{RamMiB=8192}).Valid()&&
            !(local with{RamMiB=8192,RamPercent=80}).Valid()&&!(local with{RamPercent=91}).Valid()&&
            !(local with{RamMiB=131088}).Valid()&&!(local with{RamMiB=65}).Valid(),"isolated controls");
        Require((local with{RamPercent=1}).Valid()&&(local with{RamMiB=131072}).Valid(),"new limits");
        foreach(long ram in new long[]{512,784,1024,2048,4096,8192,16384,32768,65536,262144}){
            foreach(long commit in new long[]{512,1024,ram,524288}){
                var b=RamBudget.Select(plan,ram,commit,false);
                int target=(int)Math.Min(131072,ram/20*16);
                Require(b.Target==target&&b.Planned==Math.Min(target,Math.Min(ram,commit)/16*16-384)&&
                    b.Planned%16==0&&b.Planned>=64&&(b.Planned==target)==(b.Limit==0),"40 independent budgets");
            }
        }
        Require(RamBudget.Select(plan,8192,8192,false)==new RamBudget(6544,6544,0),"80% step");
        Require(RamBudget.Select(plan,1024,8192,false)==new RamBudget(816,640,1),"physical ceiling");
        Require(RamBudget.Select(plan,16384,1024,false)==new RamBudget(13104,640,2),"commit ceiling");
        Require(RamBudget.Select(local with{RamPercent=75},4096,8192,false).Planned==3072,"custom percentage");
        Require(RamBudget.Select(local with{RamMiB=8192},32768,32768,false).Planned==8192,"custom amount");
        Require(RamBudget.Select(local,8192,8192,true).Planned==128&&RamBudget.Select(local,516,8192,true).Planned==64,"gentle still restricted");
        Reject(()=>RamBudget.Select(local with{RamPercent=1},1024,8192,false),"never inflate small requests");
        Reject(()=>RamBudget.Select(plan,511,999,false),"low RAM");
        Reject(()=>RamBudget.Select(plan,999,511,false),"low commit");
        Reject(()=>RamBudget.Select(plan,999,0,false),"unknown commit");
        foreach(uint p in new uint[]{4,6,8}){
            var seeds=Enumerable.Range(0,8).Select(i=>RamSweep.Seed((long)i<<32,p)).ToArray();
            Require(seeds.Distinct().Count()==8&&RamSweep.Seed(1L<<31,p)==2147483648u,"upper address bits");
            foreach(uint seed in seeds)Require(Patterns.Word(seed,p)==~Patterns.Word(seed,p+1),"complement across banks");
        }
        var report=new Report(plan);
        var v=report.Results;
        List<uint[]> pages=[];
        uint[] Allocate(){
            if(pages.Count==4)throw new OutOfMemoryException();
            var page=new uint[RamBudget.PageMiB*RamSweep.WordsPerMiB];
            pages.Add(page);return page;
        }
        var run=new RamRun(report,528,2048,false,Allocate);
        void Steps(int n){for(int i=0;i<n;i++)run.Step(432,1024,i);}
        Steps(64);
        Require(v["bufferMiB"]==64&&v["ramCheckedMiB"]==0&&run.Phase=="fill","allocation alone is no evidence");
        Steps(1);
        Require(v["ramLimit"]==4&&run.Phase=="verify","failed expansion seals current buffer");
        Steps(64*3-1);
        Require(report.Passes==0&&v["ramCheckedMiB"]==0,"no early credit");
        Steps(1);
        Require(v["ramCheckedMiB"]==64&&report.Passes==2&&v["ramCompletedPatterns"]==2,"first completed pair");
        Reject(run.Finish,"partial pass");
        Steps(64*4*5);
        Reject(run.Finish,"regular patterns alone are insufficient");
        Steps(64*2);
        Require(run.Holding&&v["ramControllerMiB"]==64&&v["ramRetentionMiB"]==0,"mixed traversal");
        Require(run.PollHold(5,512,512)&&run.PollHold(14.99,512,512)&&!run.PollHold(15,512,512),"monotonic hold");
        Steps(64);
        Require(v["ramWorkers"]>=1&&v["ramWorkers"]<=v["ramThreadLimit"]&&v["ramRetentionDone"]==1,"verified retention");
        run.Finish();
        Require(report.Passes==12&&v["ramVerifiedMiB"]==768&&v["ramRestoredMiB"]==384&&v["ramCheckedMiB"]==64&&
            v["ramCoveragePct"]==12.12&&v["ramErrors"]==0&&v["ramCompletedPatterns"]==12,"repeats never increase coverage");
        var now=DateTimeOffset.UtcNow;
        var cp=new TestProgress(plan,"fixture",now.AddMinutes(-4),now,30,report.Passes,new(v),[new Sample(29,"verify",45)],null);
        Require(cp.WithinWindow(),"valid checkpoint");
        foreach(string key in new[]{"ramErrors","bufferMiB","ramCheckedMiB","ramVerifiedMiB","ramCoveragePct","ramRestoredMiB","ramInversions","ramCompletedPatterns","ramTargetMiB","ramSeriesBase"})
            Require(!(cp with{Values=new(v){[key]=v.GetValueOrDefault(key)+1}}).WithinWindow(),"reject broken checkpoint "+key);
        Require(!(cp with{Passes=11}).WithinWindow(),"no partial pair");
        var resumed=new Report(plan);
        cp.Apply(resumed,"fixture",now);
        int page=0;
        var restored=new RamRun(resumed,512,1024,false,()=>pages[page++]);
        Require(resumed.Results["ramCheckedMiB"]==0&&resumed.Results["ramTargetMiB"]==v["ramTargetMiB"],"resume resets coverage only");
        for(int i=0;i<64*4;i++)restored.Step(432,1024,30);
        Require(resumed.Passes==14&&resumed.Results["ramCompletedPatterns"]==2,"fresh allocation needs its own patterns");
        Reject(restored.Finish,"no reusing old proof");
        Reject(()=>restored.Step(900,255,31),"live commit protection");
        foreach(int limit in new[]{1,2}){
            page=0;
            var r=new Report(plan);
            var shrink=new RamRun(r,8192,8192,false,()=>pages[page++]);
            for(int i=0;i<64;i++)shrink.Step(7000,7000,i);
            shrink.Step(limit==1?399:7000,limit==2?399:7000,65);
            Require(r.Results["bufferMiB"]==64&&r.Results["ramLimit"]==limit&&shrink.Phase=="verify","pressure during growth");
        }
        Reject(()=>new RamRun(new Report(plan),512,1024,false,()=>throw new OutOfMemoryException()).Step(512,1024,0),"no viable allocation");
        // Exercise both SIMD and scalar mismatches across two adjacent pages.
        foreach(int stage in new[]{1,2,3})foreach(int location in new[]{0,1}){
            var r=new Report(local with{RamMiB=64});
            page=0;
            var test=new RamRun(r,1024,1024,false,()=>pages[page++],calibrate:false);
            for(int i=0;i<64*stage;i++)test.Step(920,920,i);
            int index=location==0?pages[0].Length-1:0;
            pages[location][index]^=0x80000000;
            for(int i=0;i<64*(4-stage);i++)test.Step(920,920,i);
            Require(r.Errors==1&&r.Passes==2&&r.Results["ramFaultOffset"]==16*1048576+(location==0?-1:3)&&
                r.Results["ramCheckedMiB"]==64&&r.Results["ramErrors"]==1,"complete inversion after corruption");
            r.Finish("diagnostic","end");
            Require(r.State=="fault"&&r.Severity=="critical","a completed faulty run cannot pass");
        }
        // Isolated choices cannot alter a fixed sale plan.
        var amount=local with { RamMiB=64,RamThreads=3,RamAutoTime=true,Seconds=3600,RamPattern=4 };
        Require(amount.Valid()&&!(amount with{Seconds=60}).Valid()&&!(plan with{RamThreads=1}).Valid()&&
            !(plan with{RamAutoTime=true}).Valid()&&!(local with{RamThreads=9}).Valid()&&
            !(local with{RamThreads=-1}).Valid(),"isolated timing and threads");
        Require(RamEstimate.Fit(8192,0,60,1,.05)==464&&
            RamEstimate.Fit(8192,0,300,5,.05)>464&&
            RamEstimate.Fit(64,0,60,1,.01)==64&&
            RamEstimate.Fit(8192,0,60,1,1)==64,"fit accounts for ramp, hold and user cap");
        // Exercise all three phases of controller and retention on real data,
        // with logical bit faults in different lanes and one clean run.
        foreach(int fault in new[]{3,5,0}){
            page=0;
            var r=new Report(amount);
            var session=new RamRun(r,1024,1024,false,()=>pages[page++]);
            var results=r.Results;
            void Move(int n){for(int i=0;i<n;i++)session.Step(800,800,i*.001);}
            Move(35);
            Require(results["ramPlannedMiB"]==64&&results["ramEtaSec"]>=5&&results["ramCheckedMiB"]==0&&
                results["ramFilledMiB"]==0&&r.Passes==0,"calibration never counts as proof");
            Move(64*5);
            Require(results["ramStage"]==3&&results["ramControllerDone"]==0,"no early controller credit");
            if(fault!=3){
                Move(64);
                Require(session.Holding&&session.PollHold(3,700,700)&&session.PollHold(7.99,700,700),"starts after last write");
                Reject(()=>session.PollHold(7.995,255,700),"pressure during retention");
                Require(!session.PollHold(8,700,700)&&!session.AutoDone,"full hold alone gives no credit");
            }
            if(fault!=0){
                int index=pages[3].Length-31;
                pages[3][index]^=0x10000;
                Move(64);
                if(fault==3){
                    Require(session.PollHold(3,700,700)&&!session.PollHold(8,700,700),"retain after mismatch");
                    Move(64);
                }
                Require(r.Errors==1&&results["ramFaultOffset"]==64*1048576-31*4+2&&
                    results["ramStage"]==6&&results["ramRetentionDone"]==1&&session.AutoDone,"exact failing byte retained to end");
            }else{
                Move(64);
                Require(session.AutoDone&&results["ramRetentionMiB"]==64&&results["ramEtaSec"]==0&&
                    results["ramCompletedPatterns"]==2&&results["ramStage"]==6,"auto completion");
                session.Finish();
            }
        }
        // Keep the 512/256 guards and commit margin, vary only physical RAM.
        foreach(long ram in new long[]{512,735,1024,1280,1600,1920,4096,16384,65536,262144}){
            foreach(long commit in new long[]{512,735,ram,524288}){
                foreach(int reserve in new[]{320,336,352,368,384}){
                    var b=RamBudget.Select(plan,ram,commit,false,reserve);
                    Require(b.Planned==Math.Min(b.Target,Math.Min(ram-reserve,commit-384)/16*16)&&
                        b.Planned%16==0&&b.Planned>=64&&(b.Planned==b.Target)==(b.Limit==0),"dynamic budget");
                }
            }
        }
        Require(RamBudget.Select(plan,735,4260,false,320)==new RamBudget(576,400,1),"735 MiB stable");
        Require(RamBudget.Select(plan,735,4260,false,384)==new RamBudget(576,336,1),"735 MiB legacy");
        Require(RamBudget.Select(plan,1600,4260,false,320)==new RamBudget(1280,1280,0),"80% reached");
        Require(RamBudget.Select(plan,735,735,false,320).Planned==336,"commit remains separate");
        Require(RamBudget.Select(plan,735,4260,false,128).Planned==336,"invalid reserve");
        using var fluctuation=new RamReserve(()=>false);
        fluctuation.Sample(735);
        fluctuation.Sample(735-16,16);
        Require(fluctuation.Current==320,"do not count own writes as other demand");
        fluctuation.Sample(735-16-37,16);
        Require(fluctuation.Current==352,"background pressure");
        fluctuation.Sample(610,32);
        Require(fluctuation.Current==384,"max reserve");
        using var missing=new RamReserve(()=>null);
        missing.Sample(1000);
        Require(missing.Current==384&&!missing.Low,"notification fallback");
        bool alerted=false;
        using var watch=new RamReserve(()=>alerted);
        var dynamicReport=new Report(plan);
        page=0;
        var dynamicRun=new RamRun(dynamicReport,735,4260,false,()=>pages[page++],reserve:watch);
        for(int i=0;i<64;i++)dynamicRun.Step(735-i,4260-i,i);
        alerted=true;
        dynamicRun.Step(671,4196,64);
        Require(dynamicReport.Results["ramLimit"]==6&&dynamicReport.Results["ramLegacyMiB"]==336&&
            dynamicReport.Results["ramReservePeakMiB"]==384&&dynamicReport.Results["ramPressure"]==1&&
            dynamicReport.Results["bufferMiB"]==64&&dynamicRun.Phase=="verify","windows signal ends growth");
        for(int i=0;i<192;i++)dynamicRun.Step(671,4196,65);
        Require(RamBudget.ValidCheckpoint(2,dynamicReport.Results),"dynamic checkpoint");
        foreach(string key in new[]{"ramPressure","ramReserveMiB","ramReservePeakMiB","ramLegacyMiB"})
            Require(!RamBudget.ValidCheckpoint(2,new(dynamicReport.Results){[key]=123}),"tampering "+key);
        Reject(()=>dynamicRun.Step(255,4196,66),"hard stop unchanged");
        Console.WriteLine($"{checks} RAM budget, measured coverage, fault and resume checks passed");
    }
}
