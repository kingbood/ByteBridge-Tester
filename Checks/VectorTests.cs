using ByteBridge;
using System.Runtime.Intrinsics.X86;

static class VectorTests {
    public static void Run() {
        int count=0;
        void Require(bool good,string description) {
            if(!good)throw new InvalidOperationException(description);
            count++;
        }
        void Protected(Action step) {
            try { step(); throw new InvalidOperationException("CPU load without a usable sensor"); }
            catch(Stop e) when(e.Protection){count++;}
        }
        Require(CpuVectors.Supported(CpuStage.Fpu)&&
            CpuVectors.Supported(CpuStage.Avx)==Avx.IsSupported&&
            CpuVectors.Supported(CpuStage.Avx2)==Avx2.IsSupported&&
            CpuVectors.Supported(CpuStage.Avx512)==Avx512F.IsSupported,"runtime ISA gates");

        double[] output=new double[CpuVectors.Outputs];
        foreach(var stage in Enum.GetValues<CpuStage>()){
            if(!CpuVectors.Supported(stage)){
                try {
                    CpuVectors.Compute(stage,0,output);
                    throw new InvalidOperationException("Unsupported instruction set was scheduled");
                }catch(PlatformNotSupportedException){count++;}
                continue;
            }
            foreach(uint seed in new[]{0u,17u,0xa5a5a5a5u,uint.MaxValue}){
                CpuVectors.Compute(stage,seed,output);
                Require(CpuVectors.FirstMismatch(stage,seed,output)<0,"exact independent reference "+stage);
                Require(output.All(double.IsFinite)&&output.Distinct().Count()>32,"varied vector lanes "+stage);
                foreach(int i in new[]{0,3,4,7,8,CpuVectors.Outputs-1}){
                    double saved=output[i];
                    foreach(double bad in new[]{Math.BitIncrement(saved),double.NaN,double.NegativeInfinity}){
                        output[i]=bad;
                        Require(CpuVectors.FirstMismatch(stage,seed,output)==i,"single-lane fault "+stage);
                    }
                    output[i]=saved;
                }
            }
        }

        var r=new Report(new Plan("cpu",120));
        var cycle=new CpuCycle(r);
        Protected(()=>cycle.Step(30));
        r.Results["stopC"]=82;
        foreach(double? bad in new double?[]{null,double.NaN,3,82,90}){
            r.Samples.Add(new(30,"stress",bad));
            Protected(()=>cycle.Step(30));
        }
        r.Samples.Add(new(25,"stress",40));
        Protected(()=>cycle.Step(30));
        Require(r.Passes==0,"no thermal credit");
        void Step(double t,double c) {
            r.Samples.Add(new(t,cycle.Phase(t),c));
            cycle.Step(t);
        }
        Step(29.99,45);
        long batch=(long)r.Results["workers"]*CpuVectors.Outputs;
        for(int i=0;i<CpuVectors.Available.Length;i++){
            var stage=CpuVectors.Available[i];
            string key=CpuVectors.Metric(stage);
            double t=30+i*4;
            int reserve=stage switch {CpuStage.Avx512=>16,CpuStage.Fpu=>8,_=>12};
            Require(CpuVectors.Select(t,96,reserve-.1)==null,"headroom gate "+stage);
            Step(t,82-reserve+.1);
            Require(r.Results[key]==0,"no credit for heat-limited stage "+stage);
            Step(t+.1,45);
            Require(r.Results[key]==batch,"one verified batch "+stage);
        }
        Step(96,45);
        cycle.Finish();
        foreach(var stage in Enum.GetValues<CpuStage>())
            Require(r.Results[CpuVectors.Metric(stage)]==(CpuVectors.Supported(stage)?batch:0),"stage counts and SHA isolation");
        Require(r.Results["cpuVectorErrors"]==0&&r.Results["sha256MiBs"]>0&&
            r.Results["cpuIntegerChecks"]==16*r.Passes,"legacy counter semantics");
        Console.WriteLine($"{count} CPU vector checks passed ({string.Join(", ",CpuVectors.Available)})");
    }
}
