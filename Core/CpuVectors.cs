using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ByteBridge;

internal enum CpuStage { Fpu, Sse2, Avx, Avx2, Avx512 }

// Shared by the local plan builder and the worker. Reject unknown keys:
// never silently replace a requested instruction set with automatic mode.
public static class CpuProfiles {
    public static int MaxThreads=>Math.Clamp(Environment.ProcessorCount,1,32);
    static CpuStage? Lookup(string key)=>key switch {
        "fpu"=>CpuStage.Fpu,
        "sse2"=>CpuStage.Sse2,
        "avx"=>CpuStage.Avx,
        "avx2"=>CpuStage.Avx2,
        "avx512"=>CpuStage.Avx512,
        _=>null
    };
    public static bool Supported(string? key)=>key is null or "auto" ||
        Lookup(key) is CpuStage stage && CpuVectors.Supported(stage);

    internal static CpuStage? Resolve(string? key) {
        if(key is null or "auto")return null;
        var stage=Lookup(key)??throw new Stop("Неизвестный профиль CPU. Выберите профиль из списка.");
        if(!CpuVectors.Supported(stage))
            throw new Stop($"Процессор или ОС не поддерживает {CpuVectors.Name(stage)}. Выберите другой профиль CPU.");
        return stage;
    }
}

// No native probing or forced ISA flags. IsSupported accounts for OS support
// for saving vector state as well as the actual or virtual CPU's capabilities.
internal static class CpuVectors {
    internal const int Outputs=256, Steps=1024;
    internal static readonly CpuStage[] Available=Enum.GetValues<CpuStage>().Where(Supported).ToArray();
    internal static bool Supported(CpuStage stage)=>stage switch {
        CpuStage.Fpu=>true,
        CpuStage.Sse2=>Sse2.IsSupported,
        CpuStage.Avx=>Avx.IsSupported,
        CpuStage.Avx2=>Avx2.IsSupported,
        CpuStage.Avx512=>Avx512F.IsSupported,
        _=>false
    };
    internal static string Metric(CpuStage stage)=>stage switch {
        CpuStage.Fpu=>"cpuFpuChecks",
        CpuStage.Sse2=>"cpuSse2Checks",
        CpuStage.Avx=>"cpuAvxChecks",
        CpuStage.Avx2=>"cpuAvx2Checks",
        CpuStage.Avx512=>"cpuAvx512Checks",
        _=>throw new ArgumentOutOfRangeException(nameof(stage))
    };
    internal static string Name(CpuStage stage)=>stage switch {
        CpuStage.Fpu=>"FPU (FP64)",
        CpuStage.Sse2=>"SSE2",
        CpuStage.Avx=>"AVX",
        CpuStage.Avx2=>"AVX2",
        CpuStage.Avx512=>"AVX-512F",
        _=>throw new ArgumentOutOfRangeException(nameof(stage))
    };

    // A fixed profile replaces only the four-second rotation. Never extend
    // the stress interval or lower the reserve to make up skipped batches.
    internal static CpuStage? Select(double t,double benchStart,double margin,CpuStage? requested=null) {
        if(t<30 || t>=benchStart)return null;
        var stage=requested??Available[(int)((t-30)/4)%Available.Length];
        double reserve=stage switch {CpuStage.Avx512=>16,CpuStage.Fpu=>8,_=>12};
        return margin>=reserve?stage:null;
    }

    // |x_j| = |start + j*step| <= 786432. Products and sums
    // of squares are < 2^50. Scaling by powers of two is exact in binary64.
    // AVX2 intentionally wraps each product and accumulator modulo 2^32.
    static (int start,int step) Input(uint seed,int i) {
        uint bits=Patterns.Mix(unchecked(seed*0x9e3779b9u+(uint)i));
        int start=(int)(bits&0x3ffff)+1,step=(int)((bits>>18)&511)+1;
        // Signed data with zero crossings exercise opposite signs and carries.
        return ((bits&0x80000000)==0?start:-start,(bits&0x40000000)==0?step:-step);
    }
    const double Unit=1d/4096;
    static double Expected(CpuStage stage,uint seed,int i) {
        (long a,long d)=Input(seed,i);
        const long n=Steps,sum=n*(n+1)/2,squares=n*(n+1)*(2*n+1)/6;
        if(stage==CpuStage.Fpu)return (n*a+sum*d)*(1d/(1<<(int)(seed&7)));
        long value=n*a*a+2*a*d*sum+d*d*squares;
        return stage==CpuStage.Avx2?unchecked((uint)value):value*Unit*Unit;
    }

    // Check an independent linear accumulation as well as the quadratic
    // result. A sign error in a source lane can disappear when squaring.
    static long Linear(uint seed,int i){
        (long a,long d)=Input(seed,i);
        return Steps*a+(long)Steps*(Steps+1)/2*d;
    }

