using ByteBridge;
using System.Buffers.Binary;

static class CpuTopologyTests {
    sealed class Probe(CpuCoreReading[] rows,Func<CpuCoreReading,CpuTopology.Result> run):CpuTopology.IProbe {
        public CpuCoreReading[] Rows=>rows;
        public CpuTopology.Result Run(CpuCoreReading cpu)=>run(cpu);
        public void Dispose(){}
    }
    static void Check(bool ok,string detail){
        if(!ok)throw new Exception("CPU topology · "+detail);
    }
    static Report NewReport()=>new(new Plan("cpu",900){Level=1});
    static byte[] Cpu(uint id,ushort group,byte number,byte core,byte efficiency=0,byte flags=0){
        byte[] record=new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(record,record.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(8),id);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12),group);
        record[14]=number;
        record[15]=core;
        record[18]=efficiency;
        record[19]=flags;
        return record;
    }
    public static void Run(){
        // Identical core numbers in different groups must remain distinct.
        byte[] data=[..Cpu(102,1,0,0,7),..Cpu(100,0,0,0),..Cpu(101,0,63,0)];
        var cpus=CpuTopology.Parse(data,[0,1],0,ulong.MaxValue,[],[]);
        Check(cpus.Length==3&&cpus[1].Number==63&&cpus[2].EfficiencyClass==7,"parse");
        Check(cpus[0].Physical==cpus[1].Physical&&cpus[1].Physical!=cpus[2].Physical,"SMT");
        var filtered=CpuTopology.Parse(data,[0],0,1UL<<63,[],[]);
        Check(filtered.Select(c=>c.State).SequenceEqual(["restricted","pending","restricted"]),"group and mask");
        var sets=CpuTopology.Parse(data,[0,1],0,ulong.MaxValue,[100,102],[101,102]);
        Check(sets.Count(c=>c.State=="pending")==1&&sets[2].State=="pending","process/thread CPU sets");
        byte[] reserved=[..Cpu(1,0,0,0,flags:2),..Cpu(2,0,1,1,flags:6),..Cpu(3,0,2,2,flags:1)];
        var flagged=CpuTopology.Parse(reserved,[0],0,7,[],[]);
        Check(flagged[0].State=="restricted"&&flagged[1].State=="pending"&&flagged[2].State=="pending","reserved and parked");
        Check(CpuTopology.Parse(data[..^1],[0,1],0,1,[],[]).Length==0,"truncated");
        Check(CpuTopology.Parse([..data,..Cpu(103,1,0,1)],[0,1],0,1,[],[]).Length==0,"duplicate location");
        Check(CpuTopology.Parse([..data,..Cpu(102,1,1,1)],[0,1],0,1,[],[]).Length==0,"duplicate id");
        Check(CpuTopology.Parse(Cpu(1,0,64,0),[0],0,1,[],[]).Length==0,"bit overflow");
        Check(CpuTopology.Parse(new byte[8],[0],0,1,[],[]).Length==0,"zero sized record");

        var report=NewReport();
        using(var survey=new CpuTopology(report,new Probe(cpus,_=>new("tested",.125)))){
            Check(survey.Available&&!survey.Exhausted&&!survey.Complete,"pending");
            Check(survey.Step()&&report.Results["cpuPhysicalTested"]==0,"one SMT sibling");
            Check(survey.Step()&&report.Results["cpuPhysicalTested"]==1,"both siblings");
            Check(survey.Step()&&survey.Complete&&survey.Exhausted,"all groups");
            Check(survey.Step()&&report.CpuCores![0].Batches==2,"round robin");
            Check(report.Results["cpuCoreBatches"]==4&&report.Results["cpuCoreSec"]==.5&&
                report.Results["cpuLogicalTested"]==3&&report.Results["cpuPhysicalTested"]==2,"totals");
            survey.Finish(true);
        }
        // The next survey must not inherit coverage from a checkpoint.
        using(var denied=new CpuTopology(report,new Probe(filtered,_=>new("restricted")))){
            Check(report.Results["cpuLogicalTested"]==0&&denied.Available,"fresh counts");
            Check(!denied.Step()&&denied.Exhausted&&!denied.Available&&!denied.Complete,"no available CPU");
            Check(!denied.Step()&&report.Results["cpuLogicalSkipped"]==3,"no busy loop");
            denied.Finish(false);
            bool stopped=false;
            try{denied.Finish(true);}catch(Stop){stopped=true;}
            Check(stopped,"incomplete required");
        }
        using(var none=new CpuTopology(report,null)){
            Check(!none.Available&&!none.Step()&&!none.Complete&&report.CpuCores==null,"unknown");
        }
        using(var lost=new CpuTopology(report,new Probe([new(0,0,0,0)],c=>c.Batches==0?new("tested",.1):new("unavailable")))){
            Check(lost.Step()&&lost.Complete&&!lost.Step()&&!lost.Complete&&
                report.Results["cpuPhysicalTested"]==0&&report.Results["cpuLogicalTested"]==0,"affinity changed");
        }
        using(var fault=new CpuTopology(report,new Probe([new(0,0,0,0)],_=>new("error",.1,"FP32")))){
            bool stopped=false;
            try{fault.Step();}catch(Stop e){stopped=e.Fault;}
            Check(!stopped&&report.CpuCores![0].Errors==1&&report.Results["cpuCoreErrors"]==1&&!fault.Complete,"mismatch");
        }
        var local=new Report(new Plan("cpu",60){LocalTask="cpu",CpuProfile="auto"});
        int attempts=0;
        using(var retry=new CpuTopology(local,new Probe([new(0,0,0,0)],_=>++attempts==1?new("error",.1,"FP32"):new("tested",.1)))){
            Check(retry.Step()&&retry.Step()&&local.Errors==1&&local.CpuCores![0].Errors==1&&!retry.Complete,"local core fault remains recorded");
        }
        local.Finish("diagnostic","end");
        Check(local.State=="fault"&&local.Facts["Первое расхождение"].Contains("FP32"),"CPU fault report");
        var target=new CpuCoreReading(1,63,0,0);
        int restored=0,calls=0;
        var ok=CpuTopology.Measure(target,()=>true,_=>{calls++;return null;},()=>restored++);
        Check(ok.State=="tested"&&calls is >=1 and <=64&&restored==1,"bounded and restored");
        var wrong=CpuTopology.Measure(target,()=>false,_=>throw new Exception("ran on wrong CPU"),()=>restored++);
        Check(wrong.State=="unavailable"&&restored==2,"initial location");
        int location=0;
        var moved=CpuTopology.Measure(target,()=>location++==0,_=>null,()=>restored++);
        Check(moved.State=="unavailable"&&restored==3,"location after computation");
        var mismatch=CpuTopology.Measure(target,()=>true,_=>"FP64",()=>restored++);
        Check(mismatch.State=="error"&&mismatch.Mismatch!.Contains("FP64")&&restored==4,"restore on mismatch");
        try{CpuTopology.Measure(target,()=>true,_=>throw new InvalidOperationException(),()=>restored++);}
        catch(InvalidOperationException){}
        Check(restored==5,"restore on exception");

        var reference=Patterns.Reference(0);
        var matrix=new CpuMatrix(0);
        Check(CpuTopology.CheckChunk(0,reference,matrix)==null,"verified mixed arithmetic");
        reference[0]+=1;
        Check(CpuTopology.CheckChunk(0,reference,matrix)?.StartsWith("FP32")==true,"detect bad reference");
    }
}
