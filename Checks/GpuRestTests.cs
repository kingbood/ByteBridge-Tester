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
            foreach(string failure in new[]{"missing","disagree","timeout","hot","power","hotspot","memory"}){
                ms=0;
                Trip(()=>GpuRest.Run(new(plan),360,outer,()=>{
                    var s=Read();
                    if(failure=="timeout")ms+=2000;
                    if(failure=="disagree")outer.CoreReadings!.Observe(88,78,null);
                    return failure switch{
                        "missing"=>s with{Temp=null},"hot"=>s with{Temp=100},
                        "hotspot"=>s with{Hotspot=outer.Hotspot},"memory"=>s with{MemoryC=outer.Memory},_=>s};
                },()=>{if(failure=="power")throw new Stop("AC");},_=>throw new Exception("unsafe sample"),()=>ms/1000d,t=>ms+=t));
                Require(ms<=2000);
            }
        }
        Console.WriteLine("60 s idle, warm DX11 handoff, single-channel GPU stops, loss, AC and timeout passed");
    }
}
