using ByteBridge;
using System.Text.Json;

static class Beta124Tests {
    static void Check(bool value,string label){
        if(!value)throw new Exception("1.0.24: "+label);
    }
    static void Trip(Action poll){
        try{poll();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
        throw new Exception("Missing handoff protection");
    }
    static readonly Plan plan=new("gpu",600){Level=1,GpuMode=2,Flow99=true,FlowTenMinutes=true,RenderWidth=1920};
    static Sample Sensor(double c,double load=0)=>new(0,"idle",c,Mhz:624,Load:load){CoreSources=new(c,c,null)};
    static GpuHandoff Gate(Sample last){
        var r=new Report(plan){GraphicsApi="OpenGL"};
        var limits=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true);
        limits.CoreReadings=new GpuCoreReadings(r);
        limits.CoreReadings.Observe(61,61,null);
        return new(limits,last);
    }
    public static void Run(){
        var gate=Gate(Sensor(86,100));
        Check(gate.Ready(Sensor(61))&&gate.WaitingFor==null,"no timed pause at 61 C");
        Check(!gate.Ready(Sensor(78))&&gate.WaitingFor=="temperature","safety reserve");
        Check(!gate.Ready(Sensor(61,80))&&gate.WaitingFor=="load","external load");
        Trip(()=>gate.Ready(Sensor(100)));
        Trip(()=>gate.Ready(Sensor(61) with{Temp=null}));
        Trip(()=>gate.Ready(Sensor(61) with{CoreSources=new(61,null,null)}));
        Trip(()=>Gate(Sensor(86) with{Hotspot=75}).Ready(Sensor(61)));
        Trip(()=>gate.Ready(Sensor(61) with{Hotspot=89}));
        Trip(()=>gate.Ready(Sensor(61) with{MemoryC=85}));
        var dx=new Report(plan){GraphicsApi="DirectX 11"};
        dx.Results["dxWarmupSec"]=10;
        dx.Results["dxFrames"]=2;
        dx.Results["dxErrors"]=0;
        dx.Results["displayResets"]=0;
        dx.Samples.Add(new(7,"gpuWarmup",80,Load:4,Watts:999));
        dx.Samples.Add(new(10.03,"render",61,Mhz:824,Load:98,Rate:3){Fans=new(null,null,43,null)});
        dx.Samples.Add(new(10.8,"render",63,Mhz:826,Load:100,Rate:4));
        dx.Samples.Add(new(12.1,"render",62,Load:99){GpuTelemetryGap=true});
        dx.Finish("incomplete","partial");
        var gl=new Report(plan){GraphicsApi="OpenGL"};
        gl.Results["dxWarmupSec"]=11;
        gl.Results["thermalFlags"]=1;
        gl.Results["powerFlags"]=0;
        gl.Results["dxErrors"]=2;
        gl.Results["dxPairMismatch"]=2;
        gl.Results["dxRuleMismatch"]=1;
        gl.Results["displayResets"]=1;
        gl.Samples.Add(new(11,"render",70,83,60,1860,7000,175,0,100,73){Flags=new(false,true,false)});
        gl.Samples.Add(new(11.9,"render",72,86,60,1800,6800,165,2500,100,72));
        gl.Finish("incomplete","stop",true);
        dx.OpenGl=gl;
        var a=dx.GpuTelemetry!;
        var b=gl.GpuTelemetry!;
        Check(a.Summary.TempC.Max==63&&a.Summary.LoadPct.Average==99&&a.Seconds[0].Fps==7&&
            a.Seconds[0].CoreMHz==825&&a.Seconds[0].Fan0Pct==43,"render-only averages");
        Check(a.Seconds.Length==3&&a.Seconds[1].Gap&&a.Seconds[1].TempC==null&&a.Seconds[2].Gap,"gap filled");
        Check(a.Summary.Watts.Count==0&&a.Summary.HotspotC.Max==null&&a.Summary.FanRpm.Average==null&&
            a.Unavailable.Contains("watts")&&a.ThermalThrottling==null&&a.ComputeErrors==null&&
            a.FrameErrors==0&&a.DisplayResets==0,"missing vs measured zero");
        Check(b.Seconds.Length==1&&b.Summary.HotspotC.Max==86&&b.Summary.Watts.Average==170&&
            b.Summary.Watts.Max==175&&b.Summary.FanRpm.Average==1250&&b.Seconds[0].PowerLimited==true&&
            b.ThermalThrottling==true&&b.PowerLimited==false&&b.DisplayResets==1&&
            b.FrameErrors==2&&b.MismatchedPixels==2&&b.InvalidPixels==1,"independent flags and faults");
        using var doc=JsonDocument.Parse(Wire.Json(dx));
        Check(doc.RootElement.GetProperty("openGl").GetProperty("gpuTelemetry").GetProperty("seconds").GetArrayLength()==1&&
              doc.RootElement.GetProperty("gpuTelemetry").GetProperty("summary").GetProperty("watts")
              .GetProperty("max").ValueKind==JsonValueKind.Null,"wire");
        var empty=GpuTrace.Build(new(plan));
        Check(empty.FrameErrors==null&&empty.DisplayResets==null&&empty.Seconds.Length==0,"not started");
        var folder=Directory.CreateTempSubdirectory("bb-handoff");
        try{
            using var log=new RunJournal(folder.FullName,plan);
            void Send(object message)=>log.Observe(JsonSerializer.SerializeToElement(message,Wire.Opt));
            foreach(string api in new[]{"DirectX 11","OpenGL"}){
                if(api=="OpenGL")Send(new{type="nextApi"});
                Send(new{type="identified",model="GT 720M",vendor="NVIDIA",facts=new{}});
                Send(new{type="sample",sample=new Sample(.01,"render",api=="OpenGL"?61:86),
                    counters=new{dxFrames=1,dxWarmupSec=0},passes=1});
            }
            var trace=log.Recover("driver",1);
            Check(trace?.GraphicsApi=="OpenGL"&&trace.Samples.Count==1&&trace.GpuTelemetry?.Summary.TempC.Max==61,"mixed recovery");
            log.Interrupt("cancelled");
            Check(log.Recover("cancelled",null)?.GpuTelemetry?.Summary.TempC.Max==61,"cancelled GL trace");
        }finally{folder.Delete(true);}
        Console.WriteLine("Beta 1.0.24 safe handoff at 61 C, thermal vetoes, gaps, both telemetry summaries and GL recovery passed");
    }
    public static void Replay(string path){
        using var json=JsonDocument.Parse(File.ReadAllBytes(path));
        var root=json.RootElement;
        var r=new Report(plan){GraphicsApi="DirectX 11"};
        foreach(var f in root.GetProperty("results").EnumerateObject())r.Results[f.Name]=f.Value.GetDouble();
        r.Samples.AddRange(root.GetProperty("samples").Deserialize<Sample[]>(Wire.Opt)!);
        var trace=GpuTrace.Build(r);
        var second=root.GetProperty("openGl").GetProperty("results");
        var before=r.Samples.Last(x=>x.Phase=="render");
        double c=second.GetProperty("cooldownLastC").GetDouble(),load=second.GetProperty("cooldownLastLoad").GetDouble();
        // The GL pass has no raw samples. Supply synthetic valid channels
        // and clock to exercise only the recorded temperature/load boundary.
        Check(Gate(before).Ready(Sensor(c,load)),"handoff boundary with simulated sensor agreement");
        Check(trace.Seconds.Length==600&&trace.Summary.LoadPct.Max==100&&trace.FrameErrors==0&&
            trace.Summary.TempC.Max==88&&trace.Summary.Watts.Average==null,"replay");
        Console.WriteLine($"Actual DX trace {trace.Seconds.Length} seconds, {trace.Summary.LoadPct.Average}% average, {trace.Summary.TempC.Average} C, {trace.Seconds.Count(s=>s.Gap)} flagged bins. GL preflight simulation at {c} C and {load}% passed");
    }
}
