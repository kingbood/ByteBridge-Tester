using ByteBridge;

static class ContinuousTests {
    public static void Run(){
        int checks=0;
        void Require(bool good,string label){if(!good)throw new Exception(label);checks++;}
        var budget=new RenderBudget();
        budget.Advance(0,false,1);
        for(int i=1;i<=2000;i++){
            budget.Advance(i*.001,true,1);
            Require(budget.CanSubmit(1,true)&&!budget.CanSubmit(2,true)&&!budget.CanSubmit(1,false),
                "steady GPU work bounded by two events");
        }
        budget.Advance(2.001,false,.35);
        Require(!budget.CanSubmit(0,false),"a sharp thermal cut immediately pauses submission");
        budget.Advance(2.13,false,.35);
        Require(budget.CanSubmit(0,false),"heat limit does not deadlock polling");
        budget.Advance(2.23,true,.35);
        Require(!budget.CanSubmit(1,true)&&!budget.CanSubmit(0,true),"repay completed GPU work before credit");
        budget.Advance(3,false,.35);
        Require(budget.Remaining==0,"never bank negative debt");
        var hold=new RenderBudget();
        hold.Advance(0,false,.393);
        hold.Pause(.02,true);
        hold.Pause(.04,true);
        Require(!hold.CanSubmit(0,true)&&!hold.CanSubmit(1,true),"pause never starts work");
        Require(Math.Abs(hold.Remaining-.04*(1/.393-1))<1e-8,"charge pending draws at pre-hold duty");
        hold.Pause(.50,false);
        hold.Advance(.60,false,.393);
        Require(hold.CanSubmit(0,true)&&hold.Remaining==0,"no synthetic cut on resume at same duty");
        hold.Advance(.61,false,1,true);
        hold.Pause(.62,true);
        hold.Advance(.64,false,.35);
        Require(Math.Abs(hold.Remaining-.10)<1e-8,"brief hold cannot bypass a real thermal cut");
        hold.Advance(.75,false,.35);
        Require(hold.CanSubmit(0,false),"resume only after the remaining cooldown");
        var heatDebt=new RenderBudget();
        heatDebt.Advance(58,false,.08);
        heatDebt.Advance(58.25,true,.08);
        heatDebt.RebaseClock();
        heatDebt.Advance(2.8,false,.08);
        Require(!heatDebt.CanSubmit(0,true),"preserve thermal debt when starting measured rendering");
        heatDebt.Advance(2.88,false,.08);
        Require(heatDebt.CanSubmit(0,false),"cooling debt repaid in measured window");
        // Polling 1000 times instead of once cannot increase the duty allowance.
        foreach(int steps in new[]{1,10,1000}){
            var scheduled=new RenderBudget();
            scheduled.Advance(0,false,.6);
            for(int i=1;i<=steps;i++)scheduled.Advance(.15*i/steps,true,.6);
            Require(Math.Abs(scheduled.Remaining-.1)<1e-8,"charge elapsed work once");
            scheduled.Advance(.249,false,.6);
            Require(!scheduled.CanSubmit(0,true),"no early submission");
            scheduled.Advance(.251,false,.6);
            Require(scheduled.CanSubmit(0,true),"new batch after budget recovers");
        }
        // No real work is launched. The engine must check the sensor *before*
        // invoking another render callback, including on an auxiliary loss.
        var normal=new Sample(0,"idle",45,50,48,Load:40,Mhz:800);
        foreach(var unsafeSample in new[]{normal with{Temp=73},normal with{Temp=null},
                    normal with{MemoryC=null},normal with{Hotspot=86},normal with{Load=null}}) {
            var r=new Report(new Plan("gpu",1200){GpuMode=3,Level=1}){Model="mobile",Vendor="NVIDIA"};
            var limits=new GpuThermals(r,GpuPlatform.Mobile);
            int reads=0,steps=0;
            try{
                new Engine(r,_=>{},()=>{},limits).Run(()=>++reads==1?normal:unsafeSample,73,_=>"render",_=>{
                    steps++;throw new Exception("work after failed safety check");
                },continuous:true);
                throw new Exception("missing stop");
            }catch(Stop e) when(e.Protection){
                Require(reads==2&&steps==0,"no work under thermal or sensor failure");
            }
        }
        foreach(var platform in new[]{GpuPlatform.Desktop,GpuPlatform.Mobile,GpuPlatform.Unknown}){
            foreach(var mode in new[]{2,3}){
                var r=new Report(new Plan("gpu",1200){GpuMode=mode,Level=1,RenderWidth=1920});
                var limits=new GpuThermals(r,platform);
                var controller=new ContinuousGovernor(mode);
                Sample Read(int t,int temp=50,int load=25)=>normal with {
                    Sec=t,Phase=t<40?"gpuWarmup":"render",Temp=temp,Load=load,
                    Hotspot=mode==3?60:null,MemoryC=mode==3?57:null
                };
                for(int t=0;t<=45;t++){
                    controller.Observe(Read(t),limits,false);
                    if(t==0)Require(!controller.Extra&&controller.Duty<=.18,"cold start");
                    if(t==3)Require(controller.Extra&&controller.Duty<.60,"independent of pair latency or 60% budget");
                }
                double cap=mode==3?1:.9;
                Require(controller.Duty==cap&&controller.Extra&&!controller.Ready,"a high request is not measured utilization");
                controller.Observe(Read(46,55),limits,false);
                Require(!controller.Overlap&&controller.Cooling&&controller.Duty<=.55,"immediate response to a transient rise");
                controller.Observe(Read(47),limits,false);
                Require(controller.Duty==cap&&!controller.Cooling,"isolated transient must not ratchet budget down");
                var ripple=new ContinuousGovernor(mode);
                for(int t=0;t<45;t++)ripple.Observe(Read(t),limits,false);
                ripple.Observe(Read(45,53),limits,false);
                Require(ripple.Cooling&&!ripple.Overlap,"cut at a new hot peak");
                ripple.Observe(Read(46),limits,false);
                ripple.Observe(Read(47,53),limits,false);
                Require(!ripple.Cooling,"same small ripple inside cool envelope");
                for(int t=48;t<109;t++)ripple.Observe(Read(t),limits,false);
                ripple.Observe(Read(109,53),limits,false);
                Require(ripple.Cooling&&!ripple.Overlap,"thermal envelope expires");
                // Independent of the exact stop temperature and adapter model.
                var bursts=new ContinuousGovernor(mode);
                int cool=limits.Core-17,peak=limits.Core-11;
                Sample Burst(int t,int c)=>Read(t,c) with {Hotspot=mode==3?limits.Hotspot-20:null,MemoryC=mode==3?limits.Memory-20:null};
                for(int t=0;t<120;t++){
                    bool spike=t%6==4;
                    bursts.Observe(Burst(t,spike?peak:cool),limits,false);
                    Require(bursts.Duty<=GpuThermals.DutyCeiling(limits.Margin(Burst(t,spike?peak:cool)),true),"never exceed raw reserve");
                    if(t==4)Require(!bursts.Overlap&&bursts.Watching,"new six-degree peak must immediately reduce work");
                    if(t>60&&spike)Require(!bursts.Extra&&bursts.Ripple&&bursts.Duty<=GpuThermals.DutyCeiling(11,true),"bounded repeated peak");
                }
                Require(bursts.Duty==cap,"recovered spikes must not permanently suppress the ramp");
                for(int t=120;t<123;t++)bursts.Observe(Burst(t,peak),limits,false);
                Require(bursts.RiseCut&&!bursts.Overlap&&bursts.Duty<=.55,"persistent previously seen peak must reduce work");
                bursts.Observe(Burst(123,cool),limits,false);
                Require(bursts.Holding&&bursts.Cooling,"actual heat requires recovery time");
                for(int t=124;t<162;t++)bursts.Observe(Burst(t,cool),limits,false);
                bursts.Observe(Burst(162,peak+1),limits,false);
                Require(!bursts.Ripple&&!bursts.Overlap&&bursts.Duty<=.44+1e-8,"ten degrees left: no ripple exception");
                bursts.Observe(Burst(163,cool),limits,false);
                bursts.Observe(Burst(164,cool+8),limits,false);
                Require(bursts.RiseCut&&bursts.Cooling&&!bursts.Overlap,"severe jump must always cut immediately");
                bursts.Observe(Burst(170,cool),limits,false);
                bursts.Observe(Burst(171,peak),limits,false);
                Require(!bursts.Ripple&&bursts.Watching,"gap expires prior oscillations");
                if(mode==3){
                    var aux=new ContinuousGovernor(mode);
                    for(int t=0;t<48;t++)aux.Observe(Burst(t,t==45?peak:cool),limits,false);
                    aux.Observe(Burst(48,cool) with {MemoryC=limits.Memory-15},limits,false);
                    Require(aux.Watching&&!aux.Extra&&!aux.Overlap,"core peak cannot excuse a new memory jump");
                }
                for(int margin=11;margin<=13;margin++){
                    var moderate=new ContinuousGovernor(mode);
                    for(int t=0;t<45;t++)moderate.Observe(Read(t,limits.Core-margin),limits,false);
                    Require(moderate.Overlap&&!moderate.Extra&&moderate.Duty<=GpuThermals.DutyCeiling(margin,true),
                        "one additional draw within unchanged temperature cap");
                }
                // A new thermal excursion always vetoes growth. A very
                // short excursion must not rewrite future demand once
                // every sensor is back in a stable, cool range.
                var excursions=new ContinuousGovernor(mode);
                for(int t=0;t<120;t++){
                    int margin=t%6==4?9:15;
                    excursions.Observe(Burst(t,limits.Core-margin),limits,false);
                    if(margin==9)Require(excursions.Cooling&&!excursions.Overlap&&excursions.Duty<=.385,
                        "transient near the soft limit cuts work immediately");
                }
                Require(excursions.Duty==cap,"single warm samples cannot multiply the ramp down");
                for(int t=120;t<145;t++){
                    excursions.Observe(Burst(t,limits.Core-9),limits,false);
                    Require(!excursions.Overlap&&excursions.Duty<=.385,"sustained heat caps every poll");
                }
                excursions.Observe(Burst(145,cool),limits,false);
                Require(excursions.Holding&&!excursions.Overlap&&excursions.Duty<=.385,"thermal plateau requires cooldown");
                for(int t=146;t<170;t++){
                    double earlier=excursions.Duty;
                    excursions.Observe(Burst(t,cool),limits,false);
                    Require(excursions.Duty<=earlier+.0650001,"smooth recovery from sustained heat");
                }
                Require(excursions.Duty==cap,"recover after genuine cooling");
                excursions.Observe(Burst(170,cool+2),limits,false);
                excursions.Observe(Burst(171,cool+4),limits,false);
                Require(excursions.Watching&&!excursions.Overlap,"two successive two-degree rises must trigger a cut");
                double initialCut=excursions.Duty;
                excursions.Observe(Burst(172,cool+5),limits,false);
                excursions.Observe(Burst(173,cool+6),limits,false);
                Require(excursions.RiseCut&&!excursions.Extra&&excursions.Duty<=initialCut,"confirmed heat cannot increase the request");
                var coldRise=new ContinuousGovernor(mode);
                coldRise.Observe(Burst(0,cool),limits,false);
                coldRise.Observe(Burst(1,cool+8),limits,false);
                Require(coldRise.Duty<.18&&coldRise.RiseCut,"rapid rise cuts even the initial ramp");
                excursions.Observe(Burst(174,limits.Core-5),limits,false);
                excursions.Observe(Burst(175,cool),limits,false);
                Require(excursions.Duty<=.12&&excursions.Holding,"near-stop budget survives an isolated cooler reading");
                excursions.Observe(Burst(177,cool),limits,false);
                Require(!excursions.Overlap&&excursions.Duty<=.12&&excursions.Gap,"no work expansion over gap");
                for(int t=48;t<=50;t++)controller.Observe(Read(t,51,95),limits,false);
                Require(controller.Ready,"sustained readings required before warmup exit");
                controller.Observe(Read(51,55,80),limits,false);
                controller.Observe(Read(52,55,80),limits,false);
                Require(controller.Cooling&&!controller.Overlap&&!controller.Ready&&controller.Duty<=.55,"confirmed heat keeps the cut");
                controller.Observe(Read(53,limits.Core-4),limits,false);
                Require(controller.Duty<=.12&&!controller.Extra,"reserve must cap heat");
                controller.Observe(Read(60),limits,false);
                Require(!controller.Overlap&&controller.Duty<=.18,"sensor gap never earns duty");
                for(int t=61;t<=90;t++)controller.Observe(Read(t),limits,false);
                controller.Observe(Read(91),limits,true);
                Require(!controller.Overlap&&controller.Duty<=.35,"power or driver flag restricts submission");
                foreach(var phase in new[]{"gpuWarmup","render"}){
                    int reads=0;
                    try{
                        new Engine(r,_=>{},()=>{},limits).Run(()=>++reads==1?normal:normal with {Temp=limits.Core},
                            limits.Core,_=>phase,_=>throw new Exception("dispatch after overheating"),continuous:true);
                        throw new Exception("heat protection absent");
                    }catch(Stop e) when(e.Protection){Require(reads==2,"pre-dispatch thermal stop");}
                }
            }
        }
        var measured=new Report(new Plan("gpu",1200){GpuMode=2,Level=1,RenderWidth=1920});
        measured.Results["dxWarmupSec"]=59.38;
        for(int i=360;i<420;i++)measured.Samples.Add(new(i,"gpuWarmup",58,Load:100,Mhz:1000));
        for(int i=0;i<=601;i++)measured.Samples.Add(new(419.38+i,"render",55,Load:i<600?20:95,Mhz:850));
        Require(!GpuLoadEvidence.ProfileReached(measured)&&measured.Results["dxObservedSec"]==600&&
            measured.Results["dxProfileSec"]==0&&((long)measured.Results["dxMin0"]&127)==21,
            "neither calibration nor overrun earns load credit");
        // First real sample lies before the left edge, final one at
        // or beyond the right edge. No extrapolation through missing data.
        for(int ms=0;ms<10;ms++){
            double elapsed=58.5+ms*.001;
            double offset=GpuTiming.MeasurementOffset(elapsed);
            var full=new Report(measured.Plan);
            full.Results["dxWarmupSec"]=offset;
            full.Samples.Add(new(360+elapsed,"render",55,Load:70));
            for(int i=1;i<=600;i++)full.Samples.Add(new(360+offset+i,"render",55,Load:70));
            Require(GpuLoadEvidence.ProfileReached(full)&&full.Results["dxObservedSec"]==600&&
                full.Results["dxProfileLongestSec"]==600,"bracket full ten minutes without credit for warm-up");
            full.Samples[320]=full.Samples[320] with {Load=69};
            GpuLoadEvidence.Summarize(full);
            Require(full.Results["dxProfileSec"]==598&&full.Results["dxProfileLongestSec"]==319,"dip breaks uninterrupted result");
        }
        Console.WriteLine($"{checks} continuous graphics scheduling and safety checks passed");
    }
}
