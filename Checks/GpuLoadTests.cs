using ByteBridge;

static class GpuLoadTests {
    public static void Run() {
        int checks=0;
        void Check(bool success,string label) {
            if(!success)throw new InvalidOperationException("GPU load evidence: "+label);
            checks++;
        }
        static Sample At(double t,double? load,string phase="render")=>new(t,phase,Temp:55,Load:load);
        static Report Read(int mode,params Sample[] samples) {
            var report=new Report(new Plan("gpu",1200){GpuMode=mode});
            report.Samples.AddRange(samples);
            Diagnostics.Summarize(report);
            return report;
        }

        Check(GpuMemoryBudget.StressBudget(816,6627,1691.4,false)==(1024,1),"GT 720M low RAM leaves host headroom");
        Check(GpuMemoryBudget.StressBudget(868,6188,1691.4,false)==(1024,1),"GT 720M 1.6.25 replay: half of 2048 MiB");
        Check(GpuMemoryBudget.StressBudget(1140,6188,1691.4,false)==(1344,3),"old 1344 MiB checkpoint fits after freeing RAM");
        Check(GpuMemoryBudget.StressBudget(4096,16384,12000,false)==(8192,5),"normal dedicated GPU budget unchanged");
        Check(GpuMemoryBudget.StressBudget(868,6188,900,false).Size==640,"low RAM never overrides the video reserve");
        var sizes=Enumerable.Range(512,2048).Select(m=>GpuMemoryBudget.StressBudget(m,6188,1691.4,false).Size).ToArray();
        Check(sizes.SequenceEqual(sizes.Order())&&sizes.All(m=>m%16==0&&m<=1344),"smooth page aligned host recovery");
        Check(GpuMemoryBudget.StressBudget(816,6627,null,false).Size<=256,"unknown VRAM stays conservative");
        Check(GpuMemoryBudget.StressBudget(816,6627,1691.4,true).Size<=256,"UMA shares host memory");
        Check(GpuMemoryBudget.StressBudget(816,512,1691.4,false).Size<=128,"commit headroom");
        var pressure=new Report(new Plan("gpu",1200));
        GpuMemoryBudget.Observe(pressure,868,6188);
        GpuMemoryBudget.Observe(pressure,610,4780,"vram");
        GpuMemoryBudget.Observe(pressure,650,4800,"vram");
        GpuMemoryBudget.Observe(pressure,300,3999,"render");
        try {
            GpuMemoryBudget.Observe(pressure,199,4008,"render");
            throw new InvalidOperationException("199 MiB must stop GPU workload");
        }catch(Stop low){
            Check(!low.Fault&&low.Message.Contains("199"),"RAM pressure is not a GPU defect");
        }
        Check(pressure.Results["ramMinMiB"]==199&&pressure.Results["commitMinMiB"]==3999&&
            pressure.Results["renderRamMinMiB"]==199&&pressure.Results["vramRamMinMiB"]==610,"save phase minima before abort");
        var batch=new LegacyRenderControl(2);
        batch.Observe(At(0,20),80);
        for(int i=0;i<80;i++)batch.PairCompleted(.01);
        Check(batch.DrawBudget(true)==32,"bounded GPU work");
        batch.PairCompleted(.15);
        Check(batch.DrawBudget(true)==0,"slow draw resets work");
        batch.Observe(At(1,20) with{Temp=72},80);
        Check(batch.DrawBudget(true)==0,"thermal backoff stops extra draws");
        var saturated=Read(3,At(0,100,"gpuWarmup"),At(1,99),At(2,100),At(3,98),
            At(4,100),At(5,99),At(6,100),At(10,100),At(11,99),At(12,99,"idle"),At(13,100));
        Check(saturated.Results["dx99Sec"]==4&&saturated.Results["dx99LongestSec"]==2,
            "99% requires both endpoints and never bridges a gap, restart, low reading or warmup");
        var peakOnly=Read(2,At(0,0),At(1,100),At(2,0));
        Check(peakOnly.Results["dx99Sec"]==0&&peakOnly.Results["dx99LongestSec"]==0,"isolated 100% sample");
        var scene=Read(2);
        foreach(double t in new[]{0d,59.99,60,179.5,180,600.01})
            GpuLoadEvidence.RecordPair(scene,t,600);
        Check(scene.Results["fpsBin0"]==2+(1L<<17)+(1L<<34),"minute boundary");
        Check(scene.Results["fpsBin1"]==1&&scene.Results["fpsBin3"]==1,"last rendered pair");
        GpuLoadEvidence.RecordPair(scene,1349.99,1350);
        Check(scene.Results["fpsBin7"]==(1L<<17),"partial minute");
        GpuLoadEvidence.RecordPair(scene,2700,2700);
        Check(scene.Results["fpsBin14"]==(1L<<34),"longest cycle");

        var chart=Read(2,At(359,99,"stress"),At(360,0),At(419,61),At(420,null),At(480,0),
            At(481,99,"idle"),At(780,100),At(959,37),At(960,99,"warmVram"));
        Check(chart.Results["dxMin0"]==32+(1L<<14),"mean, absent minute and zero load");
        Check(chart.Results["dxMin1"]==101+(38L<<14),"block boundary and final minute");
        chart.Samples.Clear();
        Diagnostics.Summarize(chart);
        Check(!chart.Results.ContainsKey("dxMin0"),"rebuild on retry");
        var m=Read(3,At(0,100,"stress"),At(1,90),At(1.25,95),At(3.25,99),At(4,89),
            At(4.5,91),At(5,94),At(6,100,"warmVram")).Results;
        Check(m["dxObservedSec"]==4&&m["dxHighSec"]==2.75,"variable time weights, only render");
        Check(m["dxLongestHighSec"]==2.25&&m["dxTargetSec"]==.75,"above target still counts as high");
        var extended=Read(3,At(0,95),At(1,100));
        extended.Results["dxAdaptive"]=1;
        GpuLoadEvidence.Summarize(extended);
        Check(extended.Results["dxTargetSec"]==1,"adaptive target includes 100%");
        var limited=Read(2,At(0,70),At(1,88),At(2,100),At(3,69),At(4,70),At(5,70),At(8,78),At(9,78));
        Check(!limited.Results.ContainsKey("dx70Sec"),"manual mode not adaptive");
        limited.Results["dxPulseCount"]=0;
        GpuLoadEvidence.Summarize(limited);
        Check(limited.Results["dx70Sec"]==4&&limited.Results["dx70LongestSec"]==2,"adaptive includes peaks, breaks on dips and gaps");
        var governor=new AdaptiveDuty();
        var dx=new LegacyRenderControl(3);
        for(int i=0;i<80;i++){
            governor.Observe(i,24);
            dx.Observe(At(i,95) with{Hotspot=60,MemoryC=60},80);
            if(i==15)Check(governor.Budget<.4&&dx.Duty<.7,"bounded rise");
        }
        Check(governor.Budget==1&&dx.Duty==1,"full budget when cool");
        governor.Observe(80,5);
        dx.Observe(At(80,96) with{Temp=75,Hotspot=60,MemoryC=60},80);
        Check(governor.Budget<.15&&dx.Duty<.2,"heat cuts work");
        double reduced=governor.Budget;
        governor.Observe(81,22);
        Check(governor.Budget==reduced,"hold before recovery");
        governor.Observe(87,22);
        Check(governor.Budget>reduced&&governor.Budget<.2,"gradual recovery");
        Check(m["dxLoad"]==93,"preserve the unweighted legacy mean");
        Check(!m.ContainsKey("dxCoolingSec"),"no invented thermal state");
        Check(Read(1,At(0,40),At(1,60)).Results["dxTargetSec"]==1,"gentle bounds inclusive");
        Check(Read(2,At(0,70),At(1,85)).Results["dxTargetSec"]==1,"standard bounds inclusive");
        Check(Read(3,At(0,90),At(1,95)).Results["dxTargetSec"]==1,"intensive bounds inclusive");
        Check(Read(0,At(0,0),At(1,0)).Results["dxHighSec"]==0,"measured zero is data");
        Check(!Read(1,At(0,null),At(1,91),At(2,null)).Results.ContainsKey("dxObservedSec"),"isolated sample");

        foreach(var (load,expected) in new[]{(32d,"incomplete"),(75d,"completed")}) {
            var report=new Report(new Plan("gpu",1200){GpuMode=2});
            for(int i=360;i<=960;i++)report.Samples.Add(At(i,load));
            report.Results["dxFrames"]=100;
            report.Results["dxErrors"]=0;
            report.Finish("completed","В выполненных тестах ошибок не обнаружено.");
            Check(report.State==expected,"a completed run requires measured GPU load");
            if(load==32)Check(report.Reason.Contains("Стресс-тест"),"explain incomplete load evidence");
        }

        foreach(var gap in new[]{At(2,null),At(2,double.NaN),At(2,double.PositiveInfinity),At(2,-1),
                                  At(2,100.1),At(2,98,"stress"),At(2,98,"idle"),At(double.NaN,98)}) {
            var broken=Read(3,At(0,98),At(1,98),gap,At(3,98),At(4,98)).Results;
            Check(broken["dxObservedSec"]==2&&broken["dxLongestHighSec"]==1,"missing observation breaks streak");
        }
        var jitter=Read(3,At(400.111,91),At(402.111,92),At(404.112,94),At(405.112,93)).Results;
        Check(jitter["dxObservedSec"]==3&&jitter["dxLongestHighSec"]==2,"2.000 accepted, 2.001 rejected");
        var duplicate=Read(3,At(0,98),At(1,98),At(1,98),At(2,98)).Results;
        Check(duplicate["dxObservedSec"]==2&&duplicate["dxLongestHighSec"]==1,"duplicate resets streak");
        var rewind=Read(3,At(0,98),At(1,98),At(.3,98),At(.8,98),At(1,98),At(2,98)).Results;
        Check(rewind["dxHighSec"]==2&&rewind["dxLongestHighSec"]==1,"clock rewind cannot add busy time");
        var shortRun=Read(3,Enumerable.Range(0,61).Select(i=>At(i==60?59.999:i,90)).ToArray());
        Check(shortRun.Results["dxLongestHighSec"]==59.99,"never round up to a certificate threshold");
        foreach(var plan in new[]{new Plan("gpu",0){DxProbe=true},new Plan("gpu",60){Combined=true},new Plan("cpu",900)}) {
            var other=new Report(plan);
            other.Samples.AddRange([At(0,95),At(1,95)]);
            Diagnostics.Summarize(other);
            Check(!other.Results.ContainsKey("dxHighSec"),"exclude other plans");
        }

        foreach(int duration in new[]{1200,1800}) {
            int scheduled=RenderControl.Schedule(duration).Render;
            var report=new Report(new Plan("gpu",duration){GpuMode=3});
            for(int i=0;i<=scheduled*9/10;i++)report.Samples.Add(At(i,i<=scheduled*8/10?92:72));
            report.Finish("completed","");
            Check(GpuLoadEvidence.Sustained(report),"planned coverage and high thresholds");
            report.State="incomplete";
            Check(!GpuLoadEvidence.Sustained(report),"interrupted run is never certified");
            report.State="completed";
            foreach(var (key,threshold) in new[]{("dxObservedSec",scheduled*.9),("dxHighSec",scheduled*.8),("dxLongestHighSec",60d)}) {
                var previous=report.Results[key];
                report.Results[key]=threshold-.01;
                Check(!GpuLoadEvidence.Sustained(report),key+" below threshold");
                report.Results[key]=previous;
            }
        }

        // Exercise the real timing hook with a synthetic one-step workload.
        // It must account for the final bounded step even if the run is stopped.
        foreach(bool warm in new[]{false,true}) {
            var report=new Report(new Plan("gpu",1200));
            var engine=new Engine(report,_=>{},()=>{});
            try {
                engine.Run(()=>new Sample(0,"",Temp:warm?69:48,Load:45),80,_=>"render",_=>{
                    Thread.Sleep(25);
                    throw new OperationCanceledException();
                });
            } catch(OperationCanceledException){}
            double cooling=report.Results.GetValueOrDefault("dxCoolingSec");
            Check(cooling==0&&report.Results["renderSec"]>=.02,"warm and cold runs dispatch without pacing");
        }
        Console.WriteLine($"{checks} GPU load evidence checks passed");
    }
}
