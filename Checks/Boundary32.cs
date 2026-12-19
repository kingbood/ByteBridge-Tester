using ByteBridge;

static class Boundary32 {
    public static void Run(){
        int checks=0;
        void Check(bool ok,string label){
            if(!ok)throw new Exception("GPU boundary: "+label);
            checks++;
        }
        var plan=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920};
        Report Window(double elapsed){
            var r=new Report(plan);
            r.Results["dxWarmupSec"]=GpuTiming.MeasurementOffset(elapsed);
            double begin=360+GpuTiming.Warmup(r);
            r.Samples.Add(new(360,"gpuWarmup",58,Load:100));
            r.Samples.Add(new(GpuTiming.RenderStamp(r,360+elapsed),"render",58,Load:99));
            for(int i=1;i<600;i++)r.Samples.Add(new(begin+i,"render",59,Load:100));
            r.Samples.Add(new(GpuTiming.RenderStamp(r,begin+600.17),"render",60,Load:99));
            GpuLoadEvidence.Summarize(r);
            return r;
        }
        foreach(double elapsed in new[]{12.016,58.991,59.999,60}){
            var full=Window(elapsed);
            Check(full.Results["dx99Sec"]==600&&full.Results["dx99LongestSec"]==600,
                "clip actual samples at both limits");
            full.Samples.RemoveAt(1);
            GpuLoadEvidence.Summarize(full);
            Check(full.Results["dx99Sec"]==599,"warm-up cannot replace a missing first reading");
            full.Samples.RemoveAt(full.Samples.Count-1);
            GpuLoadEvidence.Summarize(full);
            Check(full.Results["dx99Sec"]==598,"no extrapolation to the end");
        }
        var late=Window(60.0002);
        Check(late.Results["dx99Sec"]==599.99,"overrun cannot round down to the opening boundary");
        var early=Window(60);
        early.Samples[^1]=early.Samples[^1] with {Sec=GpuTiming.RenderStamp(early,1019.9998)};
        GpuLoadEvidence.Summarize(early);
        Check(early.Results["dx99Sec"]==599.99,"early last reading cannot round up to ten minutes");
        var restart=Window(60);
        restart.Samples.Insert(302,new(720,"idle",45,Load:100));
        GpuLoadEvidence.Summarize(restart);
        Check(restart.Results["dx99Sec"]==599&&restart.Results["dx99LongestSec"]==300,
            "resume splits a continuous 99 percent run");
        var outage=Window(60);
        outage.Samples.RemoveRange(301,2);
        GpuLoadEvidence.Summarize(outage);
        Check(outage.Results["dx99Sec"]==597&&outage.Results["dx99LongestSec"]==299,
            "a three second outage is never credited");

        // A power poll can cross the centisecond alignment for a fresh
        // window. Resuming inside an existing window must not move it.
        foreach(bool resumeRender in new[]{false,true}){
            var r=new Report(plan);
            var now=DateTimeOffset.UtcNow;
            double offset=resumeRender?450:388;
            var checkpoint=new TestProgress(plan,"GPU",now.AddMinutes(-10),now,offset,10,
                new(){["dxWarmupSec"]=28},[new(offset,resumeRender?"render":"gpuWarmup",50,Load:99)],null);
            checkpoint.Apply(r,"GPU",now);
            bool measuring=resumeRender;
            var limits=new GpuThermals(r,GpuPlatform.Mobile);
            try{
                new Engine(r,_=>{},()=>{if(measuring)Thread.Sleep(15);},limits).Run(
                    ()=>new Sample(0,"",Temp:50,Load:99,Mhz:800),
                    limits.Core,_=>measuring?"render":"gpuWarmup",_=>{
                        if(measuring)throw new OperationCanceledException();
                        measuring=true;
                        return null;
                    },continuous:true);
                throw new Exception("Missing exit at render start");
            }catch(OperationCanceledException){}
            double delta=360+GpuTiming.Warmup(r)-r.Samples[^1].Sec;
            Check(r.Samples[^1].Phase=="render"&&(resumeRender?GpuTiming.Warmup(r)==28:
                GpuTiming.Warmup(r)>28&&delta>=-1e-8&&delta<=.0100001),
                "align once to the first poll, not its preceding power check or a restart");
        }

        // Cross the render deadline inside the read callback. No DirectX
        // drain or OpenCL operation may happen before the final sensor poll.
        foreach(bool lost in new[]{false,true}){
            var r=new Report(plan);
            r.Results["dxWarmupSec"]=60;
            int reads=0,steps=0;
            var limits=new GpuThermals(r,GpuPlatform.Mobile);
            try{
                new Engine(r,_=>{},()=>{},limits).Run(
                    ()=>new Sample(0,"",Temp:++reads==3&&lost?null:50,Load:99,Mhz:800),
                    limits.Core,_=>reads<2?"render":"warmVram",_=>{
                        steps++;
                        throw new OperationCanceledException();
                    },continuous:true);
                throw new Exception("Missing exit at render end");
            }catch(OperationCanceledException) when(!lost){}
            catch(Stop e) when(lost&&e.Protection){}
            Check(reads==3&&r.Samples[^1].Phase=="render"&&steps==(lost?0:1),
                "check the closing reading before the next stage");
        }
        Console.WriteLine($"{checks} GPU measurement boundary checks passed");
    }
}
