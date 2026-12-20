using ByteBridge;

static class Beta112Tests {
    public static void Run(){
        foreach(var test in new[]{"falling","lost","emergency","rest","hotter","disputed","limited",
                                  "return","newHigh","poorAgreement","driver","steady120","lag","shortStable","shortUncertain","steps","veto","steady85","delayed","driver85","uncertain85","weak87","slow87","hot85"}){
            bool plateau=test is "lag" or "steady120" or "return" or "newHigh" or "poorAgreement" or "driver";
            var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
            var report=new Report(plan){GraphicsApi="DirectX 11",Vendor="NVIDIA"};
            report.Results["dxFlow99"]=1;
            var channels=new GpuCoreReadings(report);
            var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var g=new SustainedGovernor(2);
            int retries=0;
            void Require(bool ok,string detail){
                if(!ok)throw new Exception($"Beta 1.0.12 {test}: {detail}");
            }
            Sample Poll(double time,double lhm,double nvml,bool driver=false,CoreChannels? retry=null,double load=100){
                Sample Raw(CoreChannels c)=>new(time,"render",Math.Max(c.Lhm??0,c.Nvml??0),
                    Mhz:937,Load:load){CoreSources=c};
                var prior=report.Samples.LastOrDefault();
                var s=channels.Resolve(Raw(new(lhm,nvml,null)),limits,()=>{
                    Require(++retries==1&&retry!=null,"unexpected resample");
                    return Raw(retry!);
                });
                limits.Check(s);
                limits.ObserveRest(s,prior);
                if(prior!=null)limits.CheckRise(prior,s);
                s=s with{GpuCooling=limits.Resting};
                report.Samples.Add(s);
                g.Observe(s,limits,driver||limits.Resting,driver);
                Require(g.Duty<=GpuThermals.DutyCeiling(limits.Margin(s),true)+1e-10&&
                    (!limits.Resting||g.Duty==0)&&(g.Duty==1||!g.Overlap&&!g.Extra),"unsafe dispatch");
                string reason=limits.Resting?"cooldown":driver?"driver":g.Tapering?"taper":
                    g.Watching?"watch":g.Recovering?"recovery":g.Overlap?"full":"reserve";
                s=s with{Dispatch=new(Math.Round(g.Duty,4),g.Overlap,reason)};
                report.Samples[^1]=s;
                return s;
            }
            // Use genuinely changing channels before the steady plateau.
            for(int i=0;i<48;i++){
                double c=i<5?55+i%2:i<21?58+Math.Floor((i-5)*1.8):(plateau?85:86)+i%2;
                Poll(i*.25,c,c);
            }
            Require(g.Ready&&g.Overlap&&g.Duty==1,"missing plateau");
            if(test is "steps" or "veto" or "steady85" or "delayed" or "driver85" or "uncertain85" or "weak87" or "slow87" or "hot85"){
                Poll(12,88,88,load:95);
                Require(g.Duty==.95&&g.Tapering,"first step");
                Poll(12.10,88,88,load:90);
                Require(g.Duty==.90&&g.Tapering,"second step");
                Poll(12.20,88,88,load:85);
                Require(g.Duty==.85&&g.Tapering&&!g.SafetyCut,"floor");
                if(test=="veto"){
                    Poll(12.30,90,90);
                    Require(g.Duty==0&&g.SafetyCut,"floor blocked rest");
                    continue;
                }
                if(test!="steps"){
                    for(int i=3;i<=32;i++){
                        double t=i%3==0?87:88;
                        Poll(12+i*.1,t,t,load:i%2==0?83:85);
                        Require(g.Balanced&&g.FastPoll&&g.Duty==.85&&!g.Extra&&!g.Overlap&&!g.SafetyCut,"85% stability");
                    }
                    if(test=="steady85"){
                        Poll(15.3,86,86);Require(g.Duty==.85&&!g.Balanced,"fast recheck carried credit");
                        Poll(15.45,86,86);Require(g.Duty==.9,"hysteresis");
                        Poll(15.60,86,86);Require(g.Duty==.95,"gradual recovery");
                        Poll(15.75,86,86);Require(g.Overlap&&g.Duty==1,"full recovery");
                    }else{
                        double c=test=="hot85"?90:test is "weak87" or "slow87"?87:88;
                        Poll(test is "delayed" or "slow87"?15.4:15.3,c,test is "uncertain85" or "weak87"?c-3:c,driver:test=="driver85");
                        Require(g.SafetyCut&&!g.Balanced&&g.Duty<=(test=="hot85"?0:.25),"85% veto");
                    }
                    continue;
                }
                Poll(12.36,87,87);Require(g.Duty==.90&&!g.Overlap,"return 90");
                Poll(12.52,86,86);Require(g.Duty==.95&&!g.Overlap,"return 95");
                Poll(12.68,86,86);Require(g.Duty==1&&g.Overlap,"return to continuous");
                continue;
            }
            if(test=="steady120"){
                // Simulated telemetry, not a measured hardware result. A
                // plateau with intermittent single dips gets no idle debt.
                var budget=new RenderBudget();
                int checks=0;
                for(int i=0;i<=480;i++){
                    double c=i%40==1?82:86;
                    Poll(12+i*.25,c,c);
                    if(g.ContinuousReview)checks++;
                    budget.Advance(i*.25,true,g.Duty,g.Overlap);
                    Require(g.Duty==1&&g.Overlap&&!g.Cooling&&budget.Remaining==0&&
                        budget.Choose(1,g.Overlap,false,true,false,false)==RenderJob.Draw,
                        "gap on verified 120 s plateau");
                }
                Require(checks==12,"missing rapid telemetry reviews");
                continue;
            }
            if(test is "shortStable" or "shortUncertain"){
                // A short plateau may qualify only with close agreement
                // throughout. Invalidate fullSince with one low load sample.
                var low=new Sample(12,"render",87,Mhz:937,Load:75){CoreSources=new(87,87,null)};
                channels.Observe(87,87,null);
                limits.ObserveRest(low,report.Samples[^1]);
                g.Observe(low,limits,false);
                report.Samples.Add(low);
                for(int i=1;i<=5;i++)Poll(12+i*.25,87,test=="shortUncertain"&&i==2?84:87);
                Poll(13.5,88,88);
                Require(test=="shortStable"?g.Tapering&&Math.Abs(g.Duty-.95)<1e-6:!g.Tapering&&g.Duty<=.25,
                    "short plateau agreement");
                continue;
            }
            if(test=="lag"){
                Poll(12,86,86);
                Poll(12.25,82,82,load:61);
                Poll(12.50,86,86,load:57);
                Require(g.GentleWatch&&g.Duty==.95&&!g.Overlap,"load lag compounded the cut");
                Poll(12.65,89,89,load:57);
                Require(g.SafetyCut&&g.Duty<=.25,"guard on lagging load");
                continue;
            }
            if(plateau){
                Poll(12,86,86);
                Poll(12.25,78,82);
                Poll(12.50,test=="newHigh"?87:86,test switch{"newHigh"=>87,"poorAgreement"=>83,_=>85},
                    driver:test=="driver");
                if(test=="return"){
                    Require(g.ContinuousReview&&g.FastPoll&&g.Duty==1&&g.Overlap&&!g.Extra&&!g.Cooling,
                        "healthy plateau should stay continuous during a fast check");
                    Poll(12.60,86,86);
                    Require(!g.ContinuousReview&&!g.FastPoll&&g.Overlap,"review repeated");
                    Poll(12.85,78,82);
                    Poll(13.10,86,85);
                    Require(!g.ContinuousReview&&!g.Overlap&&g.GentleWatch&&g.Duty==.95,"oscillation not paced");
                }else Require(!g.ContinuousReview&&!g.Tapering&&g.Duty<=.65,"unsupported return");
                continue;
            }

            // The older reading is still 88. Only one fresh pair may
            // confirm cooling. Its cooler temperature must not erase 88.
            Poll(12,88,87);
            Require(g.Tapering&&Math.Abs(g.Duty-.95)<1e-6,"missing initial taper");
            CoreChannels second=test switch{
                "lost"=>new(null,84,null),
                "emergency"=>new(limits.Core,limits.Core,null),
                "rest"=>new(90,90,null),
                "hotter"=>new(89,89,null),
                "disputed"=>new(88,84,null),
                _=>new(84,84,null)
            };
            Sample sample;
            try{
                sample=Poll(12.093,88,84,driver:test=="limited",retry:second);
            }catch(Stop e)when(e.Protection&&!e.Fault&&test is ("lost" or "emergency")){
                Require(retries==1,"loss or trip missed the fresh poll");
                continue;
            }
            Require(test is not ("lost" or "emergency"),"missing protective stop");
            Require(retries==1&&sample.CoreSources?.BeforeRetry is {Lhm:88,Nvml:84},
                "missing first reading or recheck");
            Require(sample.Temp==Math.Max(88,second.Lhm!.Value),"lost the hottest reading");
            if(test=="falling"){
                Require(g.Tapering&&g.Cooling&&!g.Rebound&&Math.Abs(g.Duty-.90)<1e-6,
                    "confirmed cooling must keep the original taper");
                Require(g.TaperDeadline<=12.360001,"recheck extended the taper deadline");
            }else if(test=="rest")Require(limits.Resting&&g.Duty==0,"missed 90 C pause");
            else Require(!g.Tapering&&g.Duty<=.25,"temperature or driver veto bypassed");
        }
        Console.WriteLine("Beta 1.0.12 corroborated falling edge, plateau and vetoes passed");
    }
}
