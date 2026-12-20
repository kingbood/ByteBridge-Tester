using ByteBridge;

static class Beta115Tests {
    public static void Run(){
        // Two independent streams (no names or IDs are used by the policy).
        // Exercise both outcomes of missing follow-up measurements. Never
        // use simulated load to validate a particular device.
        foreach(var api in new[]{"DirectX 11","OpenGL"})
        foreach(bool falling in new[]{false,true})
        foreach(var test in new[]{"agree","cold","unchanged","hot","rest","trip","driver","lost","clock",
            "weak","late","slow","aux","doubleDip","cancelled","reverse","drift","steady","afterCut"}){
            var r=new Report(new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2}){
                GraphicsApi=api,Vendor="NVIDIA"};
            var v=r.Results;
            v["dxFlow99"]=1;
            v["dxWarmupSec"]=0;
            var ch=new GpuCoreReadings(r);
            var limits=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true){CoreReadings=ch};
            limits.BeginSustained();
            var g=new SustainedGovernor(2);
            int retries=0;
            void Require(bool good,string message){
                if(!good)throw new Exception($"1.0.15 {api} {(falling?"fall":"return")} {test}: {message}, duty {g.Duty}");
            }
            Sample Poll(double time,double a,double b,int load=100,bool retry=false){
                var last=r.Samples.LastOrDefault();
                Sample Raw(double l,double? n,double clock=936,int? measured=null)=>new(0,"",
                    Math.Max(l,n??l),Load:measured??load,Mhz:clock,Hotspot:57){CoreSources=new(l,n,null)};
                var first=Raw(a,b,retry&&test=="doubleDip"?897:936);
                var s=ch.Resolve(first,limits,()=>{
                    Require(retry&&++retries==1,"unexpected repeat");
                    if(test=="slow")Thread.Sleep(110);
                    double lower=Math.Min(a,b),upper=Math.Max(a,b);
                    double good=falling?lower:upper;
                    return test switch{
                        "unchanged"=>first,
                        "cold"=>Raw(lower,lower),
                        "trip"=>Raw(limits.Core,limits.Core),
                        "hot"=>Raw(89,89),
                        "rest"=>Raw(90,90),
                        "lost"=>Raw(lower,null),
                        "clock"=>Raw(good,good,650),
                        "doubleDip"=>Raw(good,good,860),
                        "weak"=>Raw(good,good,936,61),
                        "aux"=>Raw(good,good) with{Hotspot=limits.Hotspot},
                        _=>Raw(good,good,936,100)
                    };
                }) with{Sec=time,Phase="render"};
                limits.Check(s);
                limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                bool driver=retry&&test=="driver";
                var previous=g.Duty;
                g.Observe(s,limits,driver||limits.Resting,driver);
                Require(g.Duty<=GpuThermals.DutyCeiling(limits.Margin(s),true)+1e-8&&
                    (!limits.Resting||g.Duty==0)&&(!g.Overlap||g.Duty==1)&&(!g.Extra||g.Overlap)&&
                    (previous==0?g.Duty<=.22:g.Duty<=previous+.100001),"unsafe transition");
                r.Samples.Add(s with{Dispatch=new(g.Duty,g.Overlap,g.Tapering?"taper":g.Overlap?"full":"recovery")});
                return s;
            }
            for(int i=0;i<48;i++){
                double temp=i<5?55+i%2:i<21?58+Math.Floor((i-5)*1.8):86+i%2;
                Poll(i*.25,temp,temp);
            }
            Require(g.Ready,"not ready");
            if(test=="steady"){
                for(int i=48;i<=480;i++){
                    int temp=86+i%2;
                    Poll(i*.25,temp,temp,falling&&i==240?98:100);
                    Require(g.Duty==1&&g.Overlap&&!g.Cooling,"avoidable break");
                }
                Require(GpuLoadEvidence.ProfileReached(r)&&v["dx95LongestSec"]==120&&
                    (v["dx99LongestSec"]==120)==!falling,"invented or lost 120 s evidence");
                continue;
            }
            if(test=="drift"){
                for(int i=0;i<12;i++)Poll(12+i*.25,84,84);
                Poll(15,82,82);Poll(15.25,85,85);
                Require(g.ContinuousReview&&g.Duty==1,"benign dip incurred a cut");continue;
            }
            if(test=="afterCut"){
                Poll(12,89,89);
                Require(g.Duty==.25,"missed 89 C restriction");
                Poll(12.16,84,84);
                double reduced=g.Duty;
                Poll(12.32,85,85);
                Require(g.Damped&&g.Duty==reduced,"chased a rising temperature");
                Poll(12.48,85,85);
                Require(!g.Damped&&g.Duty>reduced,"stuck after cut");continue;
            }
            Poll(12,88,88);
            Require(g.Tapering&&g.Duty==.95,"initial trim");
            if(falling){
                Poll(12.092,88,87);
                Poll(12.186,86,86,98);
                Poll(12.352,86,85,98);
                Require(g.Duty==.95,"bad precondition for cooling");
            }else{
                Poll(12.095,86,87);
                Require(g.FastReturn&&g.Duty==1&&g.Overlap,"did not restore flow");
                Poll(12.256,85,86);Poll(12.507,87,87);
            }
            if(test=="cancelled"){
                Poll(12.60,90,90);
                Require(g.Duty==0&&!g.Ready,"stale readiness");continue;
            }
            double a=falling?85:88,b=falling?79:85;
            double time=(falling?12.352:12.507)+(test=="late"?.41:falling?.163:.253);
            Sample actual;
            try{
                actual=Poll(time,test=="reverse"?b:a,test=="reverse"?a:b,95,true);
            }catch(Stop e)when(e.Protection&&!e.Fault&&test is "lost" or "trip" or "aux" or "hot"){
                Require(retries==1,"wrong stop");continue;
            }
            Require(retries==1&&actual.CoreSources?.BeforeRetry!=null&&actual.Temp>=a&&actual.Load<=95,"lost evidence");
            Require(test is not ("lost" or "trip" or "aux"),"missing interlock");
            if(test is "agree" or "cold" or "reverse"){
                Require(g.Duty==.95&&g.FastPoll&&!g.Overlap&&!g.Extra&&
                    (falling?g.Confirming:g.ThermalReturn&&g.Tapering),"missing bounded control");
                Require(!GpuLoadEvidence.ProfileReached(r)&&v["dx99Sec"]<time-.1,"weak reading credited");
                Poll(time+.10,89,89,90);
                Require(g.Duty<=.25,"veto lost after confirmation");
            }else{
                Require(!g.Confirming&&!g.Tapering&&g.Duty<=.25,"unsafe retry");
                if(test=="rest")Require(g.Duty==0&&actual.Temp==90,"missed cooling");
                if(test=="weak")Require(actual.Load==61,"low observation lost");
                if(test=="late"&&falling)Require(limits.Resting,"expired evidence");
            }
        }
        Console.WriteLine("Beta 1.0.15 demand, repeat polling, clock, driver and 120 s evidence passed");
    }
}
