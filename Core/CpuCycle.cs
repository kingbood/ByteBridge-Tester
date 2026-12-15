using System.Diagnostics;
using System.Security.Cryptography;

namespace ByteBridge;

// One bounded, verified batch at a time. Engine.Run owns all scheduling,
// sensor polling, heat limits and cooling between batches.
internal sealed class CpuCycle {
    readonly Report report;
    readonly int n;
    readonly byte[][] blocks, hashes;
    readonly CpuMatrix[] matrices;
    readonly float[] expected;
    readonly double benchStart;
    long fp64Checks,bytes;
    double time;

    public CpuCycle(Report report) {
        this.report=report;
        benchStart=report.Plan.Seconds*.8;
        n=Math.Clamp(Environment.ProcessorCount-1,1,32);
        blocks=Enumerable.Range(0,n).Select(Patterns.Block).ToArray();
        hashes=blocks.Select(b=>SHA256.HashData(b)).ToArray();
        matrices=Enumerable.Range(0,n).Select(i=>new CpuMatrix(i)).ToArray();
        // Independent double reference for binary32 results, generated once.
        expected=Patterns.Reference(0);
        report.Results["workers"]=n;
    }
    public string Phase(double t)=>t<30?"ramp":t<benchStart?"stress":"bench";
    public double? Step(double t) {
        int errors=0,floatErrors=0,integerErrors=0,fp64Errors=0,fp64Skipped=0;
        // Keep the final SHA throughput measurement comparable to older runs.
        bool matrix=t<benchStart;
        CpuFault? first=null;
        void Fault(int worker,int element,string test)=>Interlocked.CompareExchange(ref first,new CpuFault(worker,element,test),null);
        var st=Stopwatch.GetTimestamp();
        Parallel.For(0,n,new ParallelOptions{MaxDegreeOfParallelism=n},i=>{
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
            Span<byte> digest=stackalloc byte[32];
            for(int j=0;j<4;j++) {
                SHA256.HashData(blocks[i],digest);
                if(!digest.SequenceEqual(hashes[i])){
                    Interlocked.Increment(ref errors);
                    Fault(i,j,"SHA-256");
                }
            }
        });
        report.Results["shaErrors"]=errors;
        report.Results["cpuFloatErrors"]=floatErrors;
        report.Results["cpuFloatChecks"]=(report.Passes/4+n)*64;
        report.Results["cpuIntegerChecks"]=(report.Passes/4+n)*64;
        report.Results["cpuIntegerErrors"]=integerErrors;
        if(matrix)fp64Checks+=n*CpuMatrix.Elements-fp64Skipped;
        report.Results["cpuFp64Checks"]=fp64Checks;
        report.Results["cpuFp64Errors"]=fp64Errors;
        report.AssertCorrect(errors+floatErrors+integerErrors+fp64Errors,first?.Describe(report)??"");
        var delta=Math.Max(Stopwatch.GetElapsedTime(st).TotalSeconds,.000001);
        report.Passes+=n*4;
        if(!matrix) {time+=delta;bytes+=n*4*blocks[0].Length;}
        return Math.Round(n*2/delta,2);
    }
    public void Finish() {
        if(time==0) throw new Stop("Нет измерений SHA-256.");
        report.Results["sha256MiBs"]=Math.Round(bytes/time/1048576,2);
    }
}
