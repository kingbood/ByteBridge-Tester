using ByteBridge;
using System.Text.Json;

static class GpuRestTests {
    public static void Run(){
        static void Require(bool ok){if(!ok)throw new Exception("Rest before DX11");}
        static void Trip(Action action,string expected=""){
            try{action();}catch(Stop e)when(e.Message.Contains(expected)){return;}
            throw new Exception($"Missing protective stop {expected}");
        }
        var plan=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920};
        foreach(var platform in new[]{GpuPlatform.Mobile,GpuPlatform.Desktop,GpuPlatform.Unknown}){
            var cycle=new Report(plan);
            var outer=new GpuThermals(cycle,platform,dualCycle:true);
            int ms=0,published=0,power=0;
            Sample Read(){
                outer.CoreReadings!.Observe(88,null,null);
                return new Sample(0,"",88,Mhz:824,Load:0);
            }
            GpuRest.Run(cycle,360,outer,Read,()=>power++,s=>{
                Require(s.Phase=="gpuRest"&&s.Sec==360+ms/1000d&&s.Load==0);
                published++;
            },()=>ms/1000d,t=>ms+=t);
            Require(ms==60000&&published==80&&power>published&&cycle.Samples.Count==0&&cycle.Results["gpuRestSec"]==60);
            Require(JsonSerializer.SerializeToElement(cycle,Wire.Opt).GetProperty("gpuRestSamples").GetArrayLength()==80);
            foreach(string api in new[]{"DirectX 11","OpenGL"}){
                var pass=new Report(DualEvidence.Window(plan,600)){GraphicsApi=api};
                var guard=new GpuThermals(pass,platform,localSaturation:true){CoreReadings=new(pass)};
                var point=Read() with{Phase="gpuWarmup",CoreSources=new(88,null,null)};
                guard.CoreReadings.Observe(88,null,null);
                if(api=="DirectX 11"){
                    guard.ContinueCompute(outer,cycle);
                    for(int i=0;i<3;i++)guard.CheckDirectXStart(point);
                }
                guard.BeginFullQueue();
                guard.ObserveRest(point);
                Require(!guard.Resting&&guard.RestC==100);
                guard.CoreReadings.Observe(99.9,null,null);
                guard.ObserveRest(point with{Phase="render",Temp=99.9});
                Trip(()=>guard.CheckFullQueue(point with{Temp=100}),"100");
                Trip(()=>guard.CheckFullQueue(point with{Temp=105}),"Аварийная");
                Trip(()=>guard.CheckFullQueue(point with{Temp=null}));
                var lower=new GpuThermals(new(pass.Plan),platform,warning:89,localSaturation:true);
                Require(lower.RestC<89);
                Trip(()=>lower.CheckFullQueue(point with{Temp=89}));
            }
            var retried=new Report(plan);
            var monitored=new GpuThermals(retried,platform,dualCycle:true);
            var retryWindow=new GpuTemperatureWindow(retried);
            ms=0;
            GpuRest.Run(retried,360,monitored,()=>{
                var s=retryWindow.Read(monitored,()=>ms is >=2125 and <3925?
                    new Sample(0,""):new Sample(0,"",88,Mhz:824,Load:0),
                    ()=>false,()=>ms/1000d,t=>ms+=t);
                monitored.CoreReadings!.Observe(88,78,null);
                return s;
            },()=>{},row=>Require(row.Sec==360+ms/1000d||row.Sec==362),()=>ms/1000d,t=>ms+=t);
            Require(ms==60000&&retried.Results["gpuSensorDisagreement"]>1&&retried.Results["gpuTemperatureRecoveries"]==1);
            Require(retried.GpuRestSamples!.Any(s=>s.Sec==362)&&retried.GpuRestSamples!.Any(s=>s.Sec==363.945&&s.GpuTelemetryGap));
            Require(!retried.Results.ContainsKey("gpuIncompleteStages"));
            foreach(string failure in new[]{"missing","timeout","hot","power","hotspot","memory"}){
                ms=0;
                Trip(()=>GpuRest.Run(new(plan),360,outer,()=>{
                    var s=Read();
                    if(failure=="timeout")ms+=2000;
                    return failure switch{
                        "missing"=>s with{Temp=null},"hot"=>s with{Temp=100},
                        "hotspot"=>s with{Hotspot=outer.Hotspot},"memory"=>s with{MemoryC=outer.Memory},_=>s};
                },()=>{if(failure=="power")throw new Stop("AC");},_=>throw new Exception("unsafe sample"),()=>ms/1000d,t=>ms+=t));
                Require(ms<=2000);
            }
        }
        List<Sample> Delay(int when,int delay,bool repeat=false,int offset=0){
            const double start=360;
            var report=new Report(plan);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,dualCycle:true);
            int now=offset,reads=0;
            bool retry=false;
            var sent=new List<Sample>();
            var fresh=new Dictionary<double,double>();
            Sample Poll(){
                int at=now;
                bool late=repeat?++reads%2==0:at==when;
                retry=late;
                if(late)now+=delay;
                double temp=late?87:70+at%3;
                if(!late)fresh[Math.Round(start+at/1000d,3)]=temp;
                limits.CoreReadings!.Observe(temp,null,null);
                return new Sample(0,"",temp,Mhz:824,Load:0);
            }
            GpuRest.Run(report,start,limits,Poll,()=>{},sent.Add,()=>now/1000d,t=>{
                Require(!retry);
                now+=t;
            });
            Require(sent.SequenceEqual(report.GpuRestSamples!)&&report.Results["gpuRestSec"]==60);
            Require(sent.Count is >=30 and <=85&&sent[^1].Sec is >=418 and <=422);
            bool incomplete=when==0&&delay==1996;
            Require((report.Results.GetValueOrDefault("gpuIncompleteStages")==1)==incomplete);
            double previous=incomplete?360:360-.005;
            foreach(var s in sent){
                Require(s.Sec>previous&&s.Sec-previous<=2&&fresh[s.Sec]==s.Temp);
                previous=s.Sec;
            }
            Require(sent.Any(s=>s.GpuTelemetryGap));
            return sent;
        }
        var recovered=Delay(2125,1550);
        Require(recovered.Any(s=>s.Sec==362)&&recovered.Any(s=>s.Sec==363.675&&s.GpuTelemetryGap));
        Delay(2125,1874);
        Delay(0,1874,repeat:true);
        Require(Delay(58250,1800)[^1] is {Sec:420.05,GpuTelemetryGap:true});
        Require(Delay(58700,1260,offset:200)[^1] is {Sec:419.96,GpuTelemetryGap:true});
        Require(Delay(60000,1800)[^1] is {Sec:421.8,GpuTelemetryGap:true});
        Trip(()=>Delay(2125,1875),GpuSensorWindow.TimeoutMessage);
        Trip(()=>Delay(60000,1875),GpuSensorWindow.TimeoutMessage);
        Require(Delay(0,1996)[0] is {Sec:361.996,GpuTelemetryGap:true});
        Console.WriteLine("60 s idle, warm DX11 handoff, single-channel GPU stops, gap recovery, AC and timeout passed");
    }
}
