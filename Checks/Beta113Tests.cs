using ByteBridge;

static class Beta113Tests {
    public static void Run(){
        // Synthetic sensor traces only. A remembered thermal plateau must
        // never fill gaps in the independent measured-load record.
        foreach(var api in new[]{"DirectX 11","OpenGL"})
        foreach(var test in new[]{"return","oscillate","weak","gap","driver","pause","lost","emergency",
                                  "repeat","expired","drift","driftHot","driftSkew","higher","uncertain",
                                  "lateDip","lateBalance","balancedReturn","alternating"}){
            var report=new Report(new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2}){
                GraphicsApi=api,Vendor="NVIDIA"};
            report.Results["dxFlow99"]=1;
            report.Results["dxWarmupSec"]=0;
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var g=new SustainedGovernor(2);
            void Require(bool ok,string detail){
                if(!ok)throw new Exception($"Beta 1.0.13 {api}/{test}: {detail}, grant {g.Duty}");
            }
            void Poll(double time,double lhm,double? nvml,double load=100,bool driver=false){
                var previous=report.Samples.LastOrDefault();
                var raw=new Sample(time,"render",Math.Max(lhm,nvml??lhm),Mhz:888,Load:load){
                    CoreSources=new(lhm,nvml,null)};
                var s=channels.Resolve(raw,limits,()=>throw new Exception("Unexpected retry"));
                limits.Check(s);
                limits.ObserveRest(s,previous);
                if(previous!=null)limits.CheckRise(previous,s);
                s=s with{GpuCooling=limits.Resting};
                g.Observe(s,limits,driver||limits.Resting,driver);
                Require(g.Duty<=GpuThermals.DutyCeiling(limits.Margin(s),true)+1e-10&&
                    (!limits.Resting||g.Duty==0)&&(g.Duty==1||!g.Overlap&&!g.Extra),"unsafe grant");
                report.Samples.Add(s with{Dispatch=new(g.Duty,g.Overlap,
                    g.Tapering?"taper":g.Overlap?"full":"recovery")});
            }
            void Step(double expected){
                Require(Math.Abs(g.Duty-expected)<1e-6&&!g.Extra&&!g.Overlap,
                    $"expected guarded step {expected}");
            }
            for(int i=0;i<48;i++){
                double c=i<5?55+i%2:i<21?58+Math.Floor((i-5)*1.8):86+i%2;
                Poll(i*.25,c,c);
            }
            Require(g.Ready&&g.Overlap,"missing initial plateau");
            if(test.StartsWith("drift")){
                for(int i=0;i<12;i++)Poll(12+i*.25,84,84);
                Poll(15,80,82);
                double temp=test=="driftHot"?86:85;
                Poll(15.25,temp,test=="driftSkew"?83:temp);
                Require(test=="drift"
                    ? g.ContinuousReview&&g.FastPoll&&g.Duty==1&&g.Overlap&&!g.Extra
                    : !g.ContinuousReview&&g.Duty<1,"one-degree review");
                continue;
            }
            Poll(12,88,87);
            Step(.95);
            if(test=="lateDip"){
                Poll(12.27,87,87,95);
                Poll(12.48,88,88,95);
                Require(!g.ThermalReturn&&g.Duty<=.25,"expired fast grant reused");
                continue;
            }
            if(test is "lateBalance" or "balancedReturn" or "alternating"){
                bool alternate=test=="alternating";
                if(alternate)Poll(12.05,87,87,95);
                Poll(12.10,88,88,95);
                Step(.90);
                if(alternate)Poll(12.15,87,87,90);
                Poll(12.20,88,88,90);
                Step(.85);
                Poll(12.30,87,87,85);
                Require(g.Balanced&&!g.Tapering,"did not restore verification after descent");
                if(test=="lateBalance"){
                    Poll(12.50,88,88,85);
                    Require(!g.Balanced&&!g.Tapering&&g.SafetyCut&&g.Duty<=.25,"late reading overrode veto");
                }else for(int i=0;i<30;i++){
                    Poll(12.40+i*.1,88-i%2,88-i%2,85);
                    Require(g.Balanced&&!g.Tapering&&!g.ThermalReturn,"balance overlapped single draw");
                    Step(.85);
                }
                continue;
            }
            if(test=="repeat"){
                for(int i=0;i<120;i++){
                    double time=12+i;
                    Poll(time+.10,86,86,95);
                    Poll(time+.26,86,86,95);
                    Poll(time+.51,87,87,95);
                    Poll(time+.76,87,87,95);
                    Poll(time+1,88,87,95);
                    Require(g.ThermalReturn&&!g.Ready,"lost recent temperature or invented saturation");
                    Step(.95);
                }
                Poll(132.10,89,89,95);
                Require(!g.ThermalReturn&&g.Duty<=.25,"upper veto after many returns");
                continue;
            }
            if(test=="expired"){
                for(int i=1;i<=9;i++)Poll(12+i*.25,87,87,95);
                Poll(14.5,88,88,95);
                Require(!g.ThermalReturn&&g.Duty<=.25,"stale peak");
                continue;
            }
            if(test is "higher" or "uncertain"){
                Poll(12.1,87,87,95);
                if(test=="higher")Poll(12.25,89,89,95);else Poll(12.25,88,85,95);
                Require(!g.ThermalReturn&&g.Duty<=.25,"new high or poor agreement");
                continue;
            }
            if(test=="return"){
                // A short recovery reaches full dispatch before the load
                // sensor reflects the previous reduction to 95 percent.
                Poll(12.098,87,84);
                Poll(12.259,86,86);
                Poll(12.511,87,87);
                Poll(12.765,87,87,95);
                Require(g.Overlap&&g.Duty==1,"full clearance lost");
                Poll(13.015,87,88,95);
                Step(.95);
                Require(g.ThermalReturn,"wrong source of clearance");
                Require(!GpuLoadEvidence.ProfileReached(report)&&
                    report.Results["dx99Sec"]==12.51&&report.Results["dx99LongestSec"]==12.51,
                    "95 percent readings credited");
            }else if(test=="oscillate"){
                Poll(12.10,87,87,95);
                Step(.95);
                Poll(12.20,88,88,95);
                Step(.90);
                Poll(12.30,88,88,90);
                Step(.85);
            }else if(test is "lost" or "emergency"){
                try{
                    if(test=="lost")Poll(12.10,87,null);
                    else Poll(12.10,limits.Core,limits.Core);
                }catch(Stop e)when(e.Protection&&!e.Fault){continue;}
                throw new Exception($"Missing {test} interlock");
            }else if(test=="pause"){
                Poll(12.10,90,90);
                Require(limits.Resting&&g.Duty==0,"missed cooling pause");
                Poll(12.25,84,84);
                Require(g.Duty<=.22&&!g.Overlap,"stale clearance on restart");
            }else{
                if(test=="weak"){
                    for(int i=1;i<=16;i++)Poll(12+i*.25,87,87,50);
                    Poll(16.25,88,88,95);
                }else if(test=="gap"){
                    Poll(12.10,87,87);
                    Poll(13.10,88,88,95);
                }else{
                    Poll(12.10,87,87,95,driver:true);
                    Require(g.Holding&&g.Duty<=.25,"driver veto missed");
                    Poll(12.25,88,88,95);
                }
                Require(g.Duty<=.25&&!g.Tapering&&!g.Balanced,"stale plateau reused");
            }
        }
        Console.WriteLine("Beta 1.0.13 thermal history, recovery steps, load evidence and vetoes passed");
    }
}
