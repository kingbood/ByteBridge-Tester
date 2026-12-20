using ByteBridge;

static class Beta114CooldownTests {
    public static void Run(){
        static void Require(bool ok,string detail){
            if(!ok)throw new Exception("OpenGL cooldown · "+detail);
        }
        static Sample At(double t,double c,double load=1)=>new(t,"idle",c,Mhz:936,Load:load);
        static void Protected(Action a){
            try{a();}catch(Stop e)when(e.Protection&&!e.Fault){return;}
            throw new Exception("Missing protection during OpenGL cooldown");
        }
        var plan=new Plan("gpu",120){Level=1,Flow99=true,RenderWidth=1920,GpuMode=2};
        var report=new Report(plan){GraphicsApi="OpenGL",Vendor="NVIDIA"};
        var channels=new GpuCoreReadings(report);
        var limits=new GpuThermals(report,GpuPlatform.Mobile,localSaturation:true){CoreReadings=channels};
        channels.Observe(59,59,null);
        var paired=new GpuCooldown(limits,44);
        Require(paired.Target==60&&paired.Preferred==49,"44 °C reference");
        // A 59 °C restart would have qualified in 1.0.13.
        for(int i=0;i<55;i++)Require(!paired.Ready(At(i*.5,59)),"hot second pass");
        for(int i=55;i<61;i++)Require(!paired.Ready(At(i*.5,49)),"single dip");
        bool ready=false;
        for(int i=61;i<=66;i++)ready=paired.Ready(At(i*.5,49));
        Require(ready&&!paired.Fallback,"matched restart");
        paired.ConfirmStart(At(34,49));
        Protected(()=>paired.ConfirmStart(At(34,61)));
        Protected(()=>paired.ConfirmStart(At(34,49,60)));
        Protected(()=>paired.ConfirmStart(At(34,49) with{Temp=null}));
        Protected(()=>paired.ConfirmStart(At(34,49) with{Hotspot=limits.Hotspot}));
        var other=new GpuCooldown(limits,44);
        for(int i=90;i<110;i++)Require(!other.Ready(At(i*.5,59)),"early fallback");
        Require(other.Ready(At(55,59))&&other.Fallback,"safe late fallback");
        Require(!other.Ready(At(55.5,59,40))&&!other.Fallback,"load veto");
        Require(!other.Ready(At(56,59)),"rest requires new observations");
        Require(!other.Ready(At(56.5,61)),"hot fallback");
        var oem=new GpuThermals(report,GpuPlatform.Mobile,warning:80,localSaturation:true){CoreReadings=channels};
        var lower=new GpuCooldown(oem,59);
        Require(lower.Target==54&&lower.Preferred==54,"OEM limit");
        for(int i=100;i<120;i++)Require(!lower.Ready(At(i*.5,55)),"OEM fallback");
        var single=new GpuCooldown(limits);
        for(int i=0;i<=10;i++)ready=single.Ready(At(i*.5,59));
        Require(ready&&single.ReferenceC==null&&!single.Fallback,"standalone OpenGL");
        Protected(()=>single.Ready(At(7,59)));
        var stats=report.Results;
        stats["cooldownReferenceC"]=44;
        GpuCooldown.RecordComparison(report);
        Require(!stats.ContainsKey("cooldownMismatch"),"no invented idle");
        foreach(var (idle,fallback,mismatch) in new[]{(49,0,0),(59,1,1),(50,0,1),(49,1,1),(38,0,1)}){
            stats["idleC"]=idle;stats["cooldownFallback"]=fallback;
            GpuCooldown.RecordComparison(report);
            Require(stats["cooldownMismatch"]==mismatch&&stats["cooldownIdleDeltaC"]==idle-44,
                "comparison uses actual idle");
        }
        Console.WriteLine("Beta 1.0.14 paired GPU cooldown, fallback, OEM and late vetoes passed");
    }
}
