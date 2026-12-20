using ByteBridge;
static class Beta108Tests {
    static readonly Plan plan=new("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
    static void Protected(Action action,string test){
        try{action();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
        throw new Exception("Protection missing: "+test);
    }
    public static void Run(){
        foreach(string test in new[]{"flat","step","reheat","extreme","lost","delay","hot","vram","hotspot","driver","clock","diverge","rise","end"}){
            var r=new Report(plan){GraphicsApi="DirectX 11",Vendor="NVIDIA"};
            var channels=new GpuCoreReadings(r);
            var limits=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
            limits.BeginSustained();
            var regulator=new SustainedGovernor(2);
            Sample? last=null;
            void Poll(double time,double? a,double? b,bool driver=false,double mhz=936,double? memory=null,double? hot=null){
                var s=new Sample(time,"render",a.HasValue&&b.HasValue?Math.Max(a.Value,b.Value):a,
                    Mhz:mhz,Load:99,Hotspot:hot,MemoryC:memory);
                channels.Observe(a,b,null);
                limits.Check(s);limits.ObserveRest(s,last);
                if(last!=null)limits.CheckRise(last,s);
                s=s with{GpuCooling=limits.Resting};
                regulator.Observe(s,limits,driver||s.GpuCooling,driver);
                if(limits.Resting&&(regulator.Duty!=0||regulator.Overlap||regulator.Extra))throw new Exception("Hot dispatch");
                if(regulator.Duty>GpuThermals.DutyCeiling(limits.Margin(s),true))throw new Exception("Limit bypass");
                last=s;
            }
            for(int i=1;i<=16;i++)Poll(i*.25,52+i%2,52+i%2);
            if(!limits.Tracked||!regulator.Overlap)throw new Exception("No continuous grant");
            switch(test){
                case "flat":
                    var budget=new RenderBudget();
                    for(int i=1;i<=480;i++){
                        Poll(4+i*.25,52+i%2,52+i%2);
                        budget.Advance(i*.25,true,regulator.Duty,regulator.Overlap);
                        if(regulator.Duty!=1||!regulator.Overlap||!budget.CanSubmit(1,true))
                            throw new Exception("Pacing on a safe plateau");
                    }
                    break;
                case "step": case "reheat":
                    // Last two samples of the 1.0.7 run. Only the readings
                    // AFTER this edge are synthetic.
                    Poll(4.221,65,68);
                    if(!limits.VerifyingRise||!limits.Resting||limits.QuickRiseCheck)throw new Exception("Unverified spike");
                    if(test=="reheat"){Protected(()=>Poll(4.45,72,72),test);break;}
                    for(int i=1;i<=18;i++)Poll(4.221+i*.25,52,52);
                    if(limits.Resting||regulator.Duty!=1)throw new Exception("No recovery");
                    break;
                case "extreme":Protected(()=>Poll(4.22,69,69),test);break;
                case "lost":Protected(()=>Poll(4.25,null,null),test);break;
                case "delay":Protected(()=>Poll(6,54,54),test);break;
                case "hot":Protected(()=>Poll(4.25,limits.Core,limits.Core),test);break;
                case "hotspot":Protected(()=>Poll(4.25,52,52,hot:limits.Hotspot),test);break;
                case "vram":Protected(()=>Poll(4.25,52,52,memory:limits.Memory),test);break;
                case "driver": case "clock":
                    Poll(4.25,52,52,test=="driver",test=="clock"?500:936);
                    if(regulator.Overlap||regulator.Duty>.25)throw new Exception("Driver veto");
                    break;
                case "diverge":Protected(()=>Poll(4.25,50,61),test);break;
                case "rise":
                    for(int i=1;i<=6;i++)Poll(4+.25*i,52+3*i,52+3*i);
                    if(regulator.Duty==1||!regulator.PredictedHeat)throw new Exception("Missed upward trend");
                    break;
                case "end":Protected(()=>Poll(3.99,51,51),test);break;
            }
        }
        foreach(var mode in new[]{"lost","stale","cancel","hung","hot","dispute"})Session(mode);
    }
    static void Session(string mode){
        var r=new Report(plan){GraphicsApi="DirectX 11",Vendor="NVIDIA"};
        r.Results["dxFlow99"]=1;
        var frames=new Report(plan);
        var limits=new GpuThermals(r,GpuPlatform.Mobile,localSaturation:true);
        var channels=limits.CoreReadings=new GpuCoreReadings(r);
        using var waiting=new ManualResetEventSlim();
        using var parallel=new ManualResetEventSlim();
        int reads=0,draws=0;
        Sample Read(){
            if(++reads==3&&mode!="hung"){
                waiting.Set();
                if(!parallel.Wait(1000))throw new Exception("Render pump blocked by polling");
                if(mode=="stale")Thread.Sleep(740);
                if(mode=="hot"){
                    channels.CheckBeforeTelemetry(limits,limits.Core,null,null);
                    if(frames.CanSubmitGraphics?.Invoke()==true)throw new Exception("Grant survived emergency");
                    return new(0,"",limits.Core,Mhz:936,Load:99);
                }
                if(mode=="dispute"){
                    for(int i=0;i<5;i++)channels.Observe(55+i%2,55+i%2,null);
                    var sample=new Sample(0,"",61,Mhz:936,Load:99){CoreSources=new(61,55,null)};
                    return channels.Resolve(sample,limits,()=>{
                        if(frames.CanSubmitGraphics?.Invoke()==true)throw new Exception("Draw during retry");
                        return sample with{Temp=limits.Core};
                    });
                }
                return new(0,"",null,Mhz:936,Load:99);
            }
            return new(0,"",55,Mhz:936,Load:99);
        }
        bool Warm(double duty,bool drain,bool extra,bool overlap){
            if(mode=="cancel")throw new OperationCanceledException();
            if(mode=="hung"){Thread.Sleep(1650);return false;}
            if(duty>0){
                draws++;
                if(waiting.IsSet)parallel.Set();
            }
            Thread.Sleep(2);
            return false;
        }
        void Run()=>new Engine(r,_=>{},()=>{},limits).Sustained(frames,Read,(_,_,_,_,_)=>throw new Exception("Premature draw"),Warm);
        if(mode=="cancel"){
            try{Run();throw new Exception("Ignored cancellation");}catch(OperationCanceledException){}
        }else{
            // The hung renderer must be caught by its monitor, without waiting
            // for the sensors to go bad.
            Protected(Run,mode);
            if(mode!="hung"&&(draws==0||!parallel.IsSet))throw new Exception("No background polling");
        }
        if(frames.CanSubmitGraphics!=null||r.Results.ContainsKey("activeSec")||r.Results.ContainsKey("dxPairsVerified")||Engine.AllowOpenGl(r))throw new Exception("Invalid second run");
    }
}
