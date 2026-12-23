using ByteBridge;
static class GpuThermalTests {
    public static void Run() {
        int count=0;
        void Require(bool good,string label) {if(!good)throw new Exception(label);count++;}
        void Protected(Action work,string label) {
            try {work();throw new Exception(label);}
            catch(Stop e) when(e.Protection){count++;}
        }
        GpuThermals Profile(string name,GpuPlatform platform=GpuPlatform.Desktop,int? warning=null,
            int? damage=null,uint? core=null,uint? memory=null,bool dual=false,string vendor="NVIDIA") {
            var r=new Report(new Plan("gpu",dual?60:1200){Combined=dual}){Model=name,Vendor=vendor};
            var policy=new GpuThermals(r,platform,warning,damage,core,memory);
            Require(r.Results["stopC"]==policy.Core&&r.Results["hotspotStopC"]==policy.Hotspot&&r.Results["vramStopC"]==policy.Memory,"record actual caps");
            return policy;
        }
        var mobile=Profile("GT 720M",GpuPlatform.Mobile);
        foreach(string name in new[]{"vram","compute","dx","gl","dx12","auto","rt","vulkan"}){
            var isolatedPlan=new Plan("gpu",60){LocalGpu=name,GpuMode=1,RenderWidth=name is "dx" or "gl" or "auto"?1920:0};
            var isolatedReport=new Report(isolatedPlan){Model="GT 720M"};
            var local=new GpuThermals(isolatedReport,GpuPlatform.Mobile);
            local.CoreReadings!.Observe(73,52,null);
            local.Check(new Sample(1,"render",50,50,50,Load:0),true);
            Protected(()=>local.Check(new Sample(1,"render",local.Core)),"local stop");
            Require(local.Standalone&&isolatedReport.Results["stopC"]==local.Core,"local guard");
            Protected(()=>local.Check(new Sample(1,"vram",null)),"lost sensors");
            Require(local.Core==100&&local.Hotspot==81&&local.Memory==77&&local.RestC==null,"standalone boundaries "+name);
            var desktopLocal=new GpuThermals(new Report(isolatedPlan),GpuPlatform.Desktop);
            Require(desktopLocal.Core==100&&desktopLocal.Hotspot==87&&desktopLocal.Memory==83,"desktop boundaries");
            var warm=new Sample(10,"render",99.9,80.9,76.9,Mhz:1000,Load:100);
            local.Check(warm,true);
            Protected(()=>local.Check(warm with{Hotspot=81}),"full hotspot stop");
            Protected(()=>local.Check(warm with{MemoryC=77}),"full memory stop");
            Protected(()=>GpuThermals.CheckSupervisor(105,isolatedPlan),"standalone supervisor");
            GpuThermals.CheckSupervisor(104.9,isolatedPlan);
            var before=warm with{Sec=9,Temp=54};
            isolatedReport.Samples.Add(before);
            int revoked=0;
            local.CoreReadings.SuspendSubmissions=()=>revoked++;
            local.CoreReadings.CheckBeforeTelemetry(local,99.9,80.9,76.9);
            Require(revoked==0,"no hidden stop on rapid rise");
            local.CoreReadings.CheckBeforeTelemetry(local,100,80.9,76.9);
            Require(revoked==1,"immediate stop on limit");
            isolatedReport.ObserveGpuSignals(warm with{Mhz=700,Load=0},before);
            new ThrottleMonitor(isolatedReport).Observe("test",new(true,true,true));
            GpuWarnings.ObservePower(isolatedReport,false);
            isolatedReport.AssertCorrect(3);
            isolatedReport.AssertCorrect(0);
            isolatedReport.Finish("diagnostic","end");
            Require(isolatedReport.State=="fault"&&isolatedReport.Errors==3&&
                new[]{"gpuTemperatureRise","gpuLoadZeroDrops","gpuPerformanceDrops","gpuPowerLost","gpuThrottleWarnings","gpuSensorDisagreement"}
                .All(k=>isolatedReport.Results[k]>0),"observations survive a mismatch");
        }
        {
            var plan=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920};
            var cycle=new Report(plan){Model="GT 720M"};
            var guard=new GpuThermals(cycle,GpuPlatform.Mobile,dualCycle:true);
            Require(guard.Core==100&&guard.TrackedStopC==100&&cycle.Results["gpuEmergencyC"]==105,"cycle thresholds");
            Sample Reading(double t)=>new(49.198,"vram",t,Mhz:936.56,Load:84);
            Protected(()=>guard.Check(Reading(73),true),"cold preflight preserved");
            guard.CoreReadings!.Observe(73,null,null);
            guard.Check(Reading(73));
            guard.CoreReadings.Observe(80,null,null);
            guard.Check(Reading(80));
            foreach(double t in new[]{47,54,60,67,73,77,83,89,99.9}){
                guard.CoreReadings.Observe(t,t,null);
                guard.Check(Reading(t));
            }
            Protected(()=>guard.Check(Reading(100)),"core stop");
            GpuThermals.CheckSupervisor(104.9,dualCycle:true);
            Protected(()=>GpuThermals.CheckSupervisor(105,dualCycle:true),"independent supervisor cutoff");
            Protected(()=>guard.Check(Reading(73) with{Temp=null}),"lost sensor");
            foreach(var reading in new[]{Reading(83) with{Load=null},Reading(83) with{Mhz=null}}){
                guard.Check(reading);
                cycle.ObserveGpuSignals(reading);
            }
            Require(cycle.Results["gpuLoadMissing"]==1&&cycle.Results["gpuClockMissing"]==1,"lost nonthermal metrics");
            Protected(()=>guard.Check(Reading(69) with{Hotspot=guard.Hotspot-5}),"hotspot reserve");
            Protected(()=>guard.Check(Reading(69) with{MemoryC=guard.Memory-5}),"memory reserve");
            guard.CheckRise(Reading(70),Reading(90));
            var board=new GpuThermals(new(plan),GpuPlatform.Mobile,warning:89,dualCycle:true);
            Require(board.Core==73,"respect a lower driver guard even at 73");
            Protected(()=>board.Check(Reading(73)),"device limit");
            guard.CoreReadings.Observe(88,80,null);
            guard.Check(Reading(88));
            Require(cycle.Results["gpuSensorDisagreement"]==1,"temperature disagreement warning lost");
            foreach(double t in new[]{79,82,84})guard.CoreReadings.Observe(t,t,null);
            cycle.Samples.Add(Reading(84) with{Phase="stress",Sec=359});
            GpuThermals Handoff(){
                var dx=new Report(DualEvidence.Window(plan,600)){GraphicsApi="DirectX 11",Model=cycle.Model};
                var active=new GpuThermals(dx,GpuPlatform.Mobile,localSaturation:true){CoreReadings=new(dx)};
                active.ContinueCompute(guard,cycle);
                return active;
            }
            var warm=Handoff();
            var sample=Reading(84) with{CoreSources=new(84,84,null),Phase="gpuWarmup"};
            for(int i=0;i<3;i++){
                warm.CoreReadings!.Observe(84,84,null);
                warm.CheckDirectXStart(sample);
            }
            warm.BeginFullQueue();
            warm.CheckDirectXStart(sample);
            warm.ObserveRest(sample);
            Require(warm.Tracked&&!warm.Resting,"warm OpenCL to DirectX without repeating cold preflight");
            var lost=Handoff();
            lost.CoreReadings!.Observe(84,null,null);
            Protected(()=>lost.CheckDirectXStart(sample),"handoff lost a sensor");
            foreach(var phase in new[]{"vram","stress","warmVram","bench"}){
                var result=new Report(plan);
                var limits=new GpuThermals(result,GpuPlatform.Mobile,dualCycle:true);
                int reads=0,steps=0;
                var engine=new Engine(result,_=>{},()=>{},limits);
                try{
                    engine.Run(()=>{
                        double c=reads++==0?60:73;
                        limits.CoreReadings!.Observe(c,c,null);
                        return Reading(c);
                    },limits.Core,_=>phase,_=>{
                        if(++steps==1){Thread.Sleep(40);return null;}
                        throw new OperationCanceledException();
                    });
                    throw new Exception("ignored cancellation");
                }catch(OperationCanceledException){}
                Require(steps==2&&reads==2&&result.Results["thermalBackoff"]==0&&
                    result.Results["computePeakC"]==73,"unpaced "+phase);
            }
        }
        {
            var profile=new Plan("gpu",1200){Level=1,GpuMode=2,RenderWidth=1920};
            var watch=new GpuSensorWindow();
            watch.Validate(0,.01,60);
            Require(watch.SubmitUntil==.2&&watch.StopAt==2,"sensor hold vs stop");
            // Slow polls cannot renew the age. Another fast reading can recover before 2 s.
            watch.Validate(.15,.698,60);
            Require(watch.Stale&&watch.SubmitUntil==.2&&watch.StopAt==2,"548 ms read after 150 ms");
            watch.Validate(.70,1.96,60);
            Require(watch.Stale&&watch.SubmitUntil==.2&&watch.StopAt==2,"second stale read");
            watch.Validate(1.97,1.999,60);
            Require(!watch.Stale&&watch.SubmitUntil>2&&watch.StopAt>3.9,"fresh before deadline");
            var expired=new GpuSensorWindow();
            expired.Validate(0,.01,60);
            expired.Validate(.15,.90,60);
            Protected(()=>expired.Validate(1.99,2,60),"exact timeout after stale reading");
            Protected(()=>new GpuSensorWindow().Validate(0,2,60),"first poll timeout");
            foreach(int delay in new[]{225,675,1200,2050}){
                var result=new Report(profile);
                var limits=new GpuThermals(result,GpuPlatform.Mobile,dualCycle:true);
                int polls=0,steps=0;
                var engine=new Engine(result,_=>{},()=>{},limits);
                Sample Read(){
                    if(++polls==2)Thread.Sleep(delay);
                    limits.CoreReadings!.Observe(55,55,null);
                    return new(0,"",55,Mhz:936,Load:88);
                }
                try{
                    engine.Run(Read,limits.Core,_=>"vram",_=>{
                        steps++;
                        throw new OperationCanceledException();
                    });
                    throw new Exception("unexpected completion");
                }catch(OperationCanceledException)when(delay<2000){
                    Require(steps==1&&polls>=3&&result.Samples.Count is 2 or 3,"no dispatch on stale poll, no duplicate sample");
                }catch(Stop e)when(delay>=2000&&e.Protection){
                    Require(steps==0&&e.Message==GpuSensorWindow.TimeoutMessage,"OpenCL watchdog timeout");
                }
            }
        }
        Sample probeSample=new(0,"idle",40);
        NotebookGuard.Check(probeSample,probeSample,mobile,true,true);
        var ready=probeSample with{Load=20,MemoryC=50,Hotspot=50};
        Require(RenderControl.Automatic([ready,ready,ready],mobile)==3,"automatic full");
        Require(RenderControl.Automatic([ready,ready with{Hotspot=null},ready],mobile)==2,"limited without hotspot");
        Require(RenderControl.Automatic([ready,ready with{Load=null},ready],mobile)==3,"load meter does not gate the plan");
        Require(RenderControl.Automatic([probeSample,probeSample,probeSample],mobile)==2,"temperature-only GPU keeps dual plan");
        Protected(()=>RenderControl.Automatic([ready,ready with{Temp=null}],mobile),"never without temperature");
        // Repeat the measured 720M peak and low load as a constant synthetic
        // input. We can check the scheduler, never infer what utilization
        // a real card will achieve from the duty budget.
        var scene=new LegacyRenderControl(2);
        var adaptive=new AdaptiveDuty(true);
        var compute=new AdaptiveDuty(true);
        for(int i=0;i<120;i++){
            var reading=new Sample(i,"render",62,Load:32.61);
            scene.Observe(reading,73,mobile);
            scene.PairCompleted(.144);
            adaptive.Observe(i,11,true);
            compute.Observe(i,11);
            Require(scene.Duty<=.851&&adaptive.Budget<=.851&&
                scene.Iterations==96&&scene.DrawBudget(true)==0,"moderate reserve keeps work bounded");
            if(i<5)Require(scene.Cooling&&adaptive.Cooling,"first dip holds both governors");
        }
        Require(!scene.Cooling&&!adaptive.Cooling&&scene.Duty>.84&&adaptive.Budget>.84,
            "stable 62/73 recovers, no endless cooldown");
        Require(compute.Cooling&&compute.Budget<.54,"OpenCL does not adopt renderer policy");
        scene.Observe(new Sample(120,"render",65,Load:30),73,mobile);
        adaptive.Observe(120,8,true);
        Require(scene.Cooling&&scene.Duty<.4&&adaptive.Cooling&&adaptive.Budget<.4,"rapid heat cuts work");
        scene.Observe(new Sample(121,"render",65,Load:null),73,mobile);
        Require(scene.Duty>0&&!scene.CanCreditSleep,"load gap does not halt a valid thermal sample");
        Protected(()=>scene.Observe(new Sample(121,"render",null,Load:65),73,mobile),"lost core under stress");
        Protected(()=>scene.Observe(new Sample(121,"render",73,Load:65),73,mobile),"mobile limit under stress");
        Protected(()=>adaptive.Observe(121,double.NaN,true),"invalid thermal reading");
        // A mobile sensor alternating by two degrees used to renew a
        // five-second hold on every second reading, indefinitely.
        var oscillating=new LegacyRenderControl(2);
        var ramp=new AdaptiveDuty(true);
        void Feed(int t,int temp){
            oscillating.Observe(new Sample(t,"render",temp,Load:31),73,mobile);
            ramp.Observe(t,73-temp,true);
            oscillating.PairCompleted(.148);
        }
        for(int t=0;t<100;t++){
            Feed(t,60+2*(t%2));
            if(t is >=1 and <=5)Require(oscillating.Cooling&&ramp.Cooling,"first two-degree increase held");
            if(t>=6)Require(!oscillating.Cooling&&!ramp.Cooling,"repeated peak must not renew cooling");
        }
        Require(Math.Min(oscillating.Duty,ramp.Budget)>=.84,"both budgets recover after oscillation");
        Require(oscillating.CanOverlap(99,.61,11)&&!oscillating.CanOverlap(99,.59,11)
            &&!oscillating.CanOverlap(99,.7,10),"overlap only after ramp and with reserve");
        oscillating.PairCompleted(.24);
        Require(!oscillating.CanOverlap(99,.85,11),"stall immediately disables queue");
        for(int t=100;t<=106;t++)Feed(t,59);
        Feed(107,60);
        Feed(108,61);
        Require(oscillating.Cooling&&ramp.Cooling&&!oscillating.CanOverlap(108,.7,12),
            "sustained cooling rearms the two-degree guard, even in one-degree steps");
        Feed(115,61);
        Require(oscillating.Cooling&&ramp.Cooling,"sensor gap restarts recovery");
        for(int t=116;t<125;t++)Feed(t,64);
        Require(oscillating.Cooling&&ramp.Cooling&&ramp.Budget<=.41,"nine-degree reserve cannot recover");
        var fresh=new LegacyRenderControl(2);
        fresh.Observe(new Sample(0,"render",59,Load:31),73,mobile);
        for(int i=0;i<3;i++)fresh.PairCompleted(.025);
        Require(!fresh.CanOverlap(1,.70,14),"wait for four retired pairs");
        fresh.PairCompleted(.025);
        Require(fresh.CanOverlap(1,.70,14),"queue eligible after four retired pairs");
        fresh.PairCompleted(.20);
        Require(!fresh.CanOverlap(1,.70,14),"unstable latency drops queued work");
        // A recovered single reading at 55 -> 58 -> 55 must not ratchet
        // down either governor. Repeated sustained heat must still back off.
        var mobileRamp=new AdaptiveDuty(true);
        var mobileRender=new LegacyRenderControl(2);
        void Tick(int sec,int temp){
            mobileRamp.Observe(sec,73-temp,true);
            mobileRender.Observe(new Sample(sec,"render",temp,Load:22),73,mobile);
            mobileRender.PairCompleted(.145);
        }
        for(int t=0;t<120;t++){
            bool jump=t%7==4;
            Tick(t,jump?58:55);
            if(jump)Require(mobileRamp.Watching&&mobileRamp.Cooling&&mobileRamp.Budget<=.55&&
                mobileRender.Cooling&&!mobileRender.CanOverlap(t,.9,15),"immediate temporary cut on isolated rise");
            else Require(!mobileRamp.Cooling&&!mobileRender.Cooling,"isolated rise resolves on fresh rebound");
        }
        Require(mobileRamp.Budget>.9&&mobileRender.Duty==.9,"three-degree oscillation can still recover");
        Tick(120,58);Tick(121,58);
        Require(!mobileRamp.Watching&&mobileRamp.Cooling&&mobileRamp.Budget<=.55&&
            mobileRender.Cooling&&mobileRender.Duty<=.4,"sustained rise locks in the cut");
        Tick(122,55);
        Require(mobileRamp.Cooling&&mobileRender.Cooling,"confirmed heat keeps five second hold");
        for(int t=123;t<180;t++)Tick(t,55);
        Tick(180,59);Tick(181,62);
        Require(mobileRamp.Cooling&&!mobileRamp.Watching&&mobileRamp.Budget<=.31&&
            mobileRender.Cooling,"second jump compounds cut");
        for(int t=182;t<260;t++)Tick(t,55);
        Tick(260,58);Tick(264,55);
        Require(mobileRamp.Cooling&&!mobileRamp.Watching&&mobileRender.Cooling,"gap cannot clear pending heat");
        for(int t=265;t<330;t++)Tick(t,55);
        Tick(330,60);
        Require(!mobileRamp.Watching&&mobileRamp.Cooling&&mobileRender.Cooling,"large jump bypasses watch");
        for(int t=331;t<400;t++)Tick(t,58);
        Tick(400,61);
        Require(!mobileRamp.Watching&&mobileRamp.Cooling&&mobileRender.Cooling,"no watch at twelve-degree reserve");
        var nonRender=new AdaptiveDuty(true);
        nonRender.Observe(0,18);nonRender.Observe(1,15);nonRender.Observe(2,18);
        Require(!nonRender.Watching&&nonRender.Cooling,"compute still holds on any rapid rise");
        // A 73 C limit and a core falling from 70 to 61 C never leave
        // the cooling band. Only the post-render memory pass may recover.
        var warmDuty=new AdaptiveDuty(true);
        var coldDuty=new AdaptiveDuty(true);
        for(int i=0;i<152;i++) {
            double margin=i<20?3:i<50?7:12;
            warmDuty.Observe(i*.8,margin,warmMemory:true);
            coldDuty.Observe(i*.8,margin);
            Require(warmDuty.Cooling && warmDuty.Budget<=Math.Min(.32,GpuThermals.DutyCeiling(margin)),
                "warm recovery keeps the sensor cap and conservative dispatch");
            Require(coldDuty.Budget==.02,"no change to cold or compute stages");
            if(i==26)Require(warmDuty.Budget==.02,"wait for five seconds of readings");
            if(i==49)Require(Math.Abs(warmDuty.Budget-.16)<1e-8,"limited recovery at seven degrees");
        }
        Require(warmDuty.Budget==.32,"post-render memory no longer stuck at two percent");
        warmDuty.Observe(122,3,warmMemory:true);
        Require(warmDuty.Budget==.02,"immediate cut on renewed heating");
        for(int i=123;i<=127;i++)warmDuty.Observe(i,10,warmMemory:true);
        warmDuty.Observe(129,10,warmMemory:true);
        Require(warmDuty.Budget==.02,"sensor gap resets recovery");
        for(int i=130;i<=133;i++)warmDuty.Observe(i,10,warmMemory:true);
        warmDuty.Observe(134,8,warmMemory:true);
        warmDuty.Observe(135,8,warmMemory:true);
        Require(warmDuty.Budget==.02,"renewed heat resets recovery");
        Protected(()=>warmDuty.Observe(136,0,warmMemory:true),"warm memory limit still enforced");
        Protected(()=>warmDuty.Observe(136,double.NaN,warmMemory:true),"warm memory needs valid sensors");
        // A 3 C margin used to impose 49 times the step cost as sleep.
        // Observe actual Run dispatch, including cancellation and safety gates.
        foreach(string phase in new[]{"vram","warmVram"}){
            var result=new Report(new Plan("gpu",1200){GpuMode=2});
            int reads=0,steps=0;
            Sample Read()=>new(0,"",reads++==0?60:70,Load:0);
            var engine=new Engine(result,_=>{},()=>{},mobile);
            try{
                engine.Run(Read,73,_=>phase,_=>{
                    if(++steps==1){Thread.Sleep(40);return null;}
                    throw new OperationCanceledException();
                });
                throw new Exception("VRAM ignored cancellation");
            }catch(OperationCanceledException){}
            Require(steps==2&&reads==2&&result.Results["thermalBackoff"]==0&&
                result.Results.GetValueOrDefault("warmVramWaitSec")==0,"VRAM not duty paced");
            foreach(double? missingOrHot in new double?[]{null,73}){
                reads=0;
                var stopped=new Engine(new Report(new Plan("gpu",1200){GpuMode=2}),_=>{},()=>{},mobile);
                Protected(()=>stopped.Run(()=>new Sample(0,"",reads++==0?60:missingOrHot,Load:0),
                    73,_=>phase,_=>throw new Exception("unsafe VRAM dispatch")),"memory guard");
            }
        }
        var pacer=new RenderPacing();
        for(int i=0;i<8;i++)Require(pacer.ExtraDelay(.135,.60,false)==0,"single pair uses ordinary wait");
        double Slot(double cost)=>cost/.6+pacer.ExtraDelay(cost,.60,true);
        Require(Math.Abs(Slot(.042)-.225)<1e-8,"fast retire cannot triple queue submission rate");
        pacer.Observe(true);
        Require(Math.Abs(Slot(.020)-.225)<1e-8,"one low sensor sample cannot erase pacing");
        pacer.Observe(true);
        Require(Math.Abs(Slot(.020)-.225*.97)<1e-8,"pace eases once per low reading");
        pacer.Observe(false);
        Require(Math.Abs(Slot(.020)-.225*.97)<1e-8,"no faster submissions without fresh headroom");
        Require(Slot(.205)>=.205/.6,"slow step never gets a shortened wait");
        Require(pacer.ExtraDelay(.002,.60,false)==0&&Slot(.020)>.2,"drain is not a cheap ordinary pair");
        for(int i=1;i<=200;i++){
            var budget=GpuThermals.DutyCeiling(i/10d,true);
            Require(budget>=GpuThermals.DutyCeiling((i-1)/10d,true)&&budget<=1&&
                (i>50||budget<=.12),"monotone renderer cap and reserve");
        }
        var selected=new Report(new Plan("gpu",1200){GpuMode=1});
        selected.SelectGpuLoad(3);
        Require(selected.Plan.GpuMode==3&&selected.Results["dxMode"]==3,"actual plan in report");
        Sample Legacy(double t)=>new(t,"render",49,Mhz:800,Load:75);
        GpuPulse Warm(){
            var pulse=new GpuPulse(39);
            for(int i=0;i<=31;i++)pulse.Observe(Legacy(i),mobile,.84,false);
            return pulse;
        }
        var burst=Warm();
        Require(burst.Count==1&&burst.Budget(31)==.84&&burst.Budget(35)==1&&burst.Budget(39)==0,"720M short ramp and cutoff");
        for(int i=32;i<=106;i++)burst.Observe(Legacy(i) with{Temp=i>=85?50:49},mobile,.84,false);
        Require(burst.Count==1,"recovery and fresh stable interval");
        for(int i=107;i<=115;i++)burst.Observe(Legacy(i) with{Temp=i>=85?50:49},mobile,.84,false);
        Require(burst.Count==2,"rearmed after cooldown");
        for(int i=116;i<=275;i++)burst.Observe(Legacy(i) with{Temp=50},mobile,.84,false);
        Require(burst.Count==2&&!burst.Active,"do not repeat with a stuck temperature");
        foreach(var bad in new[]{Legacy(32) with{Temp=51},Legacy(32) with{Mhz=620},Legacy(32) with{Mhz=null},
            Legacy(32) with{Temp=null},Legacy(32) with{Load=null},Legacy(32) with{Load=40},Legacy(34),
            Legacy(32) with{Hotspot=mobile.Hotspot-12},Legacy(32) with{MemoryC=mobile.Memory-12}}){
            var pulse=Warm();pulse.Observe(bad,mobile,.84,false);
            Require(!pulse.Active&&pulse.Budget(33)==0,"stop boost on missing or unstable readings");
        }
        var inhibited=Warm();inhibited.Observe(Legacy(32),mobile,.84,true);
        Require(!inhibited.Active,"inhibit on throttling or frame stall");
        var flat=new GpuPulse(49);
        for(int i=0;i<80;i++)flat.Observe(Legacy(i),mobile,.84,false);
        Require(flat.Count==0,"no thermal response");
        var ivy=CpuThermometry.Select("GenuineIntel",0x306a9,0,32,65);
        Require(ivy.CoolingTarget(105u<<16,0x80340000,53)==105,"package target confirmed");
        Require(ivy.CoolingTarget((105u<<16)|(5u<<24),0x80340000,53)==100,"activation offset");
        Require(ivy.CoolingTarget(105u<<16,0x80340000,40)==null &&
            ivy.CoolingTarget(105u<<16,0x00340000,53)==null && ivy.CoolingTarget(0,0x80340000,53)==null,"reject inconsistent limit");
        Require(NotebookGuard.PairCpu(105)==70 && NotebookGuard.PairCpu(100)==65 && NotebookGuard.PairCpu(95)==60 &&
            NotebookGuard.PairCpu(null)==60 && NotebookGuard.PairCpu(105,false)==60,"adaptive and fallback");
        NotebookGuard.Check(probeSample with{Temp=61.99},probeSample,mobile,true,true,target:105);
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=62},probeSample,mobile,true,true,target:105),"adaptive reserve");
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=70},probeSample,mobile,true,false,target:105),"adaptive stop");
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=53},probeSample,mobile,true,true,target:null),"fallback reserve");
        var low=Profile("Mobile",GpuPlatform.Mobile,warning:75);
        Require(NotebookGuard.PairGpu(low)==59,"mobile driver lower bound");
        Protected(()=>NotebookGuard.Check(probeSample,probeSample with{Temp=51},low,true,true,target:105),"GPU reserve");
        Protected(()=>NotebookGuard.Check(probeSample,probeSample with{Temp=59},low,true,false,target:105),"GPU stop");
        NotebookGuard.Check(probeSample with{Temp=51.99},probeSample,mobile,true,true);
        NotebookGuard.Check(probeSample with{Temp=52},probeSample,mobile,false,true);
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=52},probeSample,mobile,true,true),"paired reserve");
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=52},probeSample,mobile,false,true,hasMargin:false),"no margin reserve");
        Require(NotebookGuard.StartIssue(probeSample,probeSample with{Hotspot=mobile.Hotspot-8},mobile,true)!.Contains("Горячая точка"),"hotspot identified");
        Require(NotebookGuard.StartIssue(probeSample,probeSample with{MemoryC=mobile.Memory-8},mobile,true)!.Contains("Видеопамять"),"memory identified");
        Require(NotebookGuard.StartIssue(probeSample,probeSample with{Temp=mobile.Core-8},mobile,true)!.Contains("Видеокарта"),"gpu identified");
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=null},probeSample,mobile,false,true),"CPU preflight");
        Protected(()=>NotebookGuard.Check(probeSample,probeSample with{Temp=null},mobile,true,false),"GPU missing");
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=60},probeSample,mobile,true,false),"paired CPU cap");
        Protected(()=>NotebookGuard.Check(probeSample,probeSample with{Temp=65},mobile,true,false),"paired GPU cap");
        Protected(()=>NotebookGuard.Check(probeSample,probeSample,mobile,true,false,probeSample,probeSample with{Hotspot=50}),"lost hotspot");
        Protected(()=>NotebookGuard.Check(probeSample with{Temp=49},probeSample,mobile,true,false,probeSample,probeSample),"sudden rise");
        foreach(var name in new[]{"NVIDIA GeForce GT 720M","GTX 980M","RTX 4080 Laptop GPU","RTX 2080 Max-Q","Radeon RX 6800M","Radeon RX 7600S","Intel Arc A770M","GeForce MX350"})
            Require(GpuThermals.Detect(name,1,[3],false)==GpuPlatform.Mobile,name);
        Require(GpuThermals.Detect("RX 7900 XT",1,[0x8a],false)==GpuPlatform.Mobile,"locked chassis");
        Require(GpuThermals.Detect("RTX 4070",1,[3],true)==GpuPlatform.Mobile,"battery wins");
        Require(GpuThermals.Detect("RTX 4070",0,[],false)==GpuPlatform.Unknown,"unknown");
        Require(GpuThermals.Detect("RTX 4070",1,[3],false)==GpuPlatform.Desktop,"tower");
        Require(GpuThermals.DeciC(859)==85&&GpuThermals.DeciC(0)==null&&GpuThermals.DeciC(85)==null&&GpuThermals.DeciC(uint.MaxValue)==null,"no unit confusion");
        Require(Profile("GeForce RTX 5070").Core==75&&Profile("RTX 5080").Core==78&&Profile("RTX 5090").Core==80,"desktop SKU");
        Require(Profile("RTX 4070",GpuPlatform.Mobile).Core==73,"no desktop fallback on notebook");
        Require(Profile("GT 720M",GpuPlatform.Mobile,warning:82).Core==72,"notebook OEM");
        Require(Profile("RTX 5090",core:81).Core==74,"NVML wins");
        Require(Profile("Sapphire Radeon",warning:78,damage:110,vendor:"AMD").Core==71,"driver warning wins");
        Require(Profile("Arc",warning:95,damage:85,vendor:"Intel").Core==73,"stricter of conflicting caps");
        Require(Profile("Unknown",damage:115).Core==76,"damage threshold cannot authorize high load");
        var p=Profile("GT 720M",GpuPlatform.Mobile,memory:87);
        Require(p.Core==73&&p.Hotspot==86&&p.Memory==77,"mobile VRAM limit");
        var safe=new Sample(0,"render",46,55,50,Load:40);
        p.Check(safe,true);
        foreach(var bad in new[]{safe with{Temp=73},safe with{Hotspot=86},safe with{MemoryC=77},safe with{Hotspot=105},safe with{Temp=null},safe with{Temp=double.NaN}}) {
            Protected(()=>p.Check(bad),"probe");
            Protected(()=>new LegacyRenderControl(1).Observe(bad,p.Core,p),"3D");
            var r=new Report(new Plan("gpu",1200));
            int reads=0;
            Protected(()=>new Engine(r,_=>{},()=>{},p).Run(()=>reads++==0?safe:bad,p.Core,_=>"vram",_=>throw new Exception("dispatched after trip")),"OpenCL");
        }
        Protected(()=>p.Check(safe with{MemoryC=69},true),"VRAM start");
        Protected(()=>RenderControl.CheckStart(3,safe with{Hotspot=74},p.Core,p),"intensive headroom");
        Protected(()=>p.CheckRise(safe,safe with{Hotspot=77}),"rapid auxiliary rise");
        var throttled=new LegacyRenderControl(2);
        throttled.Observe(safe with{MemoryC=72},p.Core,p);
        Require(throttled.Cooling&&!throttled.CanCreditSleep&&GpuThermals.DutyCeiling(5)<=.12,"back off before trip");
        var dual=Profile("RTX 4070",GpuPlatform.Mobile,dual:true);
        Protected(()=>dual.Check(safe with{Hotspot=82}),"mobile cap");
        foreach(var platform in Enum.GetValues<GpuPlatform>())
            foreach(bool combined in new[]{false,true})
                for(int t=40;t<=145;t++){
                    var limits=Profile("RX",platform,t,t,(uint)t,(uint)t,combined,"AMD");
                    Require(limits.Core<=t-7&&limits.Memory<=t-7&&limits.Core<=(combined?72:80)&&limits.Hotspot<=(combined?85:92)&&limits.Memory<=(combined?80:88),"never weaken global protection");
                }
        Console.WriteLine($"{count} GPU thermal profile, adapter, chassis, reserve and cutoff checks passed");
    }
}
