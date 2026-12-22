using ByteBridge;
using System.Buffers.Binary;
using System.Runtime.Intrinsics.X86;

internal static class CpuKernelTests {
    public static void Run(){
        int checks=0;
        void Require(bool good,string description){
            if(!good)throw new InvalidOperationException("CPU kernel: "+description);
            checks++;
        }
        void Reject(Action action){
            try {action();throw new InvalidOperationException("Unusable cache plan accepted");}
            catch(Stop){checks++;}
        }

        // Check a few lanes by explicitly iterating signed integer terms.
        // This oracle uses neither the closed form nor the SIMD implementation.
        static double Reference(CpuStage stage,uint seed,int lane){
            uint bits=Patterns.Mix(unchecked(seed*0x9e3779b9u+(uint)lane));
            long a=1+(bits&0x3ffff),d=1+((bits>>18)&511);
            if((bits>>31)!=0)a=-a;
            if(((bits>>30)&1)!=0)d=-d;
            long total=0;
            for(int step=1;step<=CpuVectors.Steps;step++){
                long x=a+step*d;
                total+=stage==CpuStage.Fpu?x:x*x;
            }
            return stage switch {
                CpuStage.Fpu=>Math.ScaleB(total,-(int)(seed&7)),
                CpuStage.Avx2=>unchecked((uint)total),
                _=>Math.ScaleB(total,-24)
            };
        }
        Require(CpuProfiles.Supported("sse2")==Sse2.IsSupported,"SSE2 gate");
        Require(CpuVectors.Metric(CpuStage.Sse2)=="cpuSse2Checks","SSE2 counter");
        Require(!CpuProfiles.Supported("SSE2")&&!CpuProfiles.Supported("sse"),"strict ISA keys");
        if(Sse2.IsSupported)Require(CpuProfiles.Resolve("sse2")==CpuStage.Sse2,"manual SSE2");
        else Reject(()=>CpuProfiles.Resolve("sse2"));
        double[] output=new double[CpuVectors.Outputs];
        foreach(var stage in CpuVectors.Available){
            foreach(uint seed in new[]{0u,11u,0xbadf00du,uint.MaxValue}){
                CpuVectors.Compute(stage,seed,output);
                for(int lane=0;lane<output.Length;lane+=17)
                    Require(output[lane]==Reference(stage,seed,lane),"signed recurrence "+stage);
                Require(CpuVectors.FirstMismatch(stage,seed,output)==-1,"linear and quadratic sums");
                output[^1]=double.NaN;
                Require(CpuVectors.FirstMismatch(stage,seed,output)==output.Length-1,"last lane fault");
            }
        }
        var matrix=new CpuMatrix(19);
        double[] expected=new double[CpuMatrix.Elements],actual=new double[CpuMatrix.Elements];
        matrix.Multiply(expected,0);
        for(int i=1;i<CpuMatrix.Side;i++){
            matrix.Multiply(actual,i);
            Require(matrix.FirstMismatch(actual)<0&&actual.SequenceEqual(expected),"matrix exponent invariance");
        }

        foreach(ulong value in new[]{0ul,1ul,31ul,1ul<<32,1ul<<63,ulong.MaxValue}){
            Require(CpuIntegers.Verify(value),"integer carry and quotient");
            foreach(ulong divisor in new[]{1ul,2ul,3ul,1ul<<32,ulong.MaxValue}){
                ulong q=value/divisor,r=value%divisor;
                Require(CpuIntegers.DivisionMatches(value,divisor,q,r),"valid quotient");
                Require(!CpuIntegers.DivisionMatches(value,divisor,q^1,r),"wrong quotient");
                Require(!CpuIntegers.DivisionMatches(value,divisor,q,r^1),"wrong remainder");
            }
        }
        Require(!CpuIntegers.DivisionMatches(0,0,0,0),"zero denominator");
        Require(!CpuIntegers.DivisionMatches(0,2,1ul<<63,0),"wrapped quotient");
        Require(!CpuIntegers.DivisionMatches(4,2,1,2),"noncanonical remainder");

        static byte[] Row(byte level,int type,int kib,int line,ulong mask,ulong other=0){
            var row=new byte[other==0?56:72];
            BinaryPrimitives.WriteInt32LittleEndian(row,2);
            BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(4),row.Length);
            row[8]=level;
            BinaryPrimitives.WriteUInt16LittleEndian(row.AsSpan(10),(ushort)line);
            BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(12),kib*1024);
            BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(16),type);
            BinaryPrimitives.WriteUInt64LittleEndian(row.AsSpan(40),mask);
            if(other!=0){
                row[38]=2;
                BinaryPrimitives.WriteUInt64LittleEndian(row.AsSpan(56),other);
                row[64]=1;
            }
            return row;
        }
        // Old-style single masks, mixed core sizes, ignored instruction
        // cache, and one shared L3 spanning two Windows processor groups.
        byte[] raw=[..Row(1,1,16,64,3),..Row(1,2,48,64,3),..Row(1,2,32,64,4),
            ..Row(2,0,256,64,3),..Row(3,0,3072,64,3,3)];
        var info=CpuCache.Parse(raw);
        Require(info==new CpuCacheInfo(32,256,3072,64,2,2,4),"cache topology");
        Require(CpuCache.Plan(info,1,1,256).KiBPerWorker==24,"private L1");
        Require(CpuCache.Plan(info,2,4,256).KiBPerWorker==96,"shared L2");
        var l3=CpuCache.Plan(info,3,4,256);
        Require(l3.KiBPerWorker==576&&l3.TotalKiB==2304&&!l3.Limited,"shared L3");
        var small=CpuCache.Plan(info,3,4,1);
        Require(small.Limited&&small.TotalKiB==1024,"memory budget");
        var huge=CpuCache.Plan(info with{L3KiB=1024*1024},3,32,int.MaxValue);
        Require(huge.Limited&&huge.TotalKiB==128*1024,"bounded aggregate");
        Reject(()=>CpuCache.Plan(info,0,1,256));
        Reject(()=>CpuCache.Plan(info,2,0,256));
        Reject(()=>CpuCache.Plan(info,1,33,256));
        Reject(()=>CpuCache.Plan(info,1,1,0));
        Reject(()=>CpuCache.Plan(CpuCache.Parse(raw.AsSpan(0,raw.Length-1)),1,1,256));
        Reject(()=>CpuCache.Plan(CpuCache.Parse(Row(1,2,32,48,3)),1,1,256));
        Reject(()=>CpuCache.Plan(CpuCache.Parse(Row(1,2,32,64,0)),1,1,256));
        Reject(()=>CpuCache.Plan(CpuCache.Parse(Row(1,1,32,64,3)),1,1,256));
        raw[38]=2;
        Reject(()=>CpuCache.Plan(CpuCache.Parse(raw),1,1,256));
        foreach(bool steady in new[]{false,true})foreach(int length in new[]{1,16,33,256,1023,16384}){
            uint[] guard=new uint[length+2];
            guard[0]=guard[^1]=0x1234;
            var data=guard.AsSpan(1,length);
            for(uint gen=0;gen<4;gen++){
                Require(CpuCache.Exchange(data,113,gen,steady,64)==-1,"bounded cache exchange");
                bool valid=true;
                for(int i=0;i<length;i++)valid&=data[i]==Patterns.Mix((uint)(113+i)^(steady?0:gen));
                Require(valid&&guard[0]==0x1234&&guard[^1]==0x1234,"all words and guards");
            }
            data[^1]^=1;
            Require(CpuCache.Exchange(data,113,4,steady,64)==length-1,"partial final cache line");
        }
        int levels=0;
        var local=CpuCache.Detect();
        foreach(var (level,kib) in new[]{(1,local.L1KiB),(2,local.L2KiB),(3,local.L3KiB)}){
            if(kib>0){Require(CpuCache.Plan(level,1,64).TotalKiB>0,"runtime cache");levels++;}
            else Reject(()=>CpuCache.Plan(level,1,64));
        }
        Console.WriteLine($"{checks} CPU arithmetic and cache checks passed ({levels} cache levels reported)");
    }
}
