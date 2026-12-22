namespace ByteBridge;

internal enum RamOp { Fill, Forward, Reverse, Check, Scatter, Invert, Retained }
internal sealed class RamMismatch(long word,uint pass,uint expected,uint actual):Exception {
    internal void Record(Report report)=>RamSweep.Fault(report,word,pass,expected,actual);
}

// One synchronous join per MiB. No worker touches the report or reserves
// a second buffer. Lines are disjoint, including for non-power-of-two teams.
internal sealed class RamTeam {
    const int Lines=RamSweep.WordsPerMiB/16;
    readonly Report report;
    readonly ParallelOptions options;
    readonly Action<int> run;
    readonly int count;
    int peak,active;
    uint[] page=[];
    long start;
    uint pass;
    RamOp op;

    internal RamTeam(Report report,bool gentle) {
        this.report=report;
        int requested=report.Plan.RamThreads;
        count=gentle?1:Math.Clamp(Environment.ProcessorCount,1,requested==0?8:requested);
        options=new(){MaxDegreeOfParallelism=count,TaskScheduler=TaskScheduler.Default};
        run=Lane;
        report.Results["ramThreadLimit"]=count;
        report.Results["ramWorkers"]=0;
    }

    internal void Work(uint[] page,long start,uint pass,RamOp op) {
        this.page=page;
        this.start=start;
        this.pass=pass;
        this.op=op;
        try{
            if(count==1)Lane(0);
            else Parallel.For(0,count,options,run);
        }catch(RamMismatch mismatch){mismatch.Record(report);}
        catch(AggregateException ex){
            var errors=ex.Flatten().InnerExceptions;
            if(errors.FirstOrDefault(e=>e is RamMismatch) is not RamMismatch mismatch)throw;
            mismatch.Record(report);
        }finally{report.Results["ramWorkers"]=peak;}
    }

    void Lane(int lane){
        int n=Interlocked.Increment(ref active);
        try{
            int old;
            while((old=Volatile.Read(ref peak))<n&&Interlocked.CompareExchange(ref peak,n,old)!=old){}
            int first=lane*Lines/count,end=(lane+1)*Lines/count;
            int offset=(int)(start%page.Length);
            if(op>=RamOp.Scatter){
                Mixed(page.AsSpan(offset,RamSweep.WordsPerMiB),start,op,first,end);
                return;
            }
            int index=16*(op==RamOp.Reverse?Lines-end:first);
            var data=page.AsSpan(offset+index,16*(end-first));
            if(op==RamOp.Fill)RamSweep.Write(data,start+index,pass);
            else RamSweep.Check(data,start+index,pass,null,op==RamOp.Reverse,op!=RamOp.Check);
        }finally{Interlocked.Decrement(ref active);}
    }

    // An odd stride is a permutation modulo 16384. Each phase visits every
    // word once, in different line orders. The expected value comes from
    // the global address, never from a saved copy of the tested region.
    static void Mixed(Span<uint> data,long start,RamOp op,int first,int end){
        int stride=op switch {RamOp.Scatter=>4051,RamOp.Invert=>1051,_=>8191};
        uint seed=RamSweep.Seed(start,4);
        for(int i=first;i<end;i++){
            int index=((i*stride+173)&(Lines-1))*16;
            for(int j=index;j<index+16;j++){
                uint expected=Patterns.Mix(seed+(uint)j);
                if(op==RamOp.Scatter){data[j]=expected;continue;}
                if(op==RamOp.Retained)expected=~expected;
                uint actual=data[j];
                if(actual!=expected)throw new RamMismatch(start+j,op==RamOp.Retained?5u:4u,expected,actual);
                if(op==RamOp.Invert)data[j]=~expected;
            }
        }
    }
}
