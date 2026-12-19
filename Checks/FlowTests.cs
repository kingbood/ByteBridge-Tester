using ByteBridge;
static class FlowTests {
    public static void Run(){
        foreach(var mode in new[]{1,2,3}){
            var c=new FlowCalibration(mode);
            for(int i=0;i<240;i++)c.Observe(.002,true);
            if(c.Iterations!=(mode==3?576:mode==2?288:96)||c.Batch!=(mode==1?1:8))
                throw new Exception("Flow calibration bound");
            c.Observe(.019,true);
            if(c.Batch>4)throw new Exception("slow event did not reduce batch");
            c.Observe(.003,false);
            if(c.Iterations!=96||c.Batch!=1)throw new Exception("Flow thermal backoff");
            for(int i=0;i<600;i++)c.Observe(.048,true);
            if(c.Iterations!=96||c.Batch!=1||Math.Abs(c.Milliseconds-48)>.001)
                throw new Exception("slow adapter calibration");
            for(int i=0;i<100;i++){ c.Observe(.002,true);c.Observe(.008,true); }
            if(c.Iterations!=96||c.Batch!=1)throw new Exception("spurious short interval");
            try{c.Observe(double.NaN,true);throw new Exception("invalid latency accepted");}
            catch(ArgumentOutOfRangeException){}
        }
        // A cool intensive card can receive uninterrupted work. A request
        // of 1.0 does not itself constitute evidence of 99% utilization.
        var limits=new GpuThermals(new Report(new Plan("gpu",1200){GpuMode=3}),GpuPlatform.Desktop);
        var governor=new ContinuousGovernor(3);
        for(int i=0;i<80;i++){
            double measured=Math.Min(99,Math.Round(governor.Duty*100));
            governor.Observe(new Sample(i*.75,"render",54,Hotspot:66,MemoryC:57,Load:measured),limits,false);
        }
        if(governor.Duty!=1||!governor.Overlap)throw new Exception("intensive saturation");
        governor.Observe(new Sample(60,"render",limits.Core-4,Hotspot:66,MemoryC:57,Load:99),limits,false);
        if(governor.Duty>.12||governor.Overlap)throw new Exception("hot high load must back off");
        Console.WriteLine("Flow shader calibration, rate limits, slow adapter, thermal reset passed");
    }
}
