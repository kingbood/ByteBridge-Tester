using System.Diagnostics;

namespace ByteBridge;

// Short local diagnostic. Never put a producer loop on a background thread.
// At most one CPU slice and one blocking GPU dispatch can be in flight.
public sealed class CombinedCycle {
    readonly Report report;
    readonly double cpuLimit,gpuLimit;
    readonly GpuThermals? limits;
    public CombinedCycle(Report report,double cpuLimit,double gpuLimit,GpuThermals? limits=null) {
        this.limits=limits;
        if(!report.Plan.Combined||!report.Plan.Valid()||!double.IsFinite(cpuLimit)||!double.IsFinite(gpuLimit)
            ||cpuLimit<30||gpuLimit<30)throw new ArgumentException();
        this.report=report;
        report.Results["cpuStopC"]=this.cpuLimit=Math.Min(cpuLimit,75);
        report.Results["stopC"]=this.gpuLimit=Math.Min(gpuLimit,72);
    }

    internal double Check(Sample cpu,Sample gpu,double sec,Sample? previous) {
        bool idle=previous is null;
        try { Guard.Check(cpu,cpuLimit,idle); }
        catch(Stop e) {throw new Stop("CPU · "+e.Message,protection:true);}
        limits?.Check(gpu,idle);
        try { Guard.Check(gpu,gpuLimit,idle); }
        catch(Stop e) {throw new Stop("GPU · "+e.Message,protection:true);}
        if(previous?.Hotspot!=null&&gpu.Hotspot==null||previous?.MemoryC!=null&&gpu.MemoryC==null)
            throw new Stop("Потерян дополнительный термодатчик GPU.",protection:true);
        double margin=Math.Min(cpuLimit-cpu.Temp!.Value,gpuLimit-gpu.Temp!.Value);
        if(gpu.Hotspot is double hot)margin=Math.Min(margin,(limits?.Hotspot??85)-hot);
        if(gpu.MemoryC is double vram)margin=Math.Min(margin,(limits?.Memory??80)-vram);
        if(margin<=(idle?8:0))
            throw new Stop("Недостаточный запас по температуре CPU + GPU.",protection:true);
        if(previous!=null && (cpu.Temp-previous.CpuC>=12||gpu.Temp-previous.Temp>=12||
            gpu.Hotspot-previous.Hotspot>=12||gpu.MemoryC-previous.MemoryC>=12))
            throw new Stop("Быстрый нагрев CPU + GPU. Проверьте охлаждение.",protection:true);
        return Math.Min(sec<10?.10:sec<30?.20:.30,Math.Clamp(margin*.025,.04,.30));
    }

    static int CpuSlice(CpuMatrix matrix,uint salt) {
        long start=Stopwatch.GetTimestamp();
        int n=0;
        do {
            if(matrix.Verify(salt+n)<0)n++;
            else return -1;
        }while(n<512&&Stopwatch.GetElapsedTime(start).TotalMilliseconds<5);
        return n;
    }

    public void Run(Func<Sample> cpu,Func<Sample> gpu,Func<uint,uint> dispatch,Action powerAndMemory,Action<Sample> emit) {
        var clock=Stopwatch.StartNew();
        var matrix=new CpuMatrix(0);
        RunCore(cpu,gpu,dispatch,powerAndMemory,emit,()=>clock.Elapsed.TotalSeconds,Thread.Sleep,s=>CpuSlice(matrix,s));
    }

    internal void RunCore(Func<Sample> cpu,Func<Sample> gpu,Func<uint,uint> dispatch,Action powerAndMemory,
        Action<Sample> emit,Func<double> now,Action<int> sleep,Func<uint,int> cpuWork) {
        Sample? previous=null;
        double nextRead=0,nextWork=0,duty=0;
        uint round=0;
        try {
            while(true) {
                double t=now();
                if(previous!=null&&t-previous.Sec>1.5)throw new Stop("Нет свежей температуры.",protection:true);
                if(t>=nextRead||t>=report.Plan.Seconds) {
                    powerAndMemory();
                    var c=cpu();
                    var g=gpu();
                    double stamp=now();
                    if(stamp-t>1||previous!=null&&stamp-previous.Sec>1.5)
                        throw new Stop("Нет свежей температуры.",protection:true);
                    var sample=g with{Phase="combined",Sec=stamp,CpuC=c.Temp,CpuLoad=c.Load};
                    if(!new[]{c.Temp,g.Temp,g.Hotspot,g.MemoryC}.Any(v=>v.HasValue&&!double.IsFinite(v.Value)))
                        report.Samples.Add(sample);
                    duty=Check(c,g,stamp,previous);
                    previous=sample;
                    report.Results["cpuPeakC"]=Math.Max(report.Results.GetValueOrDefault("cpuPeakC"),c.Temp!.Value);
                    report.Results["gpuPeakC"]=Math.Max(report.Results.GetValueOrDefault("gpuPeakC"),g.Temp!.Value);
                    emit(sample);
                    nextRead=stamp+.5;
                    if(stamp>=report.Plan.Seconds)break;
                    continue;
                }
                if(t<nextWork) {
                    sleep(Math.Max(1,(int)(1000*Math.Min(.1,Math.Min(nextWork,nextRead)-t))));
                    continue;
                }
                powerAndMemory();
                double start=now();
                if(previous==null||start-previous.Sec>1)throw new Stop("Нет свежей температуры.",protection:true);
                if(start>=report.Plan.Seconds)continue;
                uint salt=round++;
                // Do not queue GPU work if the CPU worker is starved. Never let a
                // delayed worker start after its temperature sample has expired.
                using var ready=new ManualResetEventSlim();
                long queued=Stopwatch.GetTimestamp();
                var task=Task.Run(()=>{
                    bool expired=Stopwatch.GetElapsedTime(queued).TotalMilliseconds>250;
                    ready.Set();
                    if(expired)throw new Stop("CPU + GPU · превышено время ожидания CPU.",protection:true);
                    return cpuWork(salt);
                });
                int matrices;
                uint errors;
                try {
                    if(!ready.Wait(250)||Stopwatch.GetElapsedTime(queued).TotalMilliseconds>250)
                        throw new Stop("CPU + GPU · превышено время ожидания CPU.",protection:true);
                    errors=dispatch(salt);
                }
                finally { matrices=task.GetAwaiter().GetResult(); }
                report.Results["combinedGpuErrors"]=errors;
                report.Results["combinedCpuErrors"]=matrices<1?1:0;
                report.AssertCorrect((long)errors+(matrices<1?1:0),"CPU + GPU · ");
                report.Results["combinedMatrices"]=report.Results.GetValueOrDefault("combinedMatrices")+matrices;
                report.Passes=round;
                double cost=now()-start;
                if(cost>1)throw new Stop("CPU + GPU · превышено время одной операции.",protection:true);
                nextWork=start+Math.Max(.002,cost)/duty;
            }
            if(round==0)throw new Stop("CPU + GPU · проверка прервана до вычислений.");
        } finally {report.Elapsed=now();}
    }
}
