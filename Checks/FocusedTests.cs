using ByteBridge;
internal static class FocusedTests {
    public static void Run(){
        void Check(bool ok){if(!ok)throw new InvalidOperationException("Local workload regression");}
        var local=new Plan("cpu",60){LocalTask="cpu",CpuThreads=2,CpuProfile="auto"};
        Check(!(local with{CpuWork="cache"}).Valid()&&!(local with{Steady=true}).Valid()&&
              !(local with{CpuWork="memory",RamMiB=300}).Valid()&&!(local with{CpuWork="invalid"}).Valid());
        foreach(var mode in new[]{"integer","fpu","cache","memory"}){
            var p=local with {CpuWork=mode,CacheKiB=mode=="cache"?16:0,RamMiB=mode=="memory"?64:0};
            Check(p.Valid()&&!(p with{Scenario=true}).Valid()&&!(p with{Level=1}).Valid()&&!(p with{LocalTask=null}).Valid());
            var r=new Report(p);
            var job=new FocusedCpu(r,()=>(4096,4096));
            r.Samples.Add(new Sample(0,"stress",40));r.Results["stopC"]=70;
            for(int i=0;i<3;i++)job.Step(.01*i);
            if(mode=="memory"){
                Check(r.Results["cpuIntegerChecks"]>0&&r.Results["bufferMiB"]==64&&r.Results.GetValueOrDefault("cpuBufferSweeps")==0);
                try{job.Finish();throw new InvalidOperationException("credited incomplete sweep");}catch(Stop){}
            }else job.Finish();
            if(mode=="cache")Check(r.Results["cpuBufferSweeps"]==2&&r.Results["cpuBufferCheckedMiB"]==.03125);
            if(mode=="fpu")Check(r.Results["cpuFp64Checks"]>0&&r.Results["cpuFloatChecks"]>0);
            if(mode=="integer")Check(r.Results["cpuIntegerChecks"]>0);
            try{job.Step(4);throw new InvalidOperationException("stale temperature");}catch(Stop ex) when(ex.Protection){}
        }
        foreach(bool steady in new[]{true,false}){
            uint[] words=new uint[257];
            for(uint gen=0;gen<4;gen++)Check(FocusedCpu.Exchange(words,31,gen,steady)==-1);
            words[125]^=8;
            Check(FocusedCpu.Exchange(words,31,4,steady)==125);
        }
        foreach(int pair in new[]{4,6,8}){
            var r=new Report(new Plan("ram",60){LocalTask="ram",RamPattern=pair});
            Check(r.Plan.Valid()&&!(r.Plan with{RamPattern=3}).Valid());
            uint[] words=new uint[128];
            var sweep=new RamSweep(false,32);
            for(int k=0;k<32;k++){
                sweep.Step(words,r);
                if(k==3)Check(Patterns.Verify(words,0,(uint)pair)==0);
            }
            Check(r.Passes==4&&r.Errors==0);
        }
        foreach(bool ssd in new[]{false,true})foreach(long length in new[]{16,513,5000,10000000}){
            var d=new DiskReadProfile(length*1048576,4096,ssd,false,false,true);
            var offsets=new HashSet<long>();
            while(!d.Complete){
                var (at,size)=d.Next();
                Check(size==4096&&at%4096==0&&at>=1048576&&at+size<=d.Size-1048576&&offsets.Add(at));
                d.Advance(1);
            }
            Check(d.Bytes==4096*offsets.Count&&d.UniqueBytes==d.Bytes);
        }
        Console.WriteLine("Focused CPU, data corruption, RAM patterns and 4 KiB aligned reads passed");
    }
}
