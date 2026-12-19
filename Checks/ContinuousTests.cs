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
                for(int t=48;t<56;t++)ripple.Observe(Read(t),limits,false);
                ripple.Observe(Read(56,53),limits,false);
                Require(ripple.Cooling&&!ripple.Overlap,"thermal envelope expires");
                for(int margin=11;margin<=13;margin++){
                    var moderate=new ContinuousGovernor(mode);
                    for(int t=0;t<45;t++)moderate.Observe(Read(t,limits.Core-margin),limits,false);
                    Require(moderate.Overlap&&!moderate.Extra&&moderate.Duty<=GpuThermals.DutyCeiling(margin,true),
                        "one additional draw within unchanged temperature cap");
                }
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
        Console.WriteLine($"{checks} continuous graphics scheduling and safety checks passed");
    }
}
