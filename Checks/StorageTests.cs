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
        const long m=DiskReadProfile.BlockBytes;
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
        Console.WriteLine($"{checks} storage latency and SMART checks passed");
    }
}
