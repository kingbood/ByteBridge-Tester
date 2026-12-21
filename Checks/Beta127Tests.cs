using ByteBridge;
using System.Text.Json;

static class Beta127Tests {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("1.0.27: "+label);
    }
    static void Trip(Action action,string expected){
        try{action();}catch(Stop e)when(e.Protection&&!e.Fault&&e.Message.Contains(expected)){return;}
        throw new Exception("Missing protection: "+expected);
    }
    static Sample Point(double t,int c=86,int load=100)=>new(t,"gpuWarmup",c,Mhz:824,Load:load){CoreSources=new(c,c,null)};

    sealed class Continuation {
        readonly Beta126Tests.Next next;
        public Report Report=>next.Gl;
        public readonly FixedQueueDispatch Policy=new(2);
        public Continuation(Beta120Tests.Session? dx=null,Sample? idle=null,int? warning=null){
            next=new(dx??Beta126Tests.Dx());
            next.Start(warning);
            idle??=Point(0) with{Phase="idle"};
            next.Poll(idle);
            next.Poll(idle);
            next.Limits.BeginFullQueue();
            var initial=next.Read(idle);
            next.Limits.CheckMonitorStart(initial,2);
            Report.Samples.Add(initial);
        }
        public void Read(Sample input,bool driver=false){
            var prior=Report.Samples[^1];
            var s=next.Read(input with{GpuCooling=false,Dispatch=null});
            var guard=next.Limits;
            guard.Check(s);
            guard.ObserveRest(s,prior);
            guard.CheckRise(prior,s);
            Policy.Observe(s,guard,guard.Resting||driver,driver);
            Check(Policy.Duty==1&&Policy.Overlap&&Policy.Extra&&!guard.Resting,"repeat ramp or hold");
            Report.Samples.Add(s with{Dispatch=new(Policy.Duty,Policy.Overlap,Policy.Reason)});
        }
    }

    static void TemperatureLimits(){
        var run=new Continuation();
        var report=run.Report;
        Check(report.Results["handoffGuardC"]==100&&report.Results["gpuTrackedStopC"]==100&&
              report.Results["gpuEmergencyC"]==105,"separate GL thresholds");
        foreach(int c in new[]{86,91,95,99})run.Read(Point(report.Samples.Count/10d,c));
        Trip(()=>run.Read(Point(.5,100)),"при пороге 100");
        foreach(string api in new[]{"DirectX 11","OpenGL"}){
            var session=new Beta120Tests.Session(api,ten:true);
            for(int i=0;i<100;i++)session.Poll(i/10d,Math.Min(99,55+i));
            session.Poll(10,99,warm:false);
            Check(session.limits.RestC==100&&session.Policy.Duty==1,"tracked GL/DX at 99");
            Trip(()=>session.Poll(10.1,100,warm:false),"при пороге 100");
            var emergency=new Beta120Tests.Session(api,ten:true);
            Trip(()=>emergency.Poll(0,105),"Аварийная остановка");
            GpuThermals.CheckSupervisor(104.99,session.Report.Plan);
            Trip(()=>GpuThermals.CheckSupervisor(105,session.Report.Plan),"предел 105");
            Trip(()=>GpuThermals.CheckSupervisor(double.NaN,session.Report.Plan),"Аварийная остановка");
        }
        var device=new Continuation(warning:106);
        device.Read(Point(0,89));
        Trip(()=>device.Read(Point(.1,90)),"при пороге 90");
        var lower=new GpuThermals(new Report(report.Plan),GpuPlatform.Mobile,nvCore:92,localSaturation:true);
        Check(lower.Core==82&&lower.TrackedStopC==76,"NVML restriction lost");
        Console.WriteLine("Local beta 100/105 C, driver restrictions and independent supervisor passed");
    }
    public static void Run(){
        TemperatureLimits();
        var run=new Continuation();
        for(int i=0;i<=30;i++){
            run.Read(Point(i/10d));
            Check(run.Policy.Ready==(i==30),"short check duration");
        }
        var report=run.Report;
        var v=report.Results;
        v["dxWarmupSec"]=3.1;
        for(int i=31;i<=6031;i++)run.Read(Point(i/10d) with{Phase="render"});
        report.Elapsed=603.1;
        Check(GpuTiming.Complete(report)&&GpuLoadEvidence.ProfileReached(report)&&v["dx99LongestSec"]==600&&
              v["dxObservedSec"]==600&&GpuTrace.Build(report).Seconds.Length==600,"unscored probe, full timed GL");
        report.Samples[2300]=report.Samples[2300] with{Load=98};
        Check(GpuLoadEvidence.ProfileReached(report)&&v["dx99LongestSec"]<600&&v["dx99Sec"]<600,"98% credited as 99%");
        report.Samples[2300]=report.Samples[2300] with{GpuTelemetryGap=true};
        Check(!GpuLoadEvidence.ProfileReached(report)&&v["dxObservedSec"]<600,"covered missing interval");
        Trip(()=>run.Read(Point(603.2,100) with{Phase="render"}),"предел GPU");
        var early=new Continuation();
        early.Read(Point(0));
        Trip(()=>early.Read(Point(.1) with{Phase="render"}),"безопасный переход");
        void Reject(Sample sample,string cause,bool driver=false){
            var gl=new Continuation();
            gl.Read(Point(0));
            Trip(()=>gl.Read(sample,driver),cause);
            Check(gl.Report.Samples.All(s=>s.Phase!="render"),"premature render");
        }
        Reject(Point(.1,100),"предел GPU");
        Reject(Point(.1,105),"Аварийная остановка");
        Reject(Point(.1) with{MemoryC=77},"VRAM");
        Reject(Point(.1) with{Hotspot=81},"Hotspot");
        Reject(Point(.1) with{CoreSources=new(86,null,null)},"основной канал");
        Reject(Point(.1) with{CoreSources=new(null,86,null)},"набор датчиков");
        var single=new Continuation();
        single.Read(Point(0));
        single.Read(Point(.1) with{Mhz=612});
        Check(single.Policy.ClockDrop&&single.Policy.Duty==1&&single.Policy.Overlap,"isolated GL clock dip changed demand");
        single.Read(Point(.2));
        Check(!single.Policy.ClockDrop&&single.Policy.Duty==1,"GL clock recovered");
        single.Read(Point(.3) with{Mhz=612});
        single.Read(Point(.4) with{Mhz=639});
        var edge=new Continuation();
        for(int i=0;i<30;i++)edge.Read(Point(i/10d));
        edge.Read(Point(3) with{Mhz=612});
        Check(edge.Policy.Ready&&edge.Policy.Duty==1,"dip delayed GL probe");
        edge.Read(Point(3.1) with{Phase="render",Mhz=610});
        var recovered=new Continuation();
        for(int i=0;i<=30;i++)recovered.Read(Point(i/10d));
        recovered.Read(Point(3.1) with{Phase="render",Mhz=612});
        recovered.Read(Point(3.2) with{Phase="render"});
        Check(recovered.Policy.Duty==1,"first measured GL sample dip");
        single.Read(Point(.5) with{Mhz=612},true);
        Reject(Point(.1,100) with{Mhz=612},"предел GPU");
        single.Read(Point(.6) with{Mhz=null});
        single.Read(Point(.7) with{Load=null},true);
        var rebound=new Continuation();
        rebound.Read(Point(0,76));
        rebound.Read(Point(.1,88));
        Check(rebound.Report.Results["gpuTemperatureRise"]>=1,"no temperature rise warning");
        foreach(string api in new[]{"OpenGL","DirectX 11"}){
            var solo=new Beta120Tests.Session(api,ten:true);
            solo.Poll(0,55);
            Check(solo.Policy.Duty==.22&&!solo.Policy.Ready,"cold ramp changed");
        }
        Console.WriteLine("1.0.27 warm GL only, full 600s synthetic evidence, temperature stops and nonfatal driver, telemetry and clock warnings passed");
    }
    // Wall-clock monitor with injected readings and a stub pump. Never run
    // real graphics on the CI worker. See GlChecks --handoff for real GL.
    public static void Interlocks(){
        foreach(var reason in new[]{"первую пару","100 °C","опрос датчиков GPU","свежих показаний"}){
            var next=new Beta126Tests.Next(Beta126Tests.Dx());
            next.Start();
            next.Poll(Point(0));
            next.Poll(Point(0));
            var gl=next.Gl;
            var frames=new Report(gl.Plan){GraphicsApi="OpenGL"};
            int reads=0;
            Sample Read(){
                reads++;
                if(reason=="опрос датчиков GPU"&&reads==4)Thread.Sleep(2100);
                if(reason=="свежих показаний"&&reads%12==0)Thread.Sleep(230);
                return next.Read(Point(0,reason=="100 °C"&&reads==5?100:86));
            }
            bool Warmup(double duty,bool drain,bool extra,bool overlap){
                if(duty>0){
                    Check(duty==1&&extra&&overlap,"partial grant");
                    if(reason!="первую пару")frames.Results["glProbePairs"]=1;
                }
                Thread.Sleep(2);
                return drain;
            }
            var engine=new Engine(gl,_=>{},()=>{},next.Limits);
            try{
                engine.Sustained(frames,Read,(_,_,_,_,_)=>{
                    if(reason=="свежих показаний")throw new OperationCanceledException("Recovered probe");
                    throw new Exception("Unverified GL measurement");
                },Warmup);
                throw new Exception("Missing GL interlock");
            }catch(OperationCanceledException e)when(e.Message=="Recovered probe"){
                Check(gl.Results["glProbePassed"]==1&&gl.Results["glProbeGaps"]>=1,
                      "short gaps must recover before the measured pass");
                continue;
            }catch(Stop e)when(e.Protection&&!e.Fault){
                Check(e.Message.Contains(reason)||reason=="опрос датчиков GPU"&&e.Message==GpuSensorWindow.TimeoutMessage,e.Message);
                Console.WriteLine(e.Message);
            }
            Check(gl.Results["glProbePassed"]==0&&gl.Results.GetValueOrDefault("dxFrames")==0&&
                  gl.Samples.All(s=>s.Phase!="render"),"unverified GL pass credited");
        }
    }

    public static void ReplayDual(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var dx=Beta126Tests.LoadDx(doc.RootElement);
        var samples=doc.RootElement.GetProperty("openGl").GetProperty("samples").Deserialize<Sample[]>(Wire.Opt)!;
        var gl=new Continuation(dx,samples[0]);
        foreach(var s in samples.Skip(1))gl.Read(s);
        Check(gl.Report.Samples.Last().Phase=="render","GL missing");
        Console.WriteLine($"DX {dx.Report.Samples.Count} and GL {samples.Length} original readings replayed.");
    }
    public static void ReplayWarmEntry(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var dx=Beta126Tests.LoadDx(doc.RootElement);
        var samples=doc.RootElement.GetProperty("openGl").GetProperty("samples").Deserialize<Sample[]>(Wire.Opt)!;
        // Only the recorded probe prefix exists. Do not extrapolate its outcome.
        var gl=new Continuation(dx,samples[0]);
        foreach(var s in samples.Skip(1))gl.Read(s);
        Check(samples[^1] is {Temp:91,Sec:1.106}&&!gl.Policy.Ready&&gl.Report.Samples.All(s=>s.Phase!="render"),
            "unexpected admission or wrong trace");
        Console.WriteLine($"1.0.27 trace, {dx.Report.Samples.Count} DX samples, {samples.Length-1} GL polls through 91 C at 1.106 s. No measured GL time.");
    }
    public static void Replay(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var dx=Beta126Tests.LoadDx(doc.RootElement);
        var samples=doc.RootElement.GetProperty("openGl").GetProperty("samples").Deserialize<Sample[]>(Wire.Opt)!;
        // The two pre-context polls are absent from old JSON. Reuse its
        // recorded idle point for setup only, then replay each real reading.
        // Exercise the historical 90 C veto with an explicit lower device
        // limit (106 - 10 mobile reserve - 6 tracked reserve).
        var gl=new Continuation(dx,samples[0],warning:106);
        foreach(var s in samples.Skip(1)){
            try{gl.Read(s);}
            catch(Stop e)when(e.Protection&&!e.Fault){
                Check(s.Sec==2.795&&s.Temp==91&&e.Message.Contains("при пороге 90")&&
                    !gl.Policy.Ready&&gl.Report.Samples.All(x=>x.Phase!="render"),"unexpected veto");
                Console.WriteLine($"1.0.26 trace replay, DX {dx.Report.Samples.Count} samples, first GL stop at {s.Sec}s. {e.Message}");
                return;
            }
        }
        throw new Exception("Failed to stop the recorded GL overheat");
    }
}
