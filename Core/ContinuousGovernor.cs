namespace ByteBridge;

// The asynchronous queue has its own wall-time meter. Readback latency
// must not veto submissions. Only fresh telemetry may grow this budget.
// The budget is NOT GPU utilization and never goes into load evidence.
public sealed class ContinuousGovernor(int mode) {
    readonly int target=mode==3?90:70;
    readonly double ceiling=mode==3?1:.90;
    double last=double.NaN,previous=double.NaN,beforeRise=double.NaN;
    double holdUntil,request=.18;
    int elevated;
    readonly Queue<(double time,double margin)> recent=new();
    int stable;
    public double Duty {get;private set;}=.18;
    public bool Cooling {get;private set;}
    public bool Watching {get;private set;}
    public bool Overlap {get;private set;}
    public bool Extra {get;private set;}
    public bool Ready=>stable>=3;

    public void Observe(Sample s,GpuThermals limits,bool limited) {
        limits.Check(s);
        RenderControl.CheckSensors(mode,s);
        double margin=limits.Margin(s), now=s.Sec, dt=now-last;
        bool gap=!double.IsFinite(dt)||dt>1.5||dt<=0;
        double rise=previous-margin;
        // Keep a short hot envelope. A repeated 3-4 C ripple inside
        // it, with at least 14 C in reserve, holds the ramp. A new peak,
        // a larger jump or a rise nearer the limit cuts work immediately.
        if(gap)recent.Clear();
        while(recent.TryPeek(out var old)&&now-old.time>8)recent.Dequeue();
        bool ripple=rise is >=3 and <5&&margin>=14&&recent.Any(x=>x.margin<=margin);
        recent.Enqueue((now,margin));
        if(gap||margin>=beforeRise-1)elevated=0;
        if(!gap&&rise>=3&&elevated==0){beforeRise=previous;elevated=1;}
        else if(elevated>0)elevated++;
        bool sharp=elevated>=3||rise>=8||elevated>0&&(margin<=12||beforeRise-margin>=8);
        if(sharp)elevated=0;
        Watching=elevated>0&&!(ripple&&elevated==1);
        bool hot=margin<=9;
        if(sharp||hot||limited||gap)holdUntil=now+(gap?1.5:4);
        // Lock in the cut only for a persistent or critical rise.
        if(sharp)request=Math.Max(.08,request*.55);
        if(hot)request=Math.Min(request,Math.Max(.08,(margin-2)*.055));
        if(limited)request=Math.Min(request,.35);
        if(gap)request=Math.Min(request,.18);
        Cooling=hot||sharp||Watching||now<holdUntil;
        double cap=GpuThermals.DutyCeiling(margin,true);
        if(!gap&&!limited&&!Cooling){
            double step=Math.Min(1,dt);
            if(mode==2&&s.Load>85)request=Math.Max(.08,request-.035*step);
            else if(!ripple&&s.Load<(mode==3?100:78))request+=step*(s.Load<target?.022:.009);
        }
        request=Math.Min(request,ceiling);
        Duty=Math.Min(request,cap);
        if(Watching)Duty=Math.Min(Duty,Math.Max(.08,request*.55));
        if(Cooling&&margin<=12)Duty=Math.Min(Duty,Math.Clamp((margin-2)*.055,.08,.60));
        // Two D3D events at most. Near the thermal limit fall back to
        // individual checked pairs even if the driver is still responsive.
        Overlap=!Cooling&&!limited&&margin>=11;
        Extra=Overlap&&margin>=14;
        stable=!Cooling&&!limited&&s.Load>=target?stable+1:0;
        previous=margin;last=now;
    }
}
