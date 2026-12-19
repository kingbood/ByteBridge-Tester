namespace ByteBridge;

// The asynchronous queue has its own wall-time meter. Readback latency
// must not veto submissions. Only fresh telemetry may grow this budget.
// The budget is NOT GPU utilization and never goes into load evidence.
public sealed class ContinuousGovernor(int mode) {
    readonly int target=mode==3?90:70;
    readonly double ceiling=mode==3?1:.90;
    double holdUntil,request=.18,loadTrend;
    int stable;
    int repeats;
    Sample? previous,baseline,peak;
    readonly Queue<Sample> recovered=new();
    public double Duty {get;private set;}=.18;
    public bool Cooling {get;private set;}
    public bool Watching {get;private set;}
    public bool Overlap {get;private set;}
    public bool Extra {get;private set;}
    public bool Ready=>stable>=3;
    public bool RiseCut {get;private set;}
    public bool Ripple {get;private set;}
    public bool Gap {get;private set;}
    public bool Holding {get;private set;}

    // Track rises independently. A cooler hotspot must never hide a
    // simultaneous rise on the core or memory sensor.
    static double Rise(Sample s,Sample prior)=>Math.Max(s.Temp!.Value-prior.Temp!.Value,
        Math.Max(s.Hotspot-prior.Hotspot??0,s.MemoryC-prior.MemoryC??0));

    public void Observe(Sample s,GpuThermals limits,bool limited) {
        limits.Check(s);
        RenderControl.CheckSensors(mode,s);
        double margin=limits.Margin(s), now=s.Sec, dt=now-(previous?.Sec??now);
        Gap=dt>1.5||dt<=0||!double.IsFinite(dt);
        if(Gap||limited){
            recovered.Clear();
            baseline=peak=null;
        }
        while(recovered.TryPeek(out var old)&&now-old.Sec>60)recovered.Dequeue();

        double rise=previous==null?0:Rise(s,previous);
        // Remember only peaks which actually recovered in one or two
        // samples. A return inside that same envelope may hold the ramp,
        // never increase it. Confirm sustained heating even on a repeat.
        if(baseline!=null&&Rise(s,baseline)<=1){
            if(limits.Margin(peak!)>=11)recovered.Enqueue(peak!);
            baseline=peak=null;
        }
        Ripple=false;
        if(!Gap&&!limited&&baseline==null&&rise>=3){
            baseline=previous;
            peak=s;
            repeats=0;
            foreach(var p in recovered){
                if(s.MemoryC.HasValue!=p.MemoryC.HasValue||s.Hotspot.HasValue!=p.Hotspot.HasValue)continue;
                if(Rise(s,p)<=0&&++repeats==2)break;
            }
        }
        if(baseline!=null){
            // A learned oscillation may stay level briefly. Never treat a
            // fresh rise, a hotter peak or a reduced reserve as a repeat.
            if(margin<11||Rise(s,peak!)>0||rise>=8)repeats=0;
            // Each prior recovery allows at most one poll at the same
            // peak. Two polls and 1.4 s are absolute upper bounds.
            Ripple=repeats>0&&now-peak!.Sec<1.4;
            if(Ripple)repeats--;
        }
        bool hot=margin<=9;
        // An unfamiliar jump cuts the live budget at once. Only carry it
        // into the steady request when it persists, is severe or gets hot.
        // This avoids multiplying by .55 every time a short spike returns.
        RiseCut=rise>=8||baseline!=null&&
            (hot||Rise(s,baseline)>=8||now-peak!.Sec>=1.4);
        if(hot||rise>=8)recovered.Clear();
        if(RiseCut)baseline=peak=null;
        Watching=baseline!=null&&!Ripple;
        if(RiseCut||hot||limited||Gap)
            holdUntil=Math.Max(holdUntil,now+(RiseCut||hot||limited?4:1.5));
        if(RiseCut)request=Math.Max(.08,request*.55);
        if(hot)request=Math.Min(request,Math.Max(.08,(margin-2)*.055));
        if(limited)request=Math.Min(request,.35);
        if(Gap)request=Math.Min(request,.18);
        Holding=now<holdUntil;
        Cooling=hot||RiseCut||Watching||Holding||Gap||limited;
        double cap=GpuThermals.DutyCeiling(margin,true);
        // Smooth only utilization feedback, never temperatures or evidence.
        // On a slow GPU, a single meter window can contain one more draw
        // than its neighbours. Don't chase it with a large opposing step.
        double load=s.Load!.Value;
        loadTrend=Gap||limited?load:loadTrend+(load-loadTrend)*(1-Math.Exp(-dt/2));
        if(!Cooling){
            double step=Math.Min(1,dt);
            if(mode==2&&load>85){
                if(loadTrend>85)request=Math.Max(.08,request-.035*step);
            }else if(!Ripple&&load<(mode==3?100:78))request+=step*(loadTrend<target?.022:.009);
        }
        request=Math.Min(request,ceiling);
        Duty=Math.Min(request,cap);
        if(Watching)Duty=Math.Min(Duty,Math.Max(.08,request*.55));
        if(Cooling&&margin<=12)Duty=Math.Min(Duty,Math.Clamp((margin-2)*.055,.08,.60));
        // At most a single extra draw on a known ripple, never an
        // enlarged batch or automatic pulse. The raw caps always apply.
        Overlap=!Cooling&&margin>=11;
        Extra=Overlap&&!Ripple&&margin>=14;
        // Leave calibration with headroom for the first checked pair.
        // This only affects warm-up duration, never the evidence threshold.
        var readyTarget=s.Phase=="gpuWarmup"?(mode==3?94:78):target;
        stable=!Cooling&&!Ripple&&s.Load>=readyTarget?stable+1:0;
        previous=s;
    }
}
