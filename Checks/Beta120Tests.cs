using ByteBridge;
using System.Text.Json;

static class Beta120Tests {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("Beta 1.0.20: "+label);
    }
    static void Trip(Action action,string label){
        try{action();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
        throw new Exception("Missing protection: "+label);
    }

    internal sealed class Session {
        public readonly Report Report;
        internal readonly GpuThermals limits;
        readonly GpuCoreReadings channels;
        public readonly FixedQueueDispatch Policy=new(2);
        public Session(string api,bool ten=false,bool dual=false){
            var plan=new Plan("gpu",ten?600:120){Level=1,Flow99=true,FlowTenMinutes=ten,RenderWidth=1920,GpuMode=2,SingleApi=dual?null:api};
            Report=new Report(plan){GraphicsApi=api,Vendor="NVIDIA"};
            limits=new GpuThermals(Report,GpuPlatform.Mobile,localSaturation:true);
            channels=limits.CoreReadings=new GpuCoreReadings(Report);
            limits.BeginFullQueue();
        }
        public void Read(Sample input,bool driver=false){
            var prior=Report.Samples.LastOrDefault();
            var s=channels.Resolve(input with{Dispatch=null,GpuCooling=false},limits,
                ()=>throw new Exception("Cannot invent missing sensor rechecks"));
            limits.Check(s);
            limits.ObserveRest(s,prior);
            if(prior!=null)limits.CheckRise(prior,s);
            s=s with{GpuCooling=limits.Resting};
            if(s.Phase!="idle"){
                Policy.Observe(s,limits,driver||s.GpuCooling,driver);
                s=s with{Dispatch=new(Policy.Duty,Policy.Overlap,Policy.Reason)};
            }
            Report.Samples.Add(s);
        }
        public void Poll(double time,int t,int load=100,bool warm=true,bool driver=false,
                         int hot=55,int mem=55,int mhz=936){
            Read(new Sample(time,warm?"gpuWarmup":"render",t,Load:load,Mhz:mhz,Hotspot:hot,MemoryC:mem)
                {CoreSources=new(t,t,null)},driver);
        }
    }

    public static void Run(){
        foreach(var name in new[]{"SustainedGovernor","UnpacedGovernor","RenderDemand","ThermalHistory"})
            Check(typeof(Engine).Assembly.GetType("ByteBridge."+name)==null,name+" shipped");
        foreach(var api in new[]{"DirectX 11","OpenGL"}){
            foreach(var load in new[]{0,61,100}){
                var test=new Session(api);
                for(int i=0;i<100;i++){
                    test.Poll(i/10d,Math.Min(87,55+i/2),load);
                    Check(Math.Abs(test.Policy.Duty-Math.Min(1,.22+.78*i/30d))<1e-8,api+" fixed start");
                }
                // The old OpenGL policy cut to 65% at 9.904, then gave
                // only 78.83% at 14.904. Sensor values alone cannot pace.
                test.Poll(9.904,85,load);
                Check(test.Policy.Ready&&test.Policy.Duty==1,api+" ready without a load target");
                test.Poll(10.067,72,load,warm:false);
                Check(test.Policy.Overlap&&test.Policy.Extra,api+" continuous start");
            }
            foreach(string cause in new[]{"hot","memory","sensor","driver","overheat","clock","restart","early","handoff"}){
                var test=new Session(api);
                for(int i=0;i<99;i++)test.Poll(i/10d,55+i%2);
                switch(cause){
                    case "hot":Trip(()=>test.Poll(9.9,56,hot:81),cause);break;
                    case "memory":Trip(()=>test.Poll(9.9,56,mem:77),cause);break;
                    case "early":Trip(()=>new Session(api).Poll(0,55,warm:false),cause);break;
                    case "overheat":Trip(()=>test.Poll(9.9,100),cause);break;
                    default:
                        test.Poll(9.9,56,driver:cause is "driver" or "restart",mhz:cause=="sensor"?0:cause=="clock"?600:936);
                        Check(test.Policy.Ready&&test.Policy.Duty==1,cause+" changed warmup");
                        test.Poll(10,55,warm:false,driver:cause=="driver",mhz:cause=="handoff"?600:936);
                        Check(test.Policy.Duty==1&&test.Policy.Overlap,cause+" blocked transition");
                        break;
                }
            }
        }
        Console.WriteLine("Fixed start on both APIs, no adaptive governor in Core, blocked unsafe transitions passed");
    }

    // Optional local trace check. Never include a user's report in the build.
    public static void Replay(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        foreach(var root in new[]{doc.RootElement,doc.RootElement.GetProperty("openGl")}){
            string api=root.GetProperty("graphicsApi").GetString()!;
            var test=new Session(api);
            var rows=root.GetProperty("samples").Deserialize<Sample[]>(JsonSerializerOptions.Web)!;
            foreach(var row in rows)test.Read(row);
            var measured=test.Report.Samples.Where(s=>s.Phase=="render").ToArray();
            Check(measured.Length>0&&measured.All(s=>s.Dispatch is {Duty:1,Overlap:true}),api+" fixed request");
            Console.WriteLine($"{api}: {measured.Length} recorded render samples accepted, load {measured.Min(s=>s.Load)}–{measured.Max(s=>s.Load)}%");
        }
    }
}
