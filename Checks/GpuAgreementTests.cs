using ByteBridge;

static class GpuAgreementTests {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("GPU channel review: "+label);
    }
    static void Veto(Action work,string reason){
        try{work();}catch(Stop e)when(e.Protection&&!e.Fault&&e.Message.Contains(reason)){return;}
        throw new Exception("Missing GPU channel veto: "+reason);
    }
    static Sample Poll(int a,int b)=>new(10.1,"render",Math.Max(a,b),Mhz:797,Load:100){CoreSources=new(a,b,null)};
    static Beta120Tests.Session Begin(string api){
        var test=new Beta120Tests.Session(api,ten:true,dual:true);
        for(int i=0;i<100;i++)test.Poll(i/10d,86+i%2);
        test.Poll(10,87,warm:false);
        Check(test.limits.FullQueueActive,"missing full grant");
        return test;
    }
    static void Recovery(string api){
        var good=Poll(86,87) with{Hotspot=70,MemoryC=65};
        var partial=good with{CoreSources=new(86,null,null)};
        foreach(var missing in new[]{
            good with{Temp=null,CoreSources=null},good with{Temp=double.NaN},
            good with{Temp=0},good with{Temp=200},good with{Hotspot=null},
            good with{MemoryC=null},good with{CoreSources=new(87,double.NaN,null)},
            partial,good // Last case: a raw channel disappears behind an aggregate.
        }){
            var session=Begin(api);
            var report=session.Report;
            var guard=session.limits;
            var window=new GpuTemperatureWindow(report);
            double now=0;
            int revoked=0;
            guard.CoreReadings!.SuspendSubmissions=()=>revoked++;
            var first=window.Read(guard,()=>good,()=>false,()=>now,_=>throw new Exception());
            Check(first==good&&revoked==0,"healthy poll interrupted");
            now=.1;
            var retry=window.Read(guard,()=>now<1.8?missing:good,()=>ReferenceEquals(missing,good)&&now<1.8,
                ()=>now,ms=>{Check(revoked==1,"submissions active during retry");now+=ms*.001;});
            Check(now is >=1.8 and <2&&revoked==1&&retry.Temp==good.Temp&&retry.GpuTelemetryGap&&
                  Math.Abs(.1+retry.GpuRetryOffset-now)<.00001,"recovery did not retain actual time");
            Check(!System.Text.Json.JsonSerializer.Serialize(retry).Contains("RetryOffset"),"internal clock leaked");
            Check(report.Results["gpuTemperatureRetries"]==1&&report.Results["gpuTemperatureRecoveries"]==1&&
                  !report.Results.ContainsKey("sensorLosses"),"recovery counters");
            var gate=new GpuSensorWindow();
            gate.Validate(0,0,600);
            gate.Validate(.1+retry.GpuRetryOffset,now+.001,600);
            Check(!gate.Stale&&gate.WaitSeconds>1.5,"recovered interval credited to load");

            // The following failures must expire from the most recent good
            // sample even when the missing channel changes between retries.
            var last=now;
            now+=.12;
            int i=0;
            Veto(()=>window.Read(guard,()=>++i%2==0?partial:good with{Hotspot=null},()=>false,
                ()=>now,ms=>now+=ms*.001),GpuSensorWindow.TimeoutMessage);
            Check(now-last>=1.999999&&now-last<2.002&&revoked==2&&report.Results["sensorLosses"]==1,
                "deadline prolonged or expired early");
        }
        foreach(var (critical,why) in new[]{
            (partial with{Temp=100,CoreSources=new(100,null,null)},"предел GPU"),
            (partial with{Temp=105,CoreSources=new(105,null,null)},"Аварийная"),
            (partial with{Temp=null,Hotspot=100},"Hotspot"),
            (partial with{Temp=null,MemoryC=100},"VRAM"),
            (partial with{Temp=null,Hotspot=101},"Hotspot"),
            (partial with{Temp=null,MemoryC=101},"VRAM")
        }){
            var test=Begin(api);
            var window=new GpuTemperatureWindow(test.Report);
            window.Read(test.limits,()=>good,()=>false,()=>0,_=>throw new Exception());
            Veto(()=>window.Read(test.limits,()=>critical,()=>true,()=>.1,_=>throw new Exception("delayed hot trip")),why);
        }
        {
            var test=Begin(api);
            double now=0;
            var window=new GpuTemperatureWindow(test.Report);
            window.Read(test.limits,()=>good,()=>false,()=>0,_=>throw new Exception());
            now=.15;
            Veto(()=>window.Read(test.limits,()=>{
                if(now<.2)return partial;
                now=2;
                return good;
            },()=>false,()=>now,ms=>now+=ms*.001),GpuSensorWindow.TimeoutMessage);
        }
    }

    static void Transitions(){
        var cycle=new Report(new Plan("gpu",1200){Level=1,RenderWidth=1920,GpuMode=2});
        var guard=new GpuThermals(cycle,GpuPlatform.Mobile,dualCycle:true);
        var window=new GpuTemperatureWindow(cycle);
        double now=0;
        var good=Poll(70,71) with{Phase="stress",Hotspot=65,MemoryC=62};
        var partial=good with{CoreSources=new(70,null,null),MemoryC=null};
        var first=window.Read(guard,()=>good,()=>false,()=>now,_=>throw new Exception());
        guard.CoreReadings!.Observe(70,71,null);
        cycle.Samples.Add(first);
        var dx=new Report(DualEvidence.Window(cycle.Plan,600)){GraphicsApi="DirectX 11"};
        var graphics=new GpuThermals(dx,GpuPlatform.Mobile,localSaturation:true);
        graphics.CoreReadings=new(dx);
        graphics.ContinueCompute(guard,cycle);
        var handoff=new GpuTemperatureWindow(dx);
        var second=handoff.Read(graphics,()=>now<.24?partial:good,()=>false,()=>now,ms=>now+=ms*.001);
        Check(second.GpuTelemetryGap&&second.GpuRetryOffset>=.24,"fresh reader forgot queued temperature channels");
        graphics.CheckDirectXStart(graphics.CoreReadings.Resolve(second,graphics,()=>throw new Exception()));
        now=1261;
        window.BeginWindow(); // Resume the suspended outer OpenCL reader.
        var back=window.Read(guard,()=>now<1261.2?partial:good,()=>false,()=>now,ms=>now+=ms*.001);
        Check(back.GpuTelemetryGap&&back.GpuRetryOffset>=.2,"resumed reader discarded channels or inherited wall time");
    }

    public static void Run(){
        Transitions();
        foreach(var api in new[]{"DirectX 11","OpenGL"}){
            Recovery(api);
            foreach(var initial in new[]{Poll(81,88),Poll(88,81),Poll(62,88)}){
                var test=Begin(api);
                var guard=test.limits;
                var source=guard.CoreReadings!;
                int revokes=0;
                source.SuspendSubmissions=()=>revokes++;
                var pass=test.Report;
                for(int i=0;i<5;i++){
                    var row=initial with{Sec=10.1+i*.1,Temp=81,Load=null,Mhz=null};
                    source.CheckBeforeTelemetry(guard,row.Temp,row.Hotspot,row.MemoryC);
                    test.Read(row);
                    Check(pass.Samples[^1].Temp==88&&pass.Samples[^1].Load==null&&pass.Samples[^1].Mhz==null,
                        "lost hot reading or invented diagnostics");
                }
                Check(revokes==0&&test.Policy.Duty==1&&test.Policy.Overlap,"skew interrupted the queue");
                Check(pass.Results["gpuSensorDisagreement"]==5,"missing disagreement warning");
                pass.Results["dxWarmupSec"]=10;
                pass.Results["dxFlow99"]=1;
                GpuLoadEvidence.Summarize(pass);
                Check(!pass.Results.ContainsKey("dxObservedSec")||pass.Results["dxObservedSec"]==0,"credited missing load");
                var parent=new Report(new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920});
                parent.Results["stopC"]=100;
                DualEvidence.Merge(parent,pass,360);
                string prefix=api=="OpenGL"?"gl":"dx";
                Check(parent.Results["gpuSensorDisagreement"]==5&&
                      parent.Results[prefix+"CoreSpreadC"]==Math.Abs(initial.CoreSources!.Lhm!.Value-initial.CoreSources.Nvml!.Value),
                      "lost warning in merged report");
            }
            foreach(var (first,reason) in new[]{
                (Poll(100,70) with{Temp=70},"предел GPU"),(Poll(70,105) with{Temp=70},"Аварийная"),
                (Poll(87,87) with{MemoryC=100},"VRAM"),(Poll(87,87) with{Hotspot=100},"Hotspot")
            }){
                var test=Begin(api);
                Veto(()=>test.Read(first),reason);
            }
        }
        Console.WriteLine("DX11 and GL sensor warnings, temperature recovery, strict two-second loss and heat stops passed");
    }
}