    internal static int FirstMismatch(CpuStage stage,uint seed,ReadOnlySpan<double> actual) {
        if(actual.Length!=Outputs)throw new ArgumentException(nameof(actual));
        for(int i=0;i<actual.Length;i++)
            if(actual[i]!=Expected(stage,seed,i))return i;
        return -1;
    }
    internal static int Verify(CpuStage stage,uint seed) {
        Span<double> result=stackalloc double[Outputs];
        Compute(stage,seed,result);
        return FirstMismatch(stage,seed,result);
    }
    internal static void Compute(CpuStage stage,uint seed,Span<double> result) {
        if(!Supported(stage))throw new PlatformNotSupportedException();
        if(result.Length!=Outputs)throw new ArgumentException(nameof(result));
        if(stage==CpuStage.Fpu){
            double divisor=1<<(int)(seed&7);
            for(int i=0;i<Outputs;i++){
                var (a,d)=Input(seed,i);
                // Change the exponent range without rounding the integer
                // oracle. Even the square stays normal unless x is zero.
                double scale=Math.ScaleB(1d,(((int)(seed&7)+i)%7-3)*128);
                double x=a*scale,delta=d*scale,total=0,denominator=divisor*scale;
                for(int j=0;j<Steps;j++){
                    x+=delta;
                    total+=Math.CopySign(Math.Sqrt(x*x),x)/denominator;
                }
                result[i]=total;
            }
        }else if(stage==CpuStage.Avx2){
            Span<uint> a=stackalloc uint[8],d=stackalloc uint[8];
            for(int i=0;i<Outputs;i+=8){
                for(int k=0;k<8;k++){
                    var (start,stride)=Input(seed,i+k);
                    a[k]=unchecked((uint)start);d[k]=unchecked((uint)stride);
                }
                var x=Vector256.LoadUnsafe(ref a[0]);
                var step=Vector256.LoadUnsafe(ref d[0]);
                var sum=Vector256<uint>.Zero;
                var linear=Vector256<uint>.Zero;
                for(int j=0;j<Steps;j++){
                    x=Avx2.Add(x,step);
                    sum=Avx2.Add(sum,Avx2.MultiplyLow(x,x));
                    linear=Avx2.Add(linear,x);
                }
                for(int k=0;k<8;k++)result[i+k]=linear.GetElement(k)==unchecked((uint)Linear(seed,i+k))
                    ?sum.GetElement(k):double.NaN;
            }
        }else{
            int width=stage==CpuStage.Sse2?2:stage==CpuStage.Avx?4:8;
            Span<double> a=stackalloc double[8],d=stackalloc double[8],sums=stackalloc double[8];
            for(int i=0;i<Outputs;i+=width){
                for(int k=0;k<width;k++){
                    var (start,stride)=Input(seed,i+k);
                    a[k]=start*Unit;d[k]=stride*Unit;
                }
                if(stage==CpuStage.Sse2){
                    var x=Vector128.LoadUnsafe(ref a[0]);
                    var step=Vector128.LoadUnsafe(ref d[0]);
                    var sum=Vector128<double>.Zero;
                    var linear=Vector128<double>.Zero;
                    for(int j=0;j<Steps;j++){
                        x=Sse2.Add(x,step);
                        sum=Sse2.Add(sum,Sse2.Multiply(x,x));
                        linear=Sse2.Add(linear,x);
                    }
                    sum.StoreUnsafe(ref result[i]);
                    linear.StoreUnsafe(ref sums[0]);
                }else if(stage==CpuStage.Avx){
                    var x=Vector256.LoadUnsafe(ref a[0]);
                    var step=Vector256.LoadUnsafe(ref d[0]);
                    var sum=Vector256<double>.Zero;
                    var linear=Vector256<double>.Zero;
                    for(int j=0;j<Steps;j++){
                        x=Avx.Add(x,step);
                        sum=Avx.Add(sum,Avx.Multiply(x,x));
                        linear=Avx.Add(linear,x);
                    }
                    sum.StoreUnsafe(ref result[i]);
                    linear.StoreUnsafe(ref sums[0]);
                }else{
                    var x=Vector512.LoadUnsafe(ref a[0]);
                    var step=Vector512.LoadUnsafe(ref d[0]);
                    var sum=Vector512<double>.Zero;
                    var linear=Vector512<double>.Zero;
                    for(int j=0;j<Steps;j++){
                        x=Avx512F.Add(x,step);
                        sum=Avx512F.Add(sum,Avx512F.Multiply(x,x));
                        linear=Avx512F.Add(linear,x);
                    }
                    sum.StoreUnsafe(ref result[i]);
                    linear.StoreUnsafe(ref sums[0]);
                }
                for(int k=0;k<width;k++)
                    if(sums[k]!=Linear(seed,i+k)*Unit)result[i+k]=double.NaN;
            }
        }
    }
}
