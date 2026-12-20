using ByteBridge;

static class Beta114Tests {
    public static void Run(){
        // Recreate both short histories from the mobile run. The second
        // physical reading is unknown on 1.0.13, so exercise both outcomes.
        foreach(string api in new[]{"DirectX 11","OpenGL"})
        foreach(bool edge in new[]{false,true})
        foreach(string test in new[]{"steady","cooler","skew","load","firstLow","noClock","clock","hotter",
            "rest","emergency","lost","delay","gap","driver","history","aux","repeat","hardAux"}){
            var report=new Report(new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2}){
                GraphicsApi=api,Vendor="NVIDIA"};
            var v=report.Results;
            v["dxFlow99"]=1;
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var g=new SustainedGovernor(2);
            int retries=0;
            void Require(bool good,string detail){
                if(!good)throw new Exception($"1.0.14 {api}/{edge}/{test}: {detail}, {g.Duty}, retries={retries}");
            }
            Sample Poll(double time,double a,double b,int load=100,bool candidate=false){
                var previous=report.Samples.LastOrDefault();
                Sample Raw(double l,double? n)=>new(0,"",Math.Max(l,n??l),Hotspot:57,Mhz:936,Load:load){
                    CoreSources=new(l,n,null)};
                var sample=channels.Resolve(Raw(a,b),limits,()=>{
                    Require(candidate&&++retries==1,"unexpected reread");
                    if(test=="delay")Thread.Sleep(110);
                    return test switch{
                        "cooler"=>Raw(a-1,a-1) with{Load=99},
                        "skew"=>Raw(a,a-3),
                        "load"=>Raw(a,a) with{Load=80},
                        "clock"=>Raw(a,a) with{Mhz=760},
                        "noClock"=>Raw(a,a) with{Mhz=null},
                        "hotter"=>Raw(a+1,a+1),
                        "rest"=>Raw(90,90),
                        "emergency"=>Raw(limits.Core,limits.Core),
                        "lost"=>Raw(a,null),
                        "aux"=>Raw(a,a) with{Hotspot=59},
                        "hardAux"=>Raw(a,a) with{Hotspot=limits.Hotspot},
                        _=>Raw(a,a)
                    };
                }) with{Sec=time,Phase="render"};
                limits.Check(sample);
                limits.ObserveRest(sample,previous);
                if(previous!=null)limits.CheckRise(previous,sample);
                sample=sample with{GpuCooling=limits.Resting};
                bool driver=candidate&&test=="driver";
                g.Observe(sample,limits,driver||limits.Resting,driver);
                Require(g.Duty<=GpuThermals.DutyCeiling(limits.Margin(sample),true)+1e-8,"hardware limit");
                Require(!limits.Resting||g.Duty==0,"work during rest");
                report.Samples.Add(sample with{Dispatch=new(g.Duty,g.Overlap,
                    g.Tapering?"taper":g.Overlap?"full":"recovery")});
                return sample;
            }
            for(int i=0;i<48;i++){
                double c=i<5?55+i%2:i<21?58+Math.Floor((i-5)*1.8):(edge?86:84)+i%2;
                Poll(i*.25,c,c);
            }
            Require(g.Ready,"initial plateau");
            if(edge){
                Poll(12,87,87,98);
                Poll(12.25,85,82);
                Poll(12.50,87,87);
                Poll(12.75,87,test=="history"?84:87,99);
                Poll(13,85,86,99);
                Poll(13.25,87,87);
            }else{
                Poll(12,85,85);
                Poll(12.25,84,84);
                Poll(12.50,85,85);
                Poll(12.75,83,test=="history"?80:83);
                Poll(13,85,85,99);
                Poll(13.25,82,83,99);
            }
            double now=test=="gap"?13.63:13.5;
            double temp=edge?88:86;
            Sample actual;
            try{actual=Poll(now,temp,edge?88:85,test=="firstLow"?94:100,true);}
            catch(Stop e)when(e.Protection&&!e.Fault&&test is "lost" or "emergency" or "hardAux" or "noClock"){
                Require(retries==1,"wrong stop");continue;
            }
            Require(test is not ("lost" or "emergency" or "hardAux" or "noClock"),"missing interlock");
            if(test is "history" or "firstLow"){
                Require(retries==0&&!g.ReviewedStep,"ineligible review");continue;
            }
            Require(retries==1&&actual.CoreSources?.BeforeRetry!=null&&actual.Temp>=temp,"original high lost");
            if(test=="load")Require(actual.Load==80,"load overwritten");
            if(test=="cooler")Require(actual.Load==99&&actual.Temp==temp,"hotter peak or lower load lost");
            if(test is "steady" or "cooler" or "repeat"){
                Require(g.ReviewedStep&&g.FastPoll&&g.Duty==.95&&!g.Extra&&!g.Overlap&&
                    g.Tapering==edge&&g.GentleWatch!=edge,"first guarded grant");
                Poll(now+.09,temp,temp,95);
                Require(!g.ReviewedStep&&retries==1,"previous permit reused");
                if(edge)Require(g.Tapering&&g.Duty==.90,"missed second step");
                if(test=="repeat"){
                    Poll(now+.18,89,89,94);
                    Require(!g.Tapering&&g.Duty<=.25,"higher peak veto");
                }
            }else{
                Require(!g.ReviewedStep&&g.Duty<=(edge?.25:.65),"review should fail closed");
                if(test=="rest")Require(g.Duty==0&&actual.Temp==90,"missed rest");
                if(test=="hotter")Require(actual.Temp==temp+1,"second high lost");
            }
        }
        Console.WriteLine("Beta 1.0.14 immediate temperature review, retained peaks, safety and timing passed");
    }
}
