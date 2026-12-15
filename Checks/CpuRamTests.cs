using ByteBridge;

static class CpuRamTests {
    public static void Run() {
        int count=0;
        void Require(bool ok,string what){
            if(!ok)throw new InvalidOperationException(what);
            count++;
        }

        // Every reduction order must agree exactly with the integer result,
        // including both lanes of every SIMD output on all worker seeds.
        for(int w=0;w<32;w++){
            var matrix=new CpuMatrix(w);
            for(int k=0;k<CpuMatrix.Side;k++)Require(matrix.Verify(k)<0,"FP64 reference");
        }
        var m=new CpuMatrix(3);
        double[] output=new double[CpuMatrix.Elements];
        m.Multiply(output,0);
        Require(output.All(v=>double.IsFinite(v))&&output.Any(v=>v>0)&&output.Any(v=>v<0),"nontrivial FP64 data");
        foreach(int i in new[]{0,1,25,CpuMatrix.Elements-1}){
            double saved=output[i];
            foreach(double bad in new[]{Math.BitIncrement(saved),double.NaN,double.PositiveInfinity}){
                output[i]=bad;
                Require(m.FirstMismatch(output)==i,"single ULP/invalid FP64 detection");
            }
            output[i]=saved;
        }
        var cpu=new Report(new Plan("cpu",2));
        var cause=new CpuFault(0,5,"матрица FP64");
        Require(cause.Describe(cpu).Contains("FP64")&&cpu.Results["cpuFaultWorker"]==1&&
            cpu.Results["cpuFaultElement"]==6,"one-based assignment and element");

        // Deliberately awkward slice boundary. Includes changes of seed, the
        // final partial slice and all 12 patterns in both directions.
        uint[] data=new uint[37];
        var r=new Report(new Plan("ram",300));
        var sweep=new RamSweep(false,13);
        void Traversal(){for(int i=0;i<3;i++)sweep.Step(data,r);}
        for(uint pass=0;pass<36;pass+=2){
            Require(sweep.Filling,"cycle begins with fill");
            Traversal();
            Require(Patterns.Verify(data,0,pass)==0&&!sweep.Filling,"fill");
            Traversal();
            Require(Patterns.Verify(data,0,pass+1)==0,"ascending complement");
            Traversal();
            Require(Patterns.Verify(data,0,pass)==0&&r.Passes==pass,"descending restore, no early credit");
            Traversal();
            Require(r.Passes==pass+2&&r.Results["ramInversions"]==r.Passes&&r.Results["ramErrors"]==0&&
                r.Results["ramVerifiedMiB"]==r.Passes*data.Length/262144d&&
                r.Results["ramRestoredMiB"]==r.Results["ramVerifiedMiB"]/2,"completed pair counters");
        }

        void Corrupt(int traversal,int at,bool gentle=false){
            var fault=new Report(new Plan("ram",300));
            var cycle=new RamSweep(gentle,13);
            for(int i=0;i<traversal*3;i++)cycle.Step(data,fault);
            data[at]^=0x80010000;
            // In the descending pass we must report the higher word first.
            if(traversal==2)data[0]^=1;
            try {
                for(int i=0;i<3;i++)cycle.Step(data,fault);
                throw new InvalidOperationException("undetected RAM error");
            }catch(Stop e)when(e.Fault){
                fault.Finish("fault",e.Message);
                Require(fault.Severity=="critical"&&fault.Errors==1&&fault.Passes==0&&
                    fault.Results["ramFaultOffset"]==at*4+2&&fault.Results["ramFaultBits"]==2&&
                    fault.Results["ramFaultPattern"]==(traversal==2?2:1),"RAM first bad byte, bit count and pattern");
            }
        }
        Corrupt(1,0);Corrupt(2,36);Corrupt(3,13);Corrupt(1,35,true);
        var small=new RamSweep(true,13);
        var gentleReport=new Report(new Plan("ram",300));
        for(int i=0;i<8*6;i++)small.Step(data,gentleReport);
        Require(gentleReport.Passes==8&&gentleReport.Results["ramInversions"]==0&&
            gentleReport.Results["ramRestoredMiB"]==0&&Patterns.Verify(data,0,7)==0,"gentle mode remains read-only during verification");
        Console.WriteLine($"{count} CPU matrix and moving-inversion checks passed");
    }
}
