using ByteBridge;

static class Beta117Tests {
    public static void Run(){
        // Full clearance supersedes normal pacing. A sharp cut still has to
        // see an empty queue for 120 ms, even if the next poll is cooler.
        var budget=new RenderBudget();
        budget.Advance(0,false,1,true);
        budget.Advance(.1,true,.25);
        budget.Advance(.3,true,1,true);
        if(budget.CanSubmit(1,true))throw new Exception("Protection bypassed by overlapping job");
        budget.Advance(.4,false,1,true);
        if(budget.CanSubmit(0,true))throw new Exception("Protection cancelled by full clearance");
        budget.Advance(.421,false,1,true);
        if(!budget.CanSubmit(0,true))throw new Exception("Protection persisted after clearance");

        foreach(string api in new[]{"DirectX 11","OpenGL"})
        foreach(string test in new[]{"stream","clock","hot","skew","driver","lost","gap","rise","oem","stop","memory","hotspot","load","aux","restart","warm"}){
            var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2,SingleApi=api};
            var report=new Report(plan){GraphicsApi=api,Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,warning:test=="oem"?95:null,
                localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var g=new UnpacedGovernor(2);
            void Require(bool good,string label){
                if(!good)throw new Exception($"1.0.17 {api}/{test} {label}, grant {g.Duty}, reason {g.Reason}");
            }
            void Poll(double time,int temp,int? other=null,int? load=100,bool driver=false,int mhz=936,
                      int hot=55,int mem=50,bool warm=false){
                var last=report.Samples.LastOrDefault();
                var s=new Sample(time,warm?"gpuWarmup":"render",temp,Mhz:mhz,Load:load,Hotspot:hot,MemoryC:mem){
                    CoreSources=new(temp,other??temp,null)};
                channels.Observe(temp,other??temp,null);
                limits.Check(s);
                limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                g.Observe(s,limits,limits.Resting||driver,driver);
                Require(g.Duty<=GpuThermals.DutyCeiling(limits.Margin(s),true)+1e-8&&
                    (!limits.Resting||g.Duty==0)&&(!g.Overlap||g.Duty==1)&&(!g.Extra||g.Overlap),"unsafe dispatch");
                report.Samples.Add(s with{Dispatch=new(g.Duty,g.Overlap,g.Reason)});
            }
            int baseC=test is "stream" or "warm" or "rise" or "oem"?66:86;
            for(int i=0;i<48;i++){
                int c=i<5?55+i%2:i<21?Math.Min(baseC,58+(int)((i-5)*1.8)):baseC+i%2;
                Poll(i*.25,c,warm:test=="warm");
            }
            Require(g.Overlap,"stable start");
            if(test is "stream" or "warm"){
                var queue=new RenderBudget();
                for(int i=0;i<=480;i++){
                    Poll(12+i*.25,66+i%2,load:test=="warm"?61:i%3==0?95:100,mhz:936-i/3);
                    queue.Advance(i*.25,true,g.Duty,g.Overlap);
                    Require(g.Duty==1&&g.Overlap&&!g.Cooling&&queue.Remaining==0&&
                        queue.Choose(1,true,false,true,true,false)==RenderJob.Draw&&
                        queue.Choose(2,true,false,false,true,false)==RenderJob.Wait&&
                        queue.Choose(0,true,false,false,true,false)==RenderJob.Pair,"unnecessary pacing or queue error");
                }
                continue;
            }
            if(test=="rise"){
                Poll(12,75);
                Require(g.RiseCut&&g.Duty<=.40&&g.FastPoll,"ignored sharp rise");continue;
            }
            if(test=="oem"){
                Require(limits.Core==85&&limits.RestC==79,"OEM bound raised");
                Poll(12,71);Poll(12.1,75);Poll(12.2,79);
                Require(limits.Resting&&g.Duty==0,"OEM pause ignored");continue;
            }
            // Gradual changes across the old 5% boundary must not make
            // either renderer fall from a full queue straight to 25%.
            bool dx=api=="DirectX 11";
            Poll(12,87,mhz:dx?888:936);
            Poll(12.1,87,mhz:dx?864:900);
            int clock=dx?837:888;
            Poll(12.2,88,mhz:clock);
            Require(Math.Abs(g.Duty-.95)<1e-8&&g.FastPoll&&!g.Overlap&&g.Reason=="thermal","old peak-clock cutoff");
            if(test=="restart"||test=="hot"){
                Poll(12.3,89);
                Require(g.Duty<=.25,"missed thermal reserve");
                Poll(12.4,90);
                Require(limits.Resting&&g.Duty==0&&!g.Overlap,"pause missed");
                Poll(12.5,85);
                Require(limits.Resting&&g.Duty==0,"early restart");
                Poll(12.6,84);
                Require(!limits.Resting&&g.Duty<=.22&&g.FastPoll,"restart probe missing");
                Poll(12.8,84,driver:test=="hot");
                Require(test=="hot"?g.Duty<=.25:g.Duty==1,"unsafe or paced return");continue;
            }
            if(test is "clock" or "driver" or "skew" or "aux"){
                Poll(12.3,88,test=="skew"?85:88,driver:test=="driver",mhz:test=="clock"?600:clock,hot:test=="aux"?58:55);
                Require(g.Duty<=.25&&!g.Overlap&&g.FastPoll,"missed safety cut");
                if(test is "clock" or "driver"){
                    Poll(12.4,86);Require(g.Holding&&g.Duty<=.25,"lost hardware veto");
                }
                continue;
            }
            try{
                switch(test){
                    case "lost":g.Observe(new Sample(12.3,"render",null,Mhz:clock,Load:90),limits,false);break;
                    case "gap":Poll(14,86);break;
                    case "stop":Poll(12.3,limits.Core);break;
                    case "load":Poll(12.3,86,load:null);break;
                    case "hotspot":Poll(12.3,86,hot:limits.Hotspot);break;
                    case "memory":Poll(12.3,86,mem:limits.Memory);break;
                }
            }catch(Stop e)when(e.Protection&&!e.Fault){continue;}
            throw new Exception($"Expected protection in {api}/{test}");
        }
        Console.WriteLine("Beta 1.0.17 unpaced dispatch, restart, sensor, thermal and hardware vetoes passed");
    }
}
