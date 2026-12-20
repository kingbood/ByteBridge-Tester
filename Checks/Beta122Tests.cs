using ByteBridge;
using System.Text.Json;

static class Beta122Tests {
    static Report Pass(string api="OpenGL")=>new(new Plan("gpu",120){
        RenderWidth=1920,GpuMode=2,Flow99=true,Level=1}){GraphicsApi=api};
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("Beta 1.0.22: "+label);
    }
    static void StopWith(Action run,string text){
        try{run();}
        catch(Stop e)when(!e.Fault&&e.Message.Contains(text)){return;}
        throw new Exception("Expected stop "+text);
    }
    public static void Run(){
        long reserve=GpuStartMemory.RenderMiB(1920,1080);
        Check(reserve==64&&GpuStartMemory.RenderMiB(2560,1440)==113&&
              GpuStartMemory.RenderMiB(3840,2160)==254,"resolution budget");
        int reads=0,steps=0,updates=0;
        var report=Pass();
        long[] trace=[561,576,564,580,578];
        var ok=GpuStartMemory.Check(report,reserve,()=>(trace[reads++],5865),
            (sec,ram,commit,required)=>{updates++;Check(required==576&&sec<=20,"status");},
            ()=>steps++,()=>{});
        Check(ok.physical==578&&reads==5&&steps==4&&updates==2&&
            report.Results["gpuInitialRamMiB"]==561&&report.Results["gpuMemoryRetries"]==4,
            "do not trust a transient recovery");
        foreach(bool commit in new[]{true,false}){
            int slept=0;
            StopWith(()=>GpuStartMemory.Check(Pass(),reserve,()=>commit?(2048,561):(561,5865),
                (_,_,_,_)=>{},()=>slept++,()=>{}),"15 МиБ");
            Check(slept==40,"bounded wait");
        }
        void NoWait()=>throw new Exception("unexpected wait");
        StopWith(()=>GpuStartMemory.Check(Pass("DirectX 11"),reserve,()=>(561,5865),
            (_,_,_,_)=>NoWait(),NoWait,()=>{}),"15 МиБ");
        StopWith(()=>GpuStartMemory.Check(Pass(),reserve,()=>(0,5865),
            (_,_,_,_)=>NoWait(),NoWait,()=>{}),"Windows");
        int power=0;
        StopWith(()=>GpuStartMemory.Check(Pass(),reserve,()=>(561,5865),
            (_,_,_,_)=>{},()=>{},()=>{if(++power>1)throw new Stop("power");}),"power");
        GpuStartMemory.Check(Pass(),reserve,()=>(576,576),(_,_,_,_)=>NoWait(),NoWait,()=>{});
        // Hold the writer across a normal sample, a gap and a thermal trip.
        using var release=new ManualResetEventSlim();
        using var entered=new ManualResetEventSlim();
        var rows=new List<(double sec,double count,bool gap,double? temp)>();
        using(var feed=new GpuLiveFeed(report,(s,c,_)=>{
            entered.Set();
            Check(release.Wait(3000),"writer blocked");
            rows.Add((s.Sec,c["dxFrames"],s.GpuTelemetryGap,s.Temp));
        })){
            try{
                report.Results["dxFrames"]=10;
                feed.Publish(new(1,"render",85));
                Check(entered.Wait(2000),"writer did not start");
                report.Results["dxFrames"]=11;
                feed.Publish(new(2,"render",86){GpuTelemetryGap=true});
                report.Results["dxFrames"]=12;
                feed.Publish(new(3,"render",90){GpuCooling=true});
            }finally{release.Set();}
        }
        Check(rows.SequenceEqual(new (double,double,bool,double?)[]{(1,10,false,85),(2,11,true,86),(3,12,false,90)}),
            "lost or changed telemetry");
        Console.WriteLine("Beta 1.0.22 memory retry, power, bounded wait, independent UI delivery and final alarm passed");
    }
    public static void Replay(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var root=doc.RootElement;
        var r=Pass("DirectX 11");
        var v=root.GetProperty("results");
        foreach(string key in new[]{"dxWarmupSec","dxFlow99"})r.Results[key]=v.GetProperty(key).GetDouble();
        r.Samples.AddRange(root.GetProperty("samples").Deserialize<Sample[]>(JsonSerializerOptions.Web)!);
        Check(!GpuLoadEvidence.ProfileReached(r),"do not fill gaps with demand");
        foreach(var key in new[]{"dxObservedSec","dx95Sec","dx95LongestSec","dx99Sec","dx99LongestSec"})
            Check(r.Results[key]==v.GetProperty(key).GetDouble(),key);
        var gl=root.GetProperty("openGl").GetProperty("results");
        var ram=gl.GetProperty("availableRamMiB").GetInt64();
        var commit=gl.GetProperty("availableCommitMiB").GetInt64();
        var second=Pass();
        int reads=0;
        GpuStartMemory.Check(second,64,()=>(reads++==0?ram:600,commit),(_,_,_,_)=>{},()=>{},()=>{});
        Check(reads==3,"first shortage, then two simulated recoveries");
        Console.WriteLine($"Real trace: {r.Samples.Count} rows, {r.Results["dx99Sec"]} s at 99+, {r.Results["dx99LongestSec"]} longest. Simulated recovery from {ram} MiB passed");
    }
}
