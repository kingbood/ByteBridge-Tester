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
        public Continuation(Beta120Tests.Session? dx=null,Sample? idle=null){
            next=new(dx??Beta126Tests.Dx());
            next.Start();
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

    public static void Run(){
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
        Trip(()=>run.Read(Point(603.2,90) with{Phase="render"}),"предел полной подачи");
        var early=new Continuation();
        early.Read(Point(0));
        Trip(()=>early.Read(Point(.1) with{Phase="render"}),"безопасный переход");
        void Reject(Sample sample,string cause,bool driver=false){
            var gl=new Continuation();
            gl.Read(Point(0));
            Trip(()=>gl.Read(sample,driver),cause);
            Check(gl.Report.Samples.All(s=>s.Phase!="render"),"premature render");
        }
        Reject(Point(.1,90),"предел 90");
        Reject(Point(.1,91),"GPU 91");
        Reject(Point(.1) with{MemoryC=77},"VRAM");
        Reject(Point(.1) with{Hotspot=81},"Hotspot");
        Reject(Point(.1) with{CoreSources=new(86,null,null)},"основной канал");
        Reject(Point(.1) with{CoreSources=new(null,86,null)},"набор датчиков");
        Reject(Point(.1) with{Mhz=612},"частота");
        Reject(Point(.1),"драйвер",true);
        var rebound=new Continuation();
        rebound.Read(Point(0,76));
        Trip(()=>rebound.Read(Point(.1,88)),"скачок температуры");
        foreach(string api in new[]{"OpenGL","DirectX 11"}){
            var solo=new Beta120Tests.Session(api,ten:true);
            solo.Poll(0,55);
            Check(solo.Policy.Duty==.22&&!solo.Policy.Ready,"cold ramp changed");
        }
        Console.WriteLine("1.0.27 warm GL only, full 600s synthetic evidence, thermal, driver, sensor and clock vetoes passed");
    }
    // Wall-clock monitor with injected readings and a stub pump. Never run
    // real graphics on the CI worker. See GlChecks --handoff for real GL.
    public static void Interlocks(){
        foreach(var reason in new[]{"первую пару","91 °C","опрос датчиков GPU","свежих показаний"}){
            var next=new Beta126Tests.Next(Beta126Tests.Dx());
            next.Start();
            next.Poll(Point(0));
            next.Poll(Point(0));
            var gl=next.Gl;
            var frames=new Report(gl.Plan){GraphicsApi="OpenGL"};
            int reads=0;
            Sample Read(){
                reads++;
                if(reason=="опрос датчиков GPU"&&reads==4)Thread.Sleep(720);
                if(reason=="свежих показаний"&&reads%12==0)Thread.Sleep(230);
                return next.Read(Point(0,reason=="91 °C"&&reads==5?91:86));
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
                engine.Sustained(frames,Read,(_,_,_,_,_)=>throw new Exception("Unverified GL measurement"),Warmup);
                throw new Exception("Missing GL interlock");
            }catch(Stop e)when(e.Protection&&!e.Fault){
                Check(e.Message.Contains(reason)||reason=="опрос датчиков GPU"&&e.Message.Contains("650 мс"),e.Message);
                Console.WriteLine(e.Message);
            }
            Check(gl.Results["glProbePassed"]==0&&gl.Results.GetValueOrDefault("dxFrames")==0&&
                  gl.Samples.All(s=>s.Phase!="render"),"unverified GL pass credited");
        }
    }

    public static void Replay(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var dx=Beta126Tests.LoadDx(doc.RootElement);
        var samples=doc.RootElement.GetProperty("openGl").GetProperty("samples").Deserialize<Sample[]>(Wire.Opt)!;
        // The two pre-context polls are absent from old JSON. Reuse its
        // recorded idle point for setup only, then replay each real reading.
        var gl=new Continuation(dx,samples[0]);
        foreach(var s in samples.Skip(1)){
            try{gl.Read(s);}
            catch(Stop e)when(e.Protection&&!e.Fault){
                Check(s.Sec==2.795&&s.Temp==91&&e.Message.Contains("предел 90")&&
                    !gl.Policy.Ready&&gl.Report.Samples.All(x=>x.Phase!="render"),"unexpected veto");
                Console.WriteLine($"1.0.26 trace replay, DX {dx.Report.Samples.Count} samples, first GL stop at {s.Sec}s. {e.Message}");
                return;
            }
        }
        throw new Exception("Failed to stop the recorded GL overheat");
    }
}
