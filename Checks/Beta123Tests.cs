using ByteBridge;
using System.Text.Json;

static class Beta123Tests {
    static void Check(bool ok,string what){
        if(!ok)throw new Exception("Beta 1.0.23: "+what);
    }
    static void Protected(Action poll){
        try{poll();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
        throw new Exception("Missing protection in 10 minute pass");
    }
    public static void Run(){
        var plan=new Plan("gpu",600){Level=1,Flow99=true,FlowTenMinutes=true,RenderWidth=1920,GpuMode=2};
        Check(plan.Valid()&&plan.FixedFlow&&GpuTiming.WorkerSeconds(plan)>=2*(600+15)+80,"dual deadline");
        foreach(var bad in new[]{plan with{Seconds=120},plan with{Seconds=1200},plan with{Flow99=false},
            plan with{SingleApi="OpenCL"},plan with{Combined=true},plan with{Kind="cpu"}})
            Check(!bad.Valid(),"invalid scope");
        Check(!(plan with{FlowTenMinutes=false}).FixedFlow,"legacy 600 s profile");
        Report? first=null;
        foreach(string api in new[]{"DirectX 11","OpenGL"}){
            var single=plan with{SingleApi=api};
            Check(single.Valid()&&GpuTiming.WorkerSeconds(single)==960&&
                JsonSerializer.Deserialize<Plan>(Wire.Json(single),Wire.Opt)==single,"solo "+api);
            // Reject a change of sensor set or clock collapse at handoff.
            foreach(bool change in new[]{true,false}){
                var blocked=new Beta120Tests.Session(api,ten:true);
                for(int i=0;i<100;i++)blocked.Poll(i/10d,55+i%2,hot:64,mem:60);
                Protected(()=>blocked.Read(new Sample(10,"render",63,Hotspot:71,MemoryC:66,
                    Mhz:change?936:738,Load:100){CoreSources=new(63,63,change?63:null)}));
            }
            var test=new Beta120Tests.Session(api,ten:true,dual:true);
            var report=test.Report;
            var v=report.Results;
            v["dxWarmupSec"]=10;
            v["dxFlow99"]=1;
            for(int i=0;i<100;i++)test.Poll(i/10d,55+i%2,hot:64,mem:60);
            Check(test.Policy.Ready&&test.Policy.Duty==1,"same fixed warmup");
            for(int ms=0;ms<=600000;ms+=70){
                double t=10+ms/1000d;
                test.Read(new Sample(t,"render",63,Hotspot:71,MemoryC:66,Mhz:936.56201171875,
                    MemoryMhz:800,Watts:21.25,Rpm:2001,Load:100,Rate:2.012345678901234){
                    CoreSources=new(63,63,null){LhmMs=11.265,NvmlMs=.287,ReadGapMs=.314,PrimaryC=63}});
                Check(test.Policy.Duty==1&&test.Policy.Overlap&&test.Policy.Extra,api+" changed dispatch");
                if(ms==120050){
                    report.Elapsed=t;
                    Check(!GpuTiming.Complete(report)&&!GpuLoadEvidence.ProfileReached(report)&&
                          !Engine.AllowOpenGl(report),"120 seconds cannot finish new window");
                }
            }
            test.Poll(610,63,warm:false,hot:71,mem:66);
            report.Elapsed=610;
            v["dxFrames"]=1200;
            v["dxErrors"]=0;
            v["dxPixels"]=1200d*1920*1080;
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true);
            Check(limits.ShortFlight,"legacy thermal policy");
            Engine.ValidateDxWindow(report,true,limits);
            Check(GpuLoadEvidence.ProfileReached(report)&&v["dx99Sec"]==600&&v["dx95LongestSec"]==600&&v["dxObservedSec"]==600,api+" timed evidence");
            int index=8000;
            var sample=report.Samples[index];
            report.Samples[index]=sample with{GpuTelemetryGap=true};
            Check(!GpuLoadEvidence.ProfileReached(report)&&v["dx95Sec"]<600&&v["dx99LongestSec"]<600,"late telemetry gap");
            report.Samples[index]=sample;
            report.Finish("diagnostic",api);
            Check(Engine.AllowOpenGl(report)==(first==null),"handoff "+api);
            if(first==null)first=report;
            else first.OpenGl=report;

            // Both phases retain the same near-end thermal veto.
            Protected(()=>test.Poll(610.07,100,warm:false));
            var watch=new GpuSensorWindow();
            watch.Validate(590,590.02,610);
            Check(watch.SubmitUntil==590.2,"stale sensor deadline");
            Protected(()=>watch.Validate(590.3,590.65,610));
        }
        var packet=Wire.Json(new{type="done",report=first});
        Check(packet.Length<=GpuTiming.WorkerMessageLimit(plan),"dual export too large");
        using var doc=JsonDocument.Parse(packet);
        var root=doc.RootElement.GetProperty("report");
        foreach(var pass in new[]{root,root.GetProperty("openGl")}){
            Check(pass.GetProperty("samples").GetArrayLength()>8600&&pass.GetProperty("plan").GetProperty("seconds").GetInt32()==600&&
                pass.GetProperty("results").GetProperty("dx99LongestSec").GetDouble()==600,"truncated export");
        }
        Console.WriteLine($"Beta 1.0.23 dual 600 s simulated traces, handoff, safety and {packet.Length} char JSON passed");
    }
}
