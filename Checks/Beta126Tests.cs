using ByteBridge;
using System.Text.Json;

static class Beta126Tests {
    static void Check(bool value,string label){
        if(!value)throw new Exception("1.0.26: "+label);
    }
    static void Trip(Action poll){
        try{poll();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
        throw new Exception("Missing handoff protection");
    }
    static Sample Point(double c,double load=100)=>new(0,"idle",c,Mhz:624,Load:load){CoreSources=new(c,c,null)};
    static void Finish(Beta120Tests.Session session){
        var r=session.Report;
        Engine.ValidateDxWindow(r,true,session.limits);
        r.Finish("diagnostic","DX");
    }
    internal static Beta120Tests.Session Dx(double end=86,bool one=false,bool extra=false){
        var session=new Beta120Tests.Session("DirectX 11",ten:true,dual:true);
        void Poll(double time,double c,string phase){
            var s=Point(c) with{Sec=time,Phase=phase};
            if(one)s=s with{CoreSources=new(c,null,null)};
            if(extra)s=s with{Hotspot=70,MemoryC=65};
            session.Read(s);
        }
        for(int i=0;i<100;i++)Poll(i/10d,Math.Min(end,55+i/2),"gpuWarmup");
        for(int i=100;i<6100;i++)Poll(i/10d,end,"render");
        Poll(610,end,"render");
        var r=session.Report;
        r.Elapsed=610;
        var v=r.Results;
        v["dxWarmupSec"]=10;
        v["dxFlow99"]=1;
        v["dxFrames"]=1668;
        v["dxErrors"]=0;
        v["dxPixels"]=1668d*1920*1080;
        Finish(session);
        return session;
    }
    internal sealed class Next(Beta120Tests.Session session){
        public readonly Report Gl=new(session.Report.Plan){GraphicsApi="OpenGL",Vendor="NVIDIA"};
        public GpuThermals Limits=null!;
        public void Start(int? warning=null){
            Limits=new(Gl,GpuPlatform.Mobile,warning:warning,localSaturation:true);
            Limits.CoreReadings=new(Gl);
            int mode=Limits.ContinueFrom(session.limits);
            Gl.SelectGpuLoad(mode);
            Gl.Results["dxFlow99"]=1;
        }
        public Sample Read(Sample s)=>Limits.CoreReadings!.Resolve(s,Limits,()=>throw new Exception("unexpected retry"));
        public void Poll(Sample s)=>Limits.CheckTransition(Read(s),Gl.Plan.SelectedMode);
        public void Run(Sample sensor){
            Start();
            Poll(sensor);
            Poll(sensor);
            Check(!Limits.CoreReadings!.Consistent,"cannot inherit a permit");
            Limits.BeginFullQueue();
            var last=Read(sensor);
            Limits.CheckMonitorStart(last,Gl.Plan.SelectedMode);
            Gl.Samples.Add(last);
            var policy=new FixedQueueDispatch(Gl.Plan.SelectedMode);
            for(int i=0;i<=100;i++){
                var s=Read(sensor with{Sec=i/10d,Phase=i<100?"gpuWarmup":"render"});
                Limits.ObserveRest(s,last);
                Limits.CheckRise(last,s);
                policy.Observe(s,Limits,Limits.Resting);
                Check(!Limits.Resting&&policy.Duty>0,"warm GPU requested a rest");
                Gl.Samples.Add(s);
                last=s;
            }
            Check(policy.Duty==1&&policy.Overlap&&Limits.FullQueueActive&&Gl.Results["handoffWaitSec"]==0&&
                Gl.Results["handoffStartC"]==sensor.Temp&&Gl.Results["handoffChecks"]==4,"GL admission");
        }
    }
    public static void Boundary(double end,double c,double load)=>new Next(Dx(end)).Run(Point(c,load));
    public static void Run(){
        foreach(double c in new[]{61,65,78,86,89,90,91,97})Boundary(86,c,100);
        var cold=Dx();
        Trip(()=>RenderControl.CheckStart(2,Point(86),cold.limits.Core,cold.limits));
        var n=new Next(cold);
        n.Run(Point(86));
        Trip(()=>new Next(cold).Start());
        foreach(var bad in new[]{Point(100),Point(105),Point(86) with{Hotspot=81},Point(86) with{MemoryC=77},
                Point(86) with{Mhz=null},Point(86) with{Load=null},Point(86) with{CoreSources=new(86,null,null)}}){
            var gl=new Next(Dx());
            gl.Start();
            gl.Poll(Point(86));
            Trip(()=>gl.Poll(bad));
        }
        var lost=new Next(Dx(extra:true));
        lost.Start();
        Trip(()=>lost.Poll(Point(86)));
        var missing=new Next(Dx());
        missing.Start();
        Trip(()=>missing.Limits.CheckTransition(Point(86) with{Temp=null},2));
        var mismatch=new Next(Dx());
        mismatch.Gl.Model="other";
        Trip(()=>mismatch.Start());
        var aborted=Dx();
        aborted.Report.Finish("incomplete","cancelled");
        Trip(()=>new Next(aborted).Start());
        var single=new Next(Dx(74,one:true));
        single.Start();
        single.Poll(Point(75) with{CoreSources=new(75,null,null)});
        Trip(()=>single.Poll(Point(100) with{CoreSources=new(100,null,null)}));
        Console.WriteLine("1.0.26 warm DX to GL, cold-start isolation, single use and safety vetoes passed");
    }
    internal static Beta120Tests.Session LoadDx(JsonElement root){
        var dx=new Beta120Tests.Session("DirectX 11",ten:true,dual:true);
        foreach(var s in root.GetProperty("samples").Deserialize<Sample[]>(Wire.Opt)!)dx.Read(s);
        foreach(var v in root.GetProperty("results").EnumerateObject())dx.Report.Results[v.Name]=v.Value.GetDouble();
        dx.Report.Elapsed=root.GetProperty("elapsed").GetDouble();
        Finish(dx);
        return dx;
    }
    public static void Replay(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var dx=LoadDx(doc.RootElement);
        var end=dx.Report.Samples.Last();
        var next=new Next(dx);
        next.Run(end with{Phase="idle",Sec=0,Dispatch=null});
        Console.WriteLine($"Replayed {dx.Report.Samples.Count} DX samples. Simulated GL at {end.Temp} C / {end.Load}%, no cooldown.");
    }
}
