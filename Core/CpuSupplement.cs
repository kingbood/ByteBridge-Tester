namespace ByteBridge;

// Scheduled between ordinary arithmetic batches, inside the existing
// pre-benchmark interval. Extra work never earns SHA bytes or arithmetic passes.
internal sealed class CpuSupplement : IDisposable {
    readonly Report report;
    readonly CpuTopology cores;
    readonly Func<(long physical,long commit)> available;
    readonly List<Area> areas=[];
    readonly ParallelOptions parallel;
    int area,tick;
    bool firstSweep=true;
    double nextMemory;
    readonly int n;
    internal static bool Enabled(Plan p)=>p.Kind=="cpu"&&p.CpuWork==null&&
        (p.Level>0||p.LocalTask=="cpu"&&p.CpuProfile=="auto")&&!p.Scenario;
    // Keep repeated transitions in the first minute, then a short low-load
    // window each minute. Never boost an existing thermal/power budget.
    internal static bool Low(double t,double total)=>t<total*.8&&(t<60?CpuLoad.Low(t):t%60<3);

    internal CpuSupplement(Report report,Func<(long physical,long commit)> available){
        this.report=report;
        this.available=available;
        var x=report.Results;
        n=(int)x["workers"];
        parallel=new(){MaxDegreeOfParallelism=n};
        x["cpuEngine"]=2;
        x.TryAdd("cpuLowBatches",0);
        x.TryAdd("cpuHighBatches",0);
        // A resumed final benchmark has no new memory window. Keep completed
        // sweeps from the same signed job, never inherit an unfinished write.
        if(report.Resume!=null&&report.Resume.Seconds>=report.Plan.Seconds*.8-10&&
           x.GetValueOrDefault("cpuMixedChecks")>0&&x.GetValueOrDefault("cpuMixedMiB")>0&&
           Enumerable.Range(1,3).All(i=>!x.ContainsKey($"cpuCacheL{i}KiB")||
             x.GetValueOrDefault($"cpuCacheL{i}Checks")>0)){
            cores=new(report);
            return;
        }
        x["cpuMixedChecks"]=x["cpuMixedMiB"]=0;
        for(int i=1;i<=3;i++)x[$"cpuCacheL{i}Checks"]=0;
        var free=available();
        GpuMemoryBudget.Check(free.physical,free.commit);
        if(Math.Min(free.physical,free.commit)>=GpuMemoryBudget.StartMiB){
            int budget=Math.Min(64,Engine.MixedCpuBuffer(free.physical,free.commit));
            for(int i=1;i<=3;i++){
                try{
                    var plan=CpuCache.Plan(i,n,budget/8);
                    areas.Add(new(i,n,plan.KiBPerWorker*256,plan.LineBytes));
                    x[$"cpuCacheL{i}KiB"]=plan.TotalKiB;
                }catch(Stop e)when(!e.Fault&&!e.Protection){report.Miss(e.Message);}
            }
            // Keep each lane disjoint; report the exact size after rounding to lanes.
            int words=budget/2*262144/n/16384*16384;
            areas.Add(new(0,n,words,64));
            x["cpuMixedMiB"]=words*n/262144d;
        }else report.Miss("Для одновременной нагрузки CPU с ОЗУ и кэшем недостаточно свободной памяти.");
        cores=new(report);
    }

    internal bool TryStep(double t){
        CpuLoad.Margin(report,t);
        // Keep returning to the outer scheduler after every bounded slice.
        tick++;
        if(!cores.Exhausted&&tick%2==1){
            cores.Step();
            return true;
        }
        if(t>=report.Plan.Seconds*.8||areas.Count==0||tick%(firstSweep?2:4)!=0)return false;
        if(t>=nextMemory){
            var space=available();
            GpuMemoryBudget.Observe(report,space.physical,space.commit);
            nextMemory=t+.2;
        }
        // A small L1 buffer must not receive thirty repeats while the larger
        // mixed buffer is still being written for the first time.
        if(firstSweep){
            int left=areas.Count;
            while(left>0&&report.Results[areas[area].Key]>0){
                area=(area+1)%areas.Count;
                left--;
            }
            if(left==0)firstSweep=false;
        }
        var a=areas[area];
        area=(area+1)%areas.Count;
        a.Step(report,parallel);
        return true;
    }
    internal void Record(double t){
        if(t<report.Plan.Seconds*.8)
            report.Results[Low(t,report.Plan.Seconds)?"cpuLowBatches":"cpuHighBatches"]++;
    }
    internal void Finish(){
        cores.Finish(required:false);
        var x=report.Results;
        if(x["cpuLowBatches"]<=0||x["cpuHighBatches"]<=0)
            throw new Stop("Не подтверждена смена нагрузки процессора.");
        if(x.GetValueOrDefault("cpuMixedMiB")>0&&x.GetValueOrDefault("cpuMixedChecks")<=0)
            throw new Stop("Не завершилась сверка данных при совместной нагрузке процессора и памяти.");
        foreach(var a in areas)if(x[a.Key]<=0)
            throw new Stop("Не завершилась сверка данных при совместной нагрузке процессора и памяти.");
    }
    public void Dispose()=>cores.Dispose();

    sealed class Area(int level,int n,int words,int lineBytes) {
        readonly uint[] data=GC.AllocateUninitializedArray<uint>(n*words);
        int position;
        uint generation;
        public string Key{get;}=level==0?"cpuMixedChecks":$"cpuCacheL{level}Checks";
        public void Step(Report report,ParallelOptions options){
            int length=Math.Min(level==0?262144/n:16384,words-position);
            CpuFault? first=null;
            Parallel.For(0,n,options,i=>{
                int start=i*words+position;
                var slice=data.AsSpan(start,length);
                int bad=level==0?FocusedCpu.Exchange(slice,start,generation,false):
                    CpuCache.Exchange(slice,start,generation,false,lineBytes);
                if(bad>=0)Interlocked.CompareExchange(ref first,new CpuFault(i,start+bad,
                    level==0?"CPU + ОЗУ":$"кэш L{level}"),null);
                if(level==0)for(int j=0;j<1024;j++){
                    if(!CpuIntegers.Verify(((ulong)generation<<32)+(uint)(start+j))){
                        Interlocked.CompareExchange(ref first,new CpuFault(i,j,"целые числа + ОЗУ"),null);
                        return;
                    }
                }
            });
            if(first!=null)report.AssertCorrect(1,first.Describe(report));
            position+=length;
            if(position<words)return;
            position=0;
            report.Results[Key]=generation++;
        }
    }
}
