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

        Require(CpuProfiles.MaxThreads==Math.Clamp(Environment.ProcessorCount,1,32)&&
            r.Results["workers"]==CpuProfiles.MaxThreads,"default CPU parallelism");
        Require(CpuProfiles.Supported(null)&&CpuProfiles.Supported("auto"),"both automatic selections");
        static Plan Custom(string profile,int threads=1)=>
            new("cpu",120){Scenario=true,CpuProfile=profile,CpuThreads=threads};
        void Rejected(Plan plan){
            var bad=new Report(plan);
            try {
                new Engine(bad,_=>{},()=>{}).Cpu(()=>throw new InvalidOperationException("unexpected sensor read"),82);
                throw new InvalidOperationException("Invalid CPU profile accepted");
            }catch(Stop e)when(!e.Fault&&!e.Protection){
                Require(bad.Passes==0&&bad.Results.Count==0,"refused before CPU preparation");
            }
        }
        foreach(string key in new[]{"","Auto","AVX","avx512f","0","avx2 "}){
            Require(!CpuProfiles.Supported(key),"strict CPU profile keys");
            Rejected(Custom(key));
        }
        Rejected(Custom("fpu",-1));
        Rejected(Custom("fpu",CpuProfiles.MaxThreads+1));
        Require(Custom("auto",CpuProfiles.MaxThreads).Valid()&&Custom("auto",0).Valid(),"thread boundaries");

        Report RunProfile(Plan plan,bool hot) {
            var report=new Report(plan);
            var job=new CpuCycle(report);
            report.Results["stopC"]=82;
            void At(double t,double c) {
                report.Samples.Add(new(t,job.Phase(t),c));
                job.Step(t);
            }
            At(29.99,45);
            At(30,75); // Even scalar FPU needs a reserve of at least eight degrees.
            int slots=plan.CpuProfile is null or "auto"?CpuVectors.Available.Length:4;
            for(int i=0;i<slots;i++)At(30.1+4*i,hot?75:45);
            At(96,45);
            try {
                job.Finish();
                report.Finish("completed","");
            }catch(Stop e)when(!e.Fault&&!e.Protection){
                report.Finish("incomplete",e.Message);
            }
            return report;
        }
        foreach(var (key,mode) in new[]{("fpu",CpuStage.Fpu),("sse2",CpuStage.Sse2),("avx",CpuStage.Avx),
                ("avx2",CpuStage.Avx2),("avx512",CpuStage.Avx512)}){
            Require(CpuProfiles.Supported(key)==CpuVectors.Supported(mode),"capability "+key);
            if(!CpuProfiles.Supported(key)){
                Rejected(Custom(key));
                continue;
            }
            double reserve=mode switch {CpuStage.Avx512=>16,CpuStage.Fpu=>8,_=>12};
            Require(CpuVectors.Select(41,96,reserve-.1,mode)==null&&
                CpuVectors.Select(41,96,reserve,mode)==mode,"manual headroom "+key);
            var chosen=RunProfile(Custom(key),false);
            Require(chosen.State=="completed"&&chosen.Results["workers"]==1&&chosen.Passes==28&&
                chosen.Results["sha256MiBs"]>0&&chosen.Results["cpuFp64Checks"]==6*CpuMatrix.Elements,
                "manual CPU keeps all other phases "+key);
            foreach(var other in Enum.GetValues<CpuStage>())
                Require(chosen.Results[CpuVectors.Metric(other)]==(other==mode?4*CpuVectors.Outputs:0),
                    "fixed CPU stage without fallback "+key);
            Require(chosen.Missing.All(s=>!s.StartsWith("AVX")&&!s.StartsWith("FPU")),
                "unselected CPU stages were not expected");
            var skipped=RunProfile(Custom(key),true);
            Require(skipped.State=="incomplete"&&skipped.Errors==0&&skipped.Reason.Contains(CpuVectors.Name(mode))&&
                skipped.Results[CpuVectors.Metric(mode)]==0,"no false success after cooling "+key);
        }
        var auto=RunProfile(Custom("auto"),false);
        Require(auto.State=="completed"&&CpuVectors.Available.All(s=>auto.Results[CpuVectors.Metric(s)]>0),
            "custom auto rotates");
        Require(RunProfile(Custom("auto"),true).State=="incomplete","custom auto requires some work");
        Require(RunProfile(new Plan("cpu",120),true).State=="completed","preserve standard CPU completion rules");
        Console.WriteLine($"{count} CPU vector checks passed ({string.Join(", ",CpuVectors.Available)})");
    }
}
