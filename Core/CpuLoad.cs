using System.Diagnostics;
using System.Security.Cryptography;

namespace ByteBridge;

// Isolated load modes share the ordinary sensor loop; no independently
// running load thread can keep working when the scheduler pauses.
internal sealed class CpuLoad {
    readonly Report report;
    readonly string mode;
    readonly CpuConcurrency concurrency=new();
    readonly int count;
    readonly ParallelOptions options;
    readonly CpuMatrix[] matrix;
    readonly byte[][] data,hash;
    long bytes;
    double benchTime;
    public CpuLoad(Report report){
        this.report=report;
        var p=report.Plan;
        if(!p.Valid()||p.LocalTask!="cpu"||p.CpuWork is not ("variable" or "maximum" or "benchmark"))
            throw new Stop("Недоступный профиль CPU.");
        mode=p.CpuWork;
        count=p.CpuThreads>0?p.CpuThreads:CpuProfiles.MaxThreads;
        report.Results["workers"]=count;
        options=new(){MaxDegreeOfParallelism=count};
        matrix=mode!="benchmark"?Enumerable.Range(0,count).Select(i=>new CpuMatrix(i)).ToArray():[];
        data=mode=="benchmark"?Enumerable.Range(0,count).Select(Patterns.Block).ToArray():[];
        hash=data.Select(block=>SHA256.HashData(block)).ToArray();
    }
    internal static bool Low(double t)=>t%10<3;
    internal static double Margin(Report report,double t){
        if(!double.IsFinite(t)||report.Samples.Count==0||!report.Results.TryGetValue("stopC",out double limit)||!double.IsFinite(limit))
            throw new Stop("Нет данных температурной защиты CPU.",protection:true);
        var s=report.Samples[^1];
        if(!double.IsFinite(s.Sec)||t-s.Sec is < -.001 or >2.5)throw new Stop("Нет свежей температуры CPU.",protection:true);
        limit=Math.Min(limit,Guard.Limit("cpu"));
        Guard.Check(s,limit);
        return limit-s.Temp!.Value;
    }
    public double? Step(double t){
        Margin(report,t);
        bool low=mode=="variable"&&Low(t),benchmark=mode=="benchmark";
        int n=low?Math.Max(1,count/4):count;
        CpuStage? vector=benchmark||low?null:CpuVectors.Select(t,double.MaxValue);
        CpuFault? first=null;
        long batch=report.Passes;
        long start=Stopwatch.GetTimestamp();
        Parallel.For(0,n,options,i=>{
            using var running=concurrency.Enter();
            void Fail(string op,int at)=>Interlocked.CompareExchange(ref first,new CpuFault(i,at,op),null);
            if(benchmark){
                Span<byte> digest=stackalloc byte[32];
                for(int j=0;j<4;j++){
                    SHA256.HashData(data[i],digest);
                    if(!digest.SequenceEqual(hash[i])){Fail("SHA-256",j);return;}
                }
                return;
            }
            long seed=batch*count+i;
            for(int j=0;j<4096;j++){
                if(!CpuIntegers.Verify(unchecked((ulong)(seed*4096+j)))){Fail("целые числа",j);return;}
            }
            int bad=matrix[i].Verify(seed);
            if(bad>=0){Fail("FP64",bad);return;}
            if(vector.HasValue){
                bad=CpuVectors.Verify(vector.Value,unchecked((uint)seed));
                if(bad>=0)Fail(CpuVectors.Name(vector.Value),bad);
            }
        });
        double elapsed=Math.Max(.000001,Stopwatch.GetElapsedTime(start).TotalSeconds);
        var x=report.Results;
        concurrency.Publish(x);
        string errorKey=benchmark?"shaErrors":"cpuFocusedErrors";
        x[errorKey]=x.GetValueOrDefault(errorKey)+(first==null?0:1);
        if(first!=null)report.AssertCorrect(1,first.Describe(report));
        report.Passes++;
        if(benchmark){
            bytes+=4L*n*data[0].Length;
            benchTime+=elapsed;
            x["benchBytes"]=bytes;
            x["benchWorkSec"]=benchTime;
            return x["sha256MiBs"]=Math.Round(bytes/benchTime/1048576,2);
        }
        void Add(string name,int delta)=>x[name]=x.GetValueOrDefault(name)+delta;
        Add(low?"cpuLowBatches":"cpuHighBatches",1);
        Add("cpuIntegerChecks",n*4096);
        Add("cpuFp64Checks",n*CpuMatrix.Elements);
        if(vector.HasValue)Add(CpuVectors.Metric(vector.Value),n*CpuVectors.Outputs);
        return null;
    }
    public void Finish(){
        var v=report.Results;
        if(report.Passes==0||mode=="variable"&&(v.GetValueOrDefault("cpuLowBatches")==0||v.GetValueOrDefault("cpuHighBatches")==0))
            throw new Stop("Недостаточно данных для выбранного режима нагрузки CPU.");
    }
}
