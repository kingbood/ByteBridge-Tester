using System.Runtime.Intrinsics;

namespace ByteBridge;

// One small matrix per worker, checked against an integer dot product. Signed
// 24-bit values divided by 2^12 give exact binary fractions. Even the sum of
// the absolute products is <= 24*2^46 before scaling, within FP64 precision.
// Therefore exact comparison works regardless of reduction order or FMA.
internal sealed class CpuMatrix {
    internal const int Side=24, Elements=Side*Side;
    const int Scale=1<<12;
    readonly double[] left=new double[Elements], right=new double[Elements], expected=new double[Elements];

    public CpuMatrix(int worker) {
        uint seed=unchecked(0x9e3779b9u*((uint)worker+1));
        static int Value(uint key)=>(int)(Patterns.Mix(key)>>8)-(1<<23);
        Span<int> a=stackalloc int[Elements], b=stackalloc int[Elements];
        for(int i=0;i<Elements;i++){
            a[i]=Value(seed^(uint)i);
            b[i]=Value(seed^(uint)(Elements+i));
            left[i]=(double)a[i]/Scale;
            right[i]=(double)b[i]/Scale;
        }
        for(int i=0;i<Side;i++)for(int j=0;j<Side;j++){
            long total=0;
            for(int k=0;k<Side;k++)total+=(long)a[i*Side+k]*b[k*Side+j];
            expected[i*Side+j]=(double)total/(Scale*Scale);
        }
    }

    // Rotate the reduction order each round. Keep both SIMD lanes active,
    // with an independent scalar reference. No wide AVX dependency.
    internal void Multiply(Span<double> output,int first) {
        if(output.Length!=Elements || (uint)first>=Side)throw new ArgumentOutOfRangeException();
        output.Clear();
        for(int k=first,step=0;step<Side;step++,k=k+1==Side?0:k+1) {
            var row=right.AsSpan(k*Side,Side);
            for(int i=0;i<Side;i++){
                var factor=Vector128.Create(left[i*Side+k]);
                var result=output.Slice(i*Side,Side);
                for(int j=0;j<Side;j+=2){
                    var acc=Vector128.LoadUnsafe(ref result[j]);
                    var values=Vector128.LoadUnsafe(ref row[j]);
                    (acc+factor*values).StoreUnsafe(ref result[j]);
                }
            }
        }
    }

    internal int FirstMismatch(ReadOnlySpan<double> output) {
        if(output.Length!=Elements)throw new ArgumentException("Неверная длина матрицы.");
        for(int i=0;i<Elements;i++)if(output[i]!=expected[i])return i;
        return -1;
    }

    public int Verify(long round) {
        Span<double> output=stackalloc double[Elements];
        Multiply(output,(int)(round%Side));
        return FirstMismatch(output);
    }
}

// Worker numbers refer to logical test assignments, not physical cores. The
// scheduler may migrate threads, and a mismatch alone cannot identify a core.
internal sealed record CpuFault(int Worker,int Element,string Test) {
    internal string Describe(Report report) {
        report.Results["cpuFaultWorker"]=Worker+1;
        report.Results["cpuFaultElement"]=Element+1;
        return $"CPU · {Test}, задание №{Worker+1}, элемент №{Element+1}. ";
    }
}
