namespace ByteBridge;

// Isolated desktop workloads keep Engine.Run's sampling, duty and cancellation.
// Each parallel lane owns its own disjoint range, not a particular physical core.
internal sealed class FocusedCpu {
    readonly Report report;
    readonly string mode;
    readonly int n;
    readonly ParallelOptions parallel;
    readonly CpuMatrix[] matrices;
    readonly float[] reference=Patterns.Reference(0);
    readonly Func<(long physical,long commit)> available;
    readonly uint[] words;
    readonly int chunk,perWorkerWords,lineBytes=64;
    readonly CpuConcurrency concurrency=new();
    int position;
    long rounds;
    double nextSpace;
    public FocusedCpu(Report r,Func<(long physical,long commit)> free){
        report=r;
        var p=r.Plan;
        if(!p.Valid()||p.LocalTask!="cpu"||p.CpuWork==null||r.Resume!=null)
            throw new Stop("Недоступный режим проверки процессора.");
        mode=p.CpuWork;
        available=free;
        n=p.CpuThreads>0?p.CpuThreads:CpuProfiles.MaxThreads;
        parallel=new ParallelOptions{MaxDegreeOfParallelism=n};
        r.Results["workers"]=n;
        matrices=mode=="fpu"?Enumerable.Range(0,n).Select(i=>new CpuMatrix(i)).ToArray():[];
        int count=0;
        if(mode is "cache" or "memory"){
            var before=free();
            int safe=Engine.MixedCpuBuffer(before.physical,before.commit);
            if(mode=="memory"){
                int actual=Math.Min(safe,p.RamMiB);
                count=actual*262144;
                r.Results["ramRequestedMiB"]=p.RamMiB;
                r.Results["bufferMiB"]=actual;
            }else{
                int kib=p.CacheKiB;
                if(p.CacheLevel!=0){
                    var target=CpuCache.Plan(p.CacheLevel,n,safe);
                    kib=target.KiBPerWorker;
                    lineBytes=target.LineBytes;
                    r.Results["cpuCacheLevel"]=target.Level;
                    r.Results["cpuCacheDetectedKiB"]=target.DetectedKiB;
                    r.Results["cpuCacheLimited"]=target.Limited?1:0;
                }
                perWorkerWords=kib*256;
                count=perWorkerWords*n;
                if(count>safe*262144)throw new Stop("Для выбранного объёма кэша не хватает ОЗУ. Уменьшите число потоков или блок.");
                r.Results["cacheKiBPerWorker"]=kib;
            }
        }
        words=GC.AllocateUninitializedArray<uint>(count);
        chunk=mode=="cache"?Math.Min(perWorkerWords,16384):16384;
    }

    // Visit every word once, alternating ascending and descending order.
    // Rotating the address salt changes the contents without a second copy.
    internal static int Exchange(Span<uint> data,int start,uint generation,bool fixedData){
        uint prior=fixedData?0:generation-1, next=fixedData?0:generation;
        for(int i=0;i<data.Length;i++){
            int at=(generation&1)==0?i:data.Length-1-i;
            uint address=(uint)(start+at);
            if(generation>0&&data[at]!=Patterns.Mix(address^prior))return at;
            data[at]=Patterns.Mix(address^next);
        }
        return -1;
    }
    public double? Step(double t){
        if(!double.IsFinite(t)||report.Samples.Count==0||!report.Results.TryGetValue("stopC",out var limit)||!double.IsFinite(limit))
            throw new Stop("Нет данных температурной защиты CPU.",protection:true);
        var sample=report.Samples[^1];
        if(t-sample.Sec is < -.001 or >2.5)throw new Stop("Нет свежей температуры CPU.",protection:true);
        Guard.Check(sample,Math.Min(limit,Guard.Limit("cpu")));
        if(words.Length>0&&t>=nextSpace){
            var space=available();
            GpuMemoryBudget.Observe(report,space.physical,space.commit);
            nextSpace=t+.2;
        }
        int lanes=mode!="memory"?n:Math.Min(n,(words.Length-position+chunk-1)/chunk);
        long batch=report.Passes;
        bool steady=report.Plan.Steady;
        CpuFault? first=null;
        Parallel.For(0,lanes,parallel,i=>{
            using var running=concurrency.Enter();
            void Fail(string name,int at)=>Interlocked.CompareExchange(ref first,new CpuFault(i,at,name),null);
            ulong seed=(ulong)((steady?0:batch)*n+i);
            if(mode is "integer" or "memory"){
                int iterations=mode=="integer"?32768:1024;
                for(int k=0;k<iterations;k++){
                    if(!CpuIntegers.Verify(unchecked(seed*32768+(uint)k))){Fail("целые числа",k);return;}
                }
            }
            if(mode=="fpu"){
                for(int k=0;k<256;k++){
                    int x=(int)((seed+(uint)k)&255);
                    float v=1+x/1024f;
                    for(int j=0;j<256;j++)v=MathF.FusedMultiplyAdd(v,1.0009765625f,0.0009765625f);
                    if(v!=reference[x]){Fail("FP32",k);return;}
                }
                int bad=matrices[i].Verify(steady?0:batch);
                if(bad>=0){Fail("матрица FP64",bad);return;}
            }
            if(words.Length!=0){
                int start=mode=="cache"?i*perWorkerWords+position:position+i*chunk;
                int length=Math.Min(chunk,mode=="cache"?perWorkerWords-position:words.Length-start);
                int bad=mode=="cache"?CpuCache.Exchange(words.AsSpan(start,length),start,(uint)rounds,steady,lineBytes):
                    Exchange(words.AsSpan(start,length),start,(uint)rounds,steady);
                if(bad>=0)Fail("сверка буфера",start+bad);
            }
        });
        var x=report.Results;
        concurrency.Publish(x);
        if(first!=null){
            x["cpuFocusedErrors"]=x.GetValueOrDefault("cpuFocusedErrors")+1;
            report.AssertCorrect(1,first.Describe(report));
        }
        x.TryAdd("cpuFocusedErrors",0);
        report.Passes++;
        if(mode is "integer" or "memory")x["cpuIntegerChecks"]=x.GetValueOrDefault("cpuIntegerChecks")+(mode=="integer"?32768:1024)*lanes;
        if(mode=="fpu"){
            x["cpuFloatChecks"]=report.Passes*256*n;
            x["cpuFp64Checks"]=report.Passes*CpuMatrix.Elements*n;
        }
        if(words.Length!=0){
            position+=mode=="cache"?chunk:chunk*lanes;
            if(position>=(mode=="cache"?perWorkerWords:words.Length)){
                position=0;
                // The first pass only writes. Never count it as evidence.
                x["cpuBufferSweeps"]=rounds++;
                x["cpuBufferCheckedMiB"]=rounds>1?words.Length/262144d:0;
                if(report.Plan.CacheLevel>0)x[$"cpuCacheL{report.Plan.CacheLevel}Checks"]=rounds-1;
                if(mode=="memory"){
                    x["cpuMixedMiB"]=x["bufferMiB"];
                    x["cpuMixedChecks"]=rounds-1;
                }
            }
        }
        return null;
    }
    public void Finish(){
        if(report.Passes==0||words.Length>0&&rounds<2)
            throw new Stop("Времени не хватило для полной сверки. Увеличьте длительность или уменьшите размер буфера.");
    }
}
