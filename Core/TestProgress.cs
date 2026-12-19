namespace ByteBridge;

// Only observations made under load are carried over. Wall time between runs is never credited.
public sealed record TestProgress(Plan Plan,string Device,DateTimeOffset Started,DateTimeOffset Written,
    double Seconds,long Passes,Dictionary<string,double> Values,Sample[] Samples,DiskReadProfile.Cursor? Disk) {
    public static bool Safe(Report r)=>r.Errors==0&&!new[]{"thermalFlags","sensorLosses","slowdownFlags","wheaEvents","displayResets","diskEvents","pnpGroupErrors","boardPnpErrors","boardPnpEvents","readErrors","pending","uncorrectable","reallocated","mediaErrors","criticalWarning","dxErrors","dxHresult","gpuPreflightErrors","ramErrors","computeErrors","vramErrors"}.Any(k=>r.Results.GetValueOrDefault(k)!=0);
    public static double LastPoint(Plan p,double warmup=0){
        if(p.Kind!="gpu")return p.Seconds-5;
        var s=RenderControl.Schedule(p.Seconds);
        // Replay at least the last 90s of rendering before testing hot VRAM.
        return s.Vram+s.Compute+warmup+s.Render-90;
    }
    public bool WithinWindow(){
        double warmup=Values.GetValueOrDefault("dxWarmupSec");
        if(!(Seconds>0)||!GpuTiming.ValidWarmup(warmup)||!Plan.Valid()||Plan.DxProbe)return false;
        if(warmup>0&&(Plan.Kind!="gpu"||Seconds<Plan.Seconds*.3+warmup-.010))return false;
        return Seconds<=LastPoint(Plan,warmup);
    }
    public bool Fresh(DateTimeOffset now)=>Written>=Started&&now>=Written&&now-Written<TimeSpan.FromHours(24)&&now-Started<TimeSpan.FromDays(2);
    public void Apply(Report r,string device,DateTimeOffset now){
        if(!Fresh(now)||Plan!=r.Plan||Device!=device||!WithinWindow()||
            Passes<0||Samples.Length==0||Samples.Any(s=>s.Sec<0||s.Sec>Seconds+.1)||
            (Disk!=null)!=(Plan.Kind is "ssd" or "hdd"))
            throw new Stop("Параметры задания не совпали. Начните новый тест.");
        r.Started=Started;
        r.Samples.AddRange(Samples);
        r.Elapsed=Seconds;r.Passes=Passes;
        foreach(var (k,v) in Values)r.Results[k]=v;
        r.Results["resumeCount"]=Values.GetValueOrDefault("resumeCount")+1;
        r.Field("Возобновление","С перерывами. Учитывается только время проверки.");
        r.Resume=this;
    }
}
