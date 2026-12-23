namespace ByteBridge;

interface IRenderGovernor {
    double Duty {get;}
    bool Cooling {get;}
    bool Watching {get;}
    bool Overlap {get;}
    bool Extra {get;}
    bool Ready {get;}
    bool RiseCut {get;}
    bool Ripple {get;}
    bool Gap {get;}
    bool Recheck {get;}
    bool PredictedHeat {get;}
    bool ClockDrop {get;}
    bool Holding {get;}
    bool Recovering {get;}
    void Observe(Sample s,GpuThermals limits,bool limited,bool driverLimited=false);
}

// DX11-only. Separate hard interlocks from short trend decisions. No occupancy
// estimate or duty value is ever used to credit a second of measured load.
public sealed class FlightGovernor(int mode):IRenderGovernor {
    readonly Queue<Sample> window=new();
    Sample? last;
    double vetoUntil,clearSince=double.NaN;
    int stable;
    double beforeMismatch;
    public double Duty {get;private set;}=.18;
    public bool Cooling {get;private set;}
    public bool Watching {get;private set;}
    public bool Overlap {get;private set;}
    public bool Extra {get;private set;}
    public bool Ready=>stable>=3;
    public bool RiseCut {get;private set;}
    public bool Ripple {get;private set;}
    public bool Gap {get;private set;}
    public bool Recheck=>Watching||PredictedHeat||RiseCut||Recovering;
    public bool PredictedHeat {get;private set;}
    public bool ClockDrop {get;private set;}
    public bool Holding {get;private set;}
    public bool Recovering {get;private set;}
    public void Observe(Sample s,GpuThermals limits,bool limited,bool driverLimited=false){
        limits.Check(s);
        RenderControl.CheckSensors(mode,s);
        if(mode is not (2 or 3)||s.Mhz is not (>0 and <=30000)||s.Temp is not (>=5 and <=145))
            throw new Stop("Нет достоверных показаний частоты или температуры GPU.",protection:true);
        double now=s.Sec,dt=now-(last?.Sec??now),margin=limits.Margin(s);
        Gap=dt<=0||dt>1.5||!double.IsFinite(dt);
        ClockDrop=last is {Load:>=90,Mhz:>0}&&s.Load>=90&&s.Mhz<last.Mhz*.8;
        bool off=s.GpuCooling||limits.Resting;
        bool veto=driverLimited||ClockDrop||(limited&&!off);
        if(veto||Gap)vetoUntil=Math.Max(vetoUntil,now+(veto?4:1.5));
        Holding=now<vetoUntil;
        if(limits.FastCheck&&last?.GpuCooling!=true)beforeMismatch=Duty;
        if(Gap||veto||off&&!limits.FastCheck)beforeMismatch=0;
        if(Gap||veto||off)window.Clear();
        while(window.Count>0&&(now-window.Peek().Sec>4||window.Count>=32))window.Dequeue();
        var prior=last;
        last=s;
        // Look for growth across several readings, including auxiliary sensors.
        // Never smooth a hard ceiling, an abrupt rise or loss of telemetry.
        static double Rise(Sample a,Sample b)=>Math.Max(a.Temp!.Value-b.Temp!.Value,
            Math.Max(a.Hotspot-b.Hotspot??0,a.MemoryC-b.MemoryC??0));
        var delta=prior==null?0:Rise(s,prior);
        RiseCut=delta>=8;
        Watching=delta>=3;
        PredictedHeat=false;
        if(window.Count>=2&&prior!=null){
            var first=window.Peek();
            double age=now-first.Sec;
            double growth=Rise(s,first);
            PredictedHeat=age>=.5&&growth>=3&&Rise(prior,first)>=2&&
                margin-3*growth/age<=11;
        }
        // Revisited, already-cooled core peaks are distinct from a new high.
        // Never learn auxiliary heating or bypass a hard recheck.
        Ripple=limits.Tracked&&!off&&!Holding&&!PredictedHeat&&margin>=16&&
            prior!=null&&delta is >=3 and <8&&delta==s.Temp-prior.Temp&&
            !(s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC)&&
            window.Any(p=>now-p.Sec>=1&&p.Temp>=s.Temp);
        // A return to a recent peak can be an oscillation. Only keep feeding
        // work if the preferred channel corroborates it and no limit is close.
        bool stableCore=limits.Tracked&&!off&&!Holding&&!PredictedHeat&&margin>=18&&
            limits.RestC-s.Temp>=8&&limits.CoreReadings is {Spread:<=2}&&
            s.CoreSources?.PrimaryC is double primary&&Math.Abs(s.Temp!.Value-primary)<=2&&
            prior?.CoreSources?.PrimaryC is double old&&primary-old<8&&
            !(s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC);
        if(stableCore&&delta is >=3 and <8&&window.Count>=3&&
            window.Any(p=>p.Temp>=s.Temp&&now-p.Sec>=.5))Ripple=true;
        // Short Flight: evaluate the high side of the recent cycle rather
        // than projecting from one cool trough. The raw sample has already
        // passed the independent rise, channel and temperature interlocks.
        bool clearRun=limits.ShortFlight&&limits.Tracked&&!off&&!Holding&&margin>=16&&
            limits.RestC-s.Temp>=6&&limits.CoreReadings is {Channels:>=2,Spread:<=2}&&
            prior!=null&&window.Count>=3&&now-window.Peek().Sec>=.5&&delta<12&&
            !(s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC);
        if(clearRun){
            // Do not accelerate through a new peak, sustained warming, or
            // a rising auxiliary channel. Reject a hot recent history too.
            double high=window.Max(x=>x.Temp!.Value);
            double reference=window.Where(x=>now-x.Sec>=.5).Max(x=>x.Temp!.Value);
            clearRun=high<=limits.RestC-6&&s.Temp<=reference+1&&s.Temp<=high+1&&
                !(s.Temp>prior!.Temp&&prior.Temp>window.ElementAt(window.Count-2).Temp);
            if(clearRun&&s.Temp<=reference){
                Ripple=delta>=3;
                Watching=RiseCut=PredictedHeat=false;
            }
        }
        if(Ripple)Watching=false;
        if(!off)window.Enqueue(s);
        Cooling=off||Holding||Watching||PredictedHeat||margin<=10;
        double cap=GpuThermals.DutyCeiling(margin,true);
        if(off)Duty=0;
        else if(Holding)Duty=Gap ? .18 : Math.Clamp(Duty,.12,.35);
        else if(RiseCut||margin<=8)Duty=Math.Min(.30,Math.Max(.08,Duty*.5));
        else if(PredictedHeat||margin<=10)Duty=Math.Min(.45,Math.Max(.12,Duty*.75));
        else if(Watching)Duty=Math.Clamp(Duty,.08,.70);
        else if(clearRun&&Duty>=.50)Duty=1;
        else {
            // No accumulated thermal debt. Start a new ramp on the first
            // confirmed cool sample. Trust requires fresh matching read paths.
            bool clear=limits.Tracked&&margin>=14&&delta<=1;
            // A short validated channel skew does not require a cold start.
            // Never restore a pre-pause target after a thermal/driver veto.
            if(clear&&limits.ChannelRecovered&&margin>=16)Duty=Math.Min(.75,beforeMismatch);
            double rate=clear ? .52 : limits.Tracked&&margin>=13 ? .12 : .04;
            bool steady=stableCore&&(delta<=1||Ripple)&&!limits.ChannelRecovered;
            if(steady)rate=1;
            Duty=Math.Min(1,Math.Max(.18,Duty)+Math.Min(steady?.30:.22,rate*dt));
        }
        if(!off)beforeMismatch=0;
        Duty=Math.Min(cap,Duty);
        if(Cooling||!limits.Tracked||margin<13)clearSince=double.NaN;
        else if(double.IsNaN(clearSince))clearSince=now;
        Recovering=!Cooling&&Duty<1&&limits.Tracked&&margin>=14;
        Overlap=!Cooling&&margin>=11;
        Extra=Overlap&&margin>=14&&limits.Tracked&&(!Ripple||clearRun);
        stable=Duty==1&&now-clearSince>=4&&s.Load>=99?stable+1:0;
    }
}
