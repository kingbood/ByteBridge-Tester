namespace ByteBridge;

// Only observations made under load are carried over. Wall time between runs is never credited.
public sealed record TestProgress(Plan Plan,string Device,DateTimeOffset Started,DateTimeOffset Written,
    double Seconds,long Passes,Dictionary<string,double> Values,Sample[] Samples,DiskReadProfile.Cursor? Disk) {
    // Error totals on a live DX/GL pass land in its counters before they
    // are folded into Report.Errors. Neither form is safe to resume.
    static readonly string[] GpuFailures=["gpuPreflightErrors","computeErrors","integerErrors","vramErrors",
        "dxErrors","glErrors","gfxErrors","dx12Errors","rtErrors","vkErrors","dxHresult","gpuProtectionStop","gpuIncompleteStages"];
    static readonly string[] Failures=["sensorLosses","wheaEvents","ramWheaCorrected","ramWheaUncorrected",
        "cpuCoreErrors","cpuFocusedErrors","cpuIntegerErrors","cpuFloatErrors","cpuFp64Errors","cpuVectorErrors","shaErrors",
        "displayResets","diskEvents","pnpGroupErrors","disk4kErrors","fileErrors","windowsPredictFailure","sataCrcRawDelta","mediaErrorsDelta",
        "pendingDelta","reallocatedDelta","uncorrectableDelta","ataSpinRetriesDelta","ataReallocationEventsDelta",
        "nvmeCriticalMinutesDelta","nvmeWarningMinutesDelta","disk4kActive",
        "boardPnpErrors","boardPnpEvents","readErrors","pending","uncorrectable","reallocated","mediaErrors","criticalWarning","ramErrors"];
    public static bool GpuFault(Report r){
        if(r.Errors!=0)return true;
        foreach(var key in GpuFailures)if(r.Results.GetValueOrDefault(key)!=0)return true;
        return false;
    }
    internal static bool GpuFault(System.Text.Json.JsonElement counters){
        foreach(var key in GpuFailures)
            if(counters.TryGetProperty(key,out var n)&&n.GetDouble()!=0)return true;
        return false;
    }
    static bool Safe(Plan plan,Dictionary<string,double> values){
        if(plan.Kind!="gpu"&&(values.GetValueOrDefault("thermalFlags")!=0||values.GetValueOrDefault("slowdownFlags")!=0))return false;
        if(values.GetValueOrDefault("mbPnpBlocking")!=0)return false;
        foreach(var key in Failures){
            if(key=="boardPnpErrors"&&plan.Kind=="mb"&&BoardObservation.OnlyAdvisories(k=>values.GetValueOrDefault(k,-1)))continue;
            if(values.GetValueOrDefault(key)!=0)return false;
        }
        foreach(var key in GpuFailures)if(values.GetValueOrDefault(key)!=0)return false;
        return true;
    }
    public static bool Safe(Report r)=>r.Errors==0&&Safe(r.Plan,r.Results);
    public static double LastPoint(Plan p,double warmup=0){
        if(p.Isolated)return 0;
        if(p.Kind!="gpu")return p.Seconds-5;
        var s=RenderControl.Schedule(p.Seconds);
        // Replay at least the last 90s of rendering before testing hot VRAM.
        return s.Vram+s.Compute+warmup+s.Render-90;
    }
    public bool WithinWindow(){
        double warmup=Values.GetValueOrDefault("dxWarmupSec");
        if(!(Seconds>0)||!GpuTiming.ValidWarmup(warmup)||!Plan.Valid()||Plan.DxProbe)return false;
        if(Plan.Kind is "gpu" or "ram" or "cpu" or "ssd" or "hdd"&&!Safe(Plan,Values))return false;
        if(Plan.Kind=="ram"&&!RamBudget.ValidCheckpoint(Passes,Values))return false;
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
        foreach(var (k,v) in Values)
            if(!k.StartsWith("vbios",StringComparison.Ordinal))r.Results[k]=v;
        r.Results["resumeCount"]=Values.GetValueOrDefault("resumeCount")+1;
        r.Field("Возобновление","С перерывами. Учитывается только время проверки.");
        r.Resume=this;
    }
}
