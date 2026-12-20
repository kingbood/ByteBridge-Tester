using ByteBridge;

static class Beta116QueueTests {
    public static void Run(){
        // Recreate the local shape of the drops with synthetic telemetry.
        // Neither the supplied pressure nor these traces prove saturation.
        foreach(string api in new[]{"DirectX 11","OpenGL"})
        foreach(string scenario in new[]{"dip","return","edge","rising","driver","aux","skew",
            "late","hot","lost","emergency","clock","warm","cruise","stream","weak"}){
            var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2,SingleApi=api};
            var report=new Report(plan){GraphicsApi=api,Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var g=new SustainedGovernor(2);
            void Require(bool good,string label){
                if(!good)throw new Exception($"1.0.16 {api}/{scenario} {label}, grant {g.Duty}");
            }
            void Poll(double time,int temp,int? other=null,int load=100,bool driver=false,int mhz=936,int hot=55){
                var last=report.Samples.LastOrDefault();
                var raw=new Sample(0,"",temp,Mhz:mhz,Load:load,Hotspot:hot){CoreSources=new(temp,other??temp,null)};
                var s=channels.Resolve(raw,limits,()=>scenario=="skew"?raw:throw new Exception("Unexpected retry "+scenario)) with{
                    Sec=time,Phase=scenario=="warm"?"gpuWarmup":"render"};
                limits.Check(s);
                limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                g.Observe(s,limits,limits.Resting||driver,driver);
                Require(g.Duty<=GpuThermals.DutyCeiling(limits.Margin(s),true)+1e-8&&
                    (!limits.Resting||g.Duty==0)&&(!g.Overlap||g.Duty==1)&&(!g.Extra||g.Overlap),"unsafe dispatch");
                report.Samples.Add(s with{Dispatch=new(g.Duty,g.Overlap,g.Tapering?"taper":g.Overlap?"full":"recovery")});
            }
            int baseC=scenario is "warm" or "cruise" or "stream"?66:scenario is "rising" or "return"?85:86;
            for(int i=0;i<48;i++){
                int c=i<5?55+i%2:i<21?Math.Min(baseC,58+(int)((i-5)*1.8)):baseC+i%2;
                Poll(i*.25,c,load:scenario=="warm"?95:100);
            }
            Require(g.Ready&&g.Overlap,"stable start");
            if(scenario=="warm"){
                report.Results["dxFlow99"]=1;
                report.Results["dxWarmupSec"]=12;
                Require(!GpuLoadEvidence.ProfileReached(report)&&!report.Results.ContainsKey("dx95Sec"),"warm time credited");
                continue;
            }
            if(scenario=="stream"){
                var budget=new RenderBudget();
                for(int i=0;i<=480;i++){
                    Poll(12+i*.25,66+i%2,load:i%3==0?95:100);
                    budget.Advance(i*.25,true,g.Duty,g.Overlap);
                    Require(g.Overlap&&!g.Cooling&&budget.Remaining==0&&
                        budget.Choose(1,true,false,true,true,false)==RenderJob.Draw&&
                        budget.Choose(2,true,false,false,true,false)==RenderJob.Wait&&
                        budget.Choose(0,true,false,false,true,false)==RenderJob.Pair,"queue or verification");
                }
                continue;
            }
            if(scenario=="cruise"){
                Poll(12,70,load:96);
                Require(g.Overlap&&g.FastPoll&&!g.Extra&&!g.Cooling,"normal warm rise paced");
                Poll(12.1,74,load:96);
                Require(!g.Overlap&&g.Duty<1,"second rise ignored");continue;
            }
            if(scenario=="return"){
                // A maximum 667 ms ago falls on the near side of the
                // 700 ms trend split. It still belongs to this plateau.
                Poll(12,86);Poll(12.257,82,80);Poll(12.510,86,85);
                Poll(12.604,87,84);Poll(12.766,86,load:99);Poll(13.018,83,80,99);
                Poll(13.271,87,load:98);
                Require(g.SupportedReturn&&g.GentleWatch&&g.Duty==.95&&g.FastPoll&&!g.Overlap,"lost recent maximum");
                Poll(13.36,89);
                Require(g.Duty<=.25,"missed new high");continue;
            }
            if(scenario=="edge"){
                // Several real 98% readings and a short trim precede a
                // new maximum. 99% evidence remains independent.
                Poll(12,84);Poll(12.25,87,86,98);Poll(12.34,87,86,98);
                Poll(12.5,86,load:98);Poll(12.75,86,load:98);
                Poll(13,87,load:98);Poll(13.25,87,load:98);Poll(13.5,88,load:99);
            }else{
                Poll(12,86,85,scenario=="weak"?76:100);
                Poll(scenario=="late"?12.4:12.25,88,scenario=="skew"?85:87,driver:scenario=="driver",
                    mhz:scenario=="clock"?760:936,hot:scenario=="aux"?58:55);
            }
            if(scenario is "rising" or "driver" or "aux" or "late" or "skew" or "clock" or "weak"){
                Require(!g.SupportedEdge&&g.Duty<=.25,"unverified edge allowed");continue;
            }
            Require(g.SupportedEdge&&g.Tapering&&g.FastPoll&&!g.Overlap&&!g.Extra&&g.Duty==.95,"missed corroborated edge");
            if(scenario is "lost" or "emergency"){
                try{
                    if(scenario=="lost"){
                        // NVML is primary for this fixture. Exercise the
                        // production resolver, including primary loss.
                        var one=new Sample(0,"",88,Mhz:936,Load:99){CoreSources=new(88,null,null)};
                        channels.Resolve(one,limits,()=>one);
                    }
                    else Poll(12.34,limits.Core);
                }catch(Stop e)when(e.Protection&&!e.Fault){continue;}
                throw new Exception("Missing protection "+scenario);
            }
            if(scenario=="hot"){
                Poll(12.34,90);
                Require(limits.Resting&&g.Duty==0&&!g.Ready,"pause lost");
                Poll(12.50,84);
                Require(g.Duty<=.22&&!g.Overlap,"unsafe restart");continue;
            }
            Poll(scenario=="edge"?13.59:12.34,89);
            Require(g.Duty<=.25&&!g.Overlap,"guard lost");
        }
        Console.WriteLine("Beta 1.0.16 continuous queue, warm-up, two thermal windows and vetoes passed");
    }
}
