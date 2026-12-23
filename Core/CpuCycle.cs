using System.Diagnostics;
using System.Security.Cryptography;

namespace ByteBridge;

// One bounded, verified batch at a time. Engine.Run owns all scheduling,
// sensor polling, heat limits and cooling between batches.
internal sealed class CpuCycle {
    readonly Report report;
    readonly CpuStage? requested;
    readonly int n;
    readonly byte[][] blocks, hashes;
    readonly CpuMatrix[] matrices;
    readonly CpuConcurrency concurrency=new();
    readonly float[] expected;
    readonly double benchStart;
    long fp64Checks,bytes;
    double time;

    public CpuCycle(Report report) {
        this.report=report;
        requested=CpuProfiles.Resolve(report.Plan.CpuProfile);
        int max=CpuProfiles.MaxThreads;
        if(report.Plan.CpuThreads<0 || report.Plan.CpuThreads>max)
            throw new Stop($"Выберите от 1 до {max} потоков CPU или автоматический режим.");
        benchStart=report.Plan.Seconds*.8;
        n=report.Plan.CpuThreads==0?max:report.Plan.CpuThreads;
        // Preserve the verified batch shape of checkpoints from the previous auto profile.
        if(report.Plan.CpuThreads==0 && report.Resume!=null &&
           report.Results.GetValueOrDefault("workers")==Math.Clamp(Environment.ProcessorCount-1,1,32))
            n=(int)report.Results["workers"];
        blocks=Enumerable.Range(0,n).Select(Patterns.Block).ToArray();
        hashes=blocks.Select(b=>SHA256.HashData(b)).ToArray();
        matrices=Enumerable.Range(0,n).Select(i=>new CpuMatrix(i)).ToArray();
        // Independent double reference for binary32 results, generated once.
        expected=Patterns.Reference(0);
        if(report.Resume!=null){
            if(report.Results["workers"]!=n)throw new Stop("Параметры задания не совпали. Изменилось число потоков CPU.");
            fp64Checks=(long)report.Results.GetValueOrDefault("cpuFp64Checks");
            time=report.Results.GetValueOrDefault("benchWorkSec");
            bytes=(long)report.Results.GetValueOrDefault("benchBytes");
        }
        report.Results["workers"]=n;
        report.Results["cpuVectorErrors"]=0;
        foreach(var stage in Enum.GetValues<CpuStage>()){
            report.Results.TryAdd(CpuVectors.Metric(stage),0);
            if(requested==null&&!CpuVectors.Supported(stage))
                report.Miss($"{CpuVectors.Name(stage)} · недоступно для процессора или ОС");
        }
    }
    public string Phase(double t)=>t<30?"ramp":t<benchStart?"stress":"bench";
    public double? Step(double t) {
        // Even a direct batch needs a fresh, valid sensor sample. Engine.Run
        // still checks power, temperature and sampling delays.
        if(report.Samples.Count==0 || !report.Results.TryGetValue("stopC",out double limit) ||
           !double.IsFinite(limit) || !double.IsFinite(t))
            throw new Stop("Нет данных температурной защиты CPU.",protection:true);
        var sample=report.Samples[^1];
        if(!double.IsFinite(sample.Sec)||t-sample.Sec is < -.001 or > 2.5)
            throw new Stop("Нет свежей температуры CPU.",protection:true);
        limit=Math.Min(limit,Guard.Limit("cpu"));
        Guard.Check(sample,limit);
        var stage=CpuVectors.Select(t,benchStart,requested);
        int vectorErrors=0,vectorSkipped=0;
        int errors=0,floatErrors=0,integerErrors=0,fp64Errors=0,fp64Skipped=0;
        // Keep the final SHA throughput measurement comparable to older runs.
        bool matrix=t<benchStart;
        CpuFault? first=null;
        void Fault(int worker,int element,string test)=>Interlocked.CompareExchange(ref first,new CpuFault(worker,element,test),null);
        var st=Stopwatch.GetTimestamp();
        Parallel.For(0,n,new ParallelOptions{MaxDegreeOfParallelism=n},i=>{
            using var running=concurrency.Enter();
            for(int lane=0;lane<64;lane++) {
                if(!CpuIntegers.Verify((ulong)((report.Passes/4+i)*64+lane))){
                    Interlocked.Increment(ref integerErrors);
                    Fault(i,lane,"целые числа");
                }
                int x=(int)((report.Passes/4+i+lane)&255);
                float value=1+x/1024f;
                for(int step=0;step<256;step++)value=MathF.FusedMultiplyAdd(value,1.0009765625f,0.0009765625f);
                if(value!=expected[x]){
                    Interlocked.Increment(ref floatErrors);
                    Fault(i,lane,"FP32");
                }
            }
            if(matrix){
                int bad=matrices[i].Verify(report.Passes/4+i);
                if(bad>=0){
                    Interlocked.Increment(ref fp64Errors);
                    Interlocked.Add(ref fp64Skipped,CpuMatrix.Elements-bad-1);
                    Fault(i,bad,"матрица FP64");
                }
            }
            if(stage is CpuStage mode){
                int bad=CpuVectors.Verify(mode,unchecked((uint)(report.Passes/4+i)));
                if(bad>=0){
                    Interlocked.Increment(ref vectorErrors);
                    Interlocked.Add(ref vectorSkipped,CpuVectors.Outputs-bad-1);
                    Fault(i,bad,CpuVectors.Name(mode));
                    return;
                }
            }
            Span<byte> digest=stackalloc byte[32];
            for(int j=0;j<4;j++) {
                SHA256.HashData(blocks[i],digest);
                if(!digest.SequenceEqual(hashes[i])){
                    Interlocked.Increment(ref errors);
                    Fault(i,j,"SHA-256");
                }
            }
        });
        concurrency.Publish(report.Results);
        report.Results["shaErrors"]=report.Results.GetValueOrDefault("shaErrors")+errors;
        report.Results["cpuFloatErrors"]=report.Results.GetValueOrDefault("cpuFloatErrors")+floatErrors;
        report.Results["cpuFloatChecks"]=(report.Passes/4+n)*64;
        report.Results["cpuIntegerChecks"]=(report.Passes/4+n)*64;
        report.Results["cpuIntegerErrors"]=report.Results.GetValueOrDefault("cpuIntegerErrors")+integerErrors;
        if(matrix)fp64Checks+=n*CpuMatrix.Elements-fp64Skipped;
        report.Results["cpuFp64Checks"]=fp64Checks;
        report.Results["cpuFp64Errors"]=report.Results.GetValueOrDefault("cpuFp64Errors")+fp64Errors;
        if(stage is CpuStage measured)
            report.Results[CpuVectors.Metric(measured)]+=n*CpuVectors.Outputs-vectorSkipped;
        report.Results["cpuVectorErrors"]=report.Results.GetValueOrDefault("cpuVectorErrors")+vectorErrors;
        report.AssertCorrect(errors+floatErrors+integerErrors+fp64Errors+vectorErrors,first?.Describe(report)??"");
        var delta=Math.Max(Stopwatch.GetElapsedTime(st).TotalSeconds,.000001);
        report.Passes+=n*4;
        if(!matrix) {time+=delta;bytes+=n*4*blocks[0].Length;report.Results["benchBytes"]=bytes;report.Results["benchWorkSec"]=time;}
        return Math.Round(n*2/delta,2);
    }
    public void Finish() {
        if(time==0) throw new Stop("Нет измерений SHA-256.");
        bool checkedAny=false;
        foreach(var stage in CpuVectors.Available){
            if(requested!=null && requested!=stage)continue;
            if(report.Results[CpuVectors.Metric(stage)]==0)
                report.Miss($"{CpuVectors.Name(stage)} · недостаточно времени");
            else checkedAny=true;
        }
        // A custom run may not claim success based solely on SHA or matrices.
        // Preserve the original completion rules for unmodified site plans.
        if(!checkedAny && (report.Plan.Scenario||report.Plan.LocalTask=="cpu")){
            string name=requested is CpuStage chosen?CpuVectors.Name(chosen):"Авто";
            throw new Stop($"Профиль CPU «{name}» не выполнен. Для проверки не хватило времени.");
        }
        report.Results["sha256MiBs"]=Math.Round(bytes/time/1048576,2);
    }
}
