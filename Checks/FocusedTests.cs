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
        var machine=local with {CpuThreads=1};
        Check(!(machine with{CpuWork="cache",CacheLevel=4}).Valid()&&
              !(machine with{CpuWork="cache",CacheLevel=1,CacheKiB=16}).Valid()&&
              !(machine with{CpuWork="cores"}).Valid()&&(machine with{CpuWork="cores",CpuThreads=0}).Valid());
        foreach(var mode in new[]{"variable","maximum","benchmark"}){
            var p=machine with{CpuWork=mode};
            Check(p.Valid()&&!(p with{Steady=true}).Valid()&&!(p with{LocalTask=null}).Valid());
            var r=new Report(p);
            var test=new CpuLoad(r);
            r.Results["stopC"]=70;
            foreach(double t in new double[]{1,4,35,39}){
                r.Samples.Add(new Sample(t,"stress",45));
                test.Step(t);
            }
            test.Finish();
            Check(r.Passes==4&&r.Results["cpuPeakWorkers"]==1&&r.Errors==0);
            if(mode=="benchmark")Check(r.Results["sha256MiBs"]>0&&r.Results["shaErrors"]==0);
            else Check(r.Results["cpuIntegerChecks"]==16384&&r.Results["cpuFp64Checks"]>0);
            if(mode=="variable")Check(r.Results["cpuLowBatches"]==1&&r.Results["cpuHighBatches"]==3);
            try{test.Step(45);throw new InvalidOperationException("stale CPU temperature");}catch(Stop e)when(e.Protection){}
        }
        var caches=CpuCache.Detect();
        foreach(int level in new[]{1,2,3}){
            var r=new Report(machine with {CpuWork="cache",CacheLevel=level});
            var sizes=new[]{0,caches.L1KiB,caches.L2KiB,caches.L3KiB};
            if(sizes[level]==0)continue;
            var test=new FocusedCpu(r,()=>(4096,4096));
            r.Results["stopC"]=70;
            r.Samples.Add(new Sample(0,"stress",45));
            int parts=(int)Math.Ceiling(r.Results["cacheKiBPerWorker"]/64);
            for(int i=0;i<2*parts;i++)test.Step(.2);
            test.Finish();
            Check(r.Results[$"cpuCacheL{level}Checks"]==1&&r.Results["cpuBufferCheckedMiB"]>0);
        }
        var full=new Report(new Plan("cpu",900){Level=1});
        full.Results["workers"]=Math.Min(4,CpuProfiles.MaxThreads);
        full.Results["stopC"]=70;
        using(var mix=new CpuSupplement(full,()=>(1024,4096))){
            full.Samples.Add(new Sample(5,"ramp",45));
            mix.Record(1);
            mix.Record(5);
            for(int i=0;i<4000;i++){
                mix.TryStep(5);
                if(full.Results["cpuMixedChecks"]>0&&Enumerable.Range(1,3).All(k=>!full.Results.ContainsKey($"cpuCacheL{k}KiB")||
                    full.Results[$"cpuCacheL{k}Checks"]>0)&&full.Results["cpuCoreBatches"]>=
                   full.Results["cpuLogicalTotal"]-full.Results["cpuLogicalSkipped"])break;
            }
            mix.Finish();
            Check(full.Results["cpuMixedChecks"]>0&&full.Passes==0);
            if(full.Results["workers"]==4&&caches.L3KiB<=4096)
                Check(full.Results["cpuCacheL1Checks"]<=1&&full.Results["cpuCacheL2Checks"]<=1);
        }
        var stamp=DateTimeOffset.UtcNow;
        var progress=new TestProgress(full.Plan,"test",stamp.AddSeconds(-800),stamp,800,1024,
            new(full.Results),[new Sample(799,"bench",45)],null);
        var resumed=new Report(full.Plan);
        progress.Apply(resumed,"test",stamp);
        using(var tail=new CpuSupplement(resumed,()=>throw new InvalidOperationException("new allocation during benchmark"))){
            tail.Finish();
            Check(resumed.Results["cpuMixedChecks"]==full.Results["cpuMixedChecks"]);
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
