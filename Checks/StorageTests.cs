using ByteBridge;

public static class StorageTests {
    public static void Run() {
        int checks=0;
        void Check(bool ok,string detail) {
            if(!ok)throw new Exception("Storage · "+detail);
            checks++;
        }
        void Stops(Action action,string expected,bool protection=false){
            try {action();}
            catch(Stop stop) {
                Check(stop.Message.Contains(expected)&&(!protection||stop.Protection),expected);
                return;
            }
            throw new Exception("Storage did not stop · "+expected);
        }
        var metadata=new AtaThresholds([(5,10),(194,0),(231,3)]);
        var dropped=metadata.Missing([(231,0,90),(5,0,100),(194,0,27)]);
        Check(dropped.Count==2&&dropped[5]==10&&dropped[231]==3,"ATA separate threshold page by ID");
        Check(metadata.Missing([(5,10,90),(231,3,95)]).Count==0,"unchanged thresholds");
        Stops(()=>metadata.Missing([(5,0,9),(231,0,90)]),"Предупреждение SMART");
        Stops(()=>metadata.Missing([(5,0,90)]),"Отсутствует");
        Stops(()=>metadata.Missing([(5,11,90),(231,3,90)]),"Изменились");
        Stops(()=>metadata.Missing([(5,0,90),(5,0,90),(231,0,90)]),"Изменились");
        Stops(()=>new AtaThresholds([(5,10),(5,20)]),"Дублируются");
        const long m=DiskReadProfile.BlockBytes;
        foreach(bool solid in new[]{true,false}){
            var reads=new DiskReadProfile(120000*m,512,solid,false,false,true);
            int totalPause=0;
            while(!reads.Complete){
                reads.Advance(.1);
                int gap=reads.ShortPauseMs;
                if(gap<0||gap>(solid?64:8))throw new Exception("Short read pause");
                totalPause+=gap;
            }
            Check(totalPause==8*(reads.Blocks-1)&&reads.ShortPauseMs==0,"4K idle budget");
        }
        var shortRead=new DiskReadProfile(1024*m,512,true,false);
        var result=new Dictionary<string,double>();
        shortRead.Publish(result);
        Check(!result.ContainsKey("readOps")&&!result.ContainsKey("readIOPS"),"unmeasured read");
        long firstSlow=0;
        // Distinct blocks spread over the disk. Use a latency spike away
        // from the end, not a monotonically increasing sequence.
        for(int i=1;i<=128;i++){
            if(i==42)firstSlow=shortRead.Next().Offset;
            shortRead.Advance(i switch {42=>800,45=>250,<=66=>.25,_=>1});
            if(i==99) {
                shortRead.Publish(result,true);
                Check(result["readErrors"]==1&&result["readOps"]==99&&!result.ContainsKey("readP95Ms"),"short read");
            }
        }
        shortRead.Publish(result);
        Check(result["readOps"]==128&&result["readWorstOffset"]==firstSlow,"sparse offset");
        Check(result["readP50Ms"]==.25&&result["readP95Ms"]==1&&result["readP99Ms"]==250,"nearest ranks");
        Check(result["readMaxMs"]==800&&result["slowReads"]==2,"slow threshold");
        Check(result["readMeanMs"]==Math.Round((800+250+64*.25+62)/128,2),"mean latency");

        var seq=new DiskReadProfile(100*m+4096,4096,true,true);
        while(!seq.Complete) seq.Advance(2);
        result.Clear();seq.Publish(result);
        Check(result["readIOPS"]==500&&result["readOps"]==101&&result["extendedReadMiBs"]<500,"partial tail is one operation");
        Check(result["readP99Ms"]==2&&result["readWorstOffset"]==0,"equal durations");
        var graph=new DiskReadProfile(256*m,512,true,true);
        Check(graph.TakeIntervalRate()==null,"no fabricated initial speed");
        graph.Advance(1);graph.Advance(1);
        Check(graph.TakeIntervalRate()==1000,"first read interval");
        graph.Advance(8);
        Check(graph.TakeIntervalRate()==125&&graph.Rate==300,"late slowdown vs whole test");
        Check(graph.TakeIntervalRate()==null,"no stale reading");
        var random=new Random(19);
        var values=Enumerable.Range(0,1600).Select(_=>Math.Pow(10,random.NextDouble()*6-2)).ToArray();
        var varied=new DiskReadProfile(values.Length*m,512,false,true);
        foreach(double ms in values)varied.Advance(ms);
        result.Clear();varied.Publish(result);
        Array.Sort(values);
        foreach(int pct in new[]{50,95,99}){
            double exact=values[values.Length*pct/100-1],measured=result[$"readP{pct}Ms"];
            Check(Math.Abs(exact-measured)<=Math.Max(.005,exact*.00051)&&measured<=result["readMaxMs"],"bounded percentile "+pct);
        }
        var unresolved=new DiskReadProfile(128*m,512,true,true);
        for(int i=0;i<100;i++)unresolved.Advance(0);
        result.Clear();unresolved.Publish(result,true);
        Check(!result.ContainsKey("readIOPS")&&result["readP99Ms"]==0&&result["extendedComplete"]==0,"no infinite IOPS");

        result.Clear();
        SmartHistory.Observe(result,null,null,null);
        Check(result.Count==0,"unavailable counters are not zero");
        SmartHistory.Observe(result,17,null,null);
        SmartHistory.Observe(result,17,null,null);
        Check(result["sataCrcRaw"]==17,"historical CRC");
        Stops(()=>SmartHistory.Observe(result,18,null,null),"SATA",true);
        Stops(()=>SmartHistory.Observe(result,0,null,null),"сброшен");
        Stops(()=>SmartHistory.Observe(result,null,null,null),"Пропал");
        Check(!result.ContainsKey("sataCrcRaw"),"no stale CRC");
        SmartHistory.Observe(result,null,10,5);
        SmartHistory.Observe(result,null,10,5);
        Stops(()=>SmartHistory.Observe(result,null,11,5),"предупреждения",true);
        Stops(()=>SmartHistory.Observe(result,null,11,6),"критического",true);
        void Warning(int flags)=>DiskHealth.Check(new Dictionary<string,double>{{"criticalWarning",flags}},true,true,false,1);
        Stops(()=>Warning(0x0a),"температура");
        Stops(()=>Warning(0x0a),"только для чтения");
        Stops(()=>Warning(0x80),"0x80");
        foreach(var (kind,seconds) in new[]{("ssd",new[]{300,1200,86400}),("hdd",new[]{900,3600,86400})}) {
            for(int i=0;i<seconds.Length;i++) {
                var plan=new Plan(kind,seconds[i]){Level=i+1};
                Check(plan.Valid()&&!(plan with{Seconds=seconds[i]-1}).Valid(),"fixed level duration "+kind);
                Check(!(plan with{Write=true}).Valid()&&!(plan with{Extended=true}).Valid(),"levels only read "+kind);
            }
        }
        foreach(bool solid in new[]{true,false}) {
            foreach(int blocks in new[]{16,32,259,4098,10513,123456}) {
                // A non-aligned capacity leaves a partial tail reserved in sampled mode.
                var timed=new DiskReadProfile(blocks*m+512,512,solid,false,true);
                var seen=new HashSet<long>();
                bool valid=true;
                for(int i=0;i<blocks-2;i++){
                    var (offset,count)=timed.Next();
                    valid&=count==m&&offset>=m&&offset<=(blocks-2)*m&&offset%m==0&&seen.Add(offset);
                    timed.Advance(1);
                }
                Check(valid&&!timed.Complete&&timed.Next().Offset==m,"timed sweep "+blocks);
                double firstPass=timed.Coverage;
                timed.Advance(1);timed.Advance(1);
                result.Clear();
                StorageLevels.Progress(result,timed,300);
                timed.Publish(result);
                Check(result["readUniqueMiB"]==blocks-2&&result["sampleMiB"]==blocks&&result["readOps"]==blocks&&
                    result["readSec"]==300&&result["readCoveragePct"]==firstPass&&firstPass<100,"repeat coverage "+blocks);
                Check(!result.ContainsKey("extendedComplete")&&!result.ContainsKey("extendedMiB"),"read-only report mode");
                StorageLevels.RequireFinished(timed,300,300);
                Stops(()=>StorageLevels.RequireFinished(timed,299.999,300),"не выполнено");
            }
        }
        // Large capacities must not multiply two full-disk offsets or allocate a map.
        var hugeRead=new DiskReadProfile(long.MaxValue-511,512,true,false,true);
        for(int i=0;i<128*8;i++)hugeRead.Advance(1);
        Check(hugeRead.Next().Offset==9*m,"second run on an extreme device");
        var budgetRead=new DiskReadProfile(16*m+512,512,true,true);
        for(int i=0;i<16;i++)budgetRead.Advance(1);
        Stops(()=>StorageLevels.RequireFinished(budgetRead,86400,86400),"24 часа");
        Check(budgetRead.Next()==(16*m,512)&&budgetRead.Coverage<100,"pro requires last logical sector");
        budgetRead.Advance(2);
        StorageLevels.RequireFinished(budgetRead,2.1,86400);
        Stops(()=>StorageLevels.RequireFinished(budgetRead,86400.001,86400),"24 часа");
        result.Clear();
        StorageLevels.Progress(result,budgetRead,2.1);
        budgetRead.Publish(result);
        Check(result["readCoveragePct"]==100&&result["extendedComplete"]==1&&
            result["extendedMiB"]==16+512d/m&&result["readUniqueMiB"]==result["extendedMiB"],"pro early completion");
        var published=new List<Sample>();
        var archive=new StorageTrace(86400,published.Add);
        archive.Add(new(0,"smart",29),true);
        archive.Add(new(.1,"extended",30),true);
        for(int sec=1;sec<86400;sec++)archive.Add(new(sec,"extended",sec%24==5?42:36,Rate:100+sec),false);
        archive.Add(new(86400,"extended",32),true);
        archive.Flush();
        Check(archive.Polls==86402&&published.Count==3603&&published[0].Phase=="smart"&&published[^1].Sec==86400,
            "24h trace keeps first and final telemetry");
        Check(published.Skip(2).SkipLast(1).All(s=>s.Sec%24==5&&s.Temp==42&&s.Rate==100+s.Sec),
            "24h trace preserves real timestamps and peaks");
        Check(Wire.Json(published).Length<1_000_000,"worker payload budget");
        published.Clear();
        archive=new StorageTrace(3600,published.Add);
        for(int sec=0;sec<=3600;sec++)archive.Add(new(sec,"read",37),sec==0||sec==3600);
        Check(archive.Polls==3601&&published.Count==3601,"one-hour telemetry unchanged");
        published.Clear();
        archive=new StorageTrace(86400,published.Add);
        archive.Add(new(2,"extended",34),false);
        archive.Add(new(3,"extended",59),false);
        archive.Flush();archive.Flush();
        Check(published.Count==1&&published[0].Temp==59,"final peak survives a stop");
        archive.Add(new(4,"extended",36),false);
        archive.Add(new(5,"extended",null),false);
        Check(published.Count==3&&published[^1].Temp==null,"missing sensor is never hidden by a peak");
        archive.Add(new(6,"extended",39),false);
        archive.Add(new(7,"extended",0),false);
        archive.Flush();
        Check(published.Count==5&&published[^2].Temp==39&&published[^1].Temp==0,"retain invalid sensor after peak on abort");
        Console.WriteLine($"{checks} storage latency and SMART checks passed");
    }
}
