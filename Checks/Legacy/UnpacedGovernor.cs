namespace ByteBridge;

// The two-minute diagnostic uses the same policy for D3D11 and OpenGL.
// Keep the gradual preflight. Once measurement starts, neither measured
// utilization nor the last pacing command is a set point. A fresh poll
// requests a full queue unless a specific safety interlock takes priority.
public sealed class UnpacedGovernor(int mode):IRenderGovernor {
    readonly SustainedGovernor warmup=new(mode);
    readonly ThermalHistory temperatures=new();
    Sample? last;
    double inhibitUntil,probeUntil;
    bool measuring;
    public string Reason {get;private set;}="warmup";
    public double Duty {get;private set;}
    public bool Overlap {get;private set;}
    public bool Extra {get;private set;}
    public bool Ready=>warmup.Ready;
    public bool Cooling=>measuring?Duty<1:warmup.Cooling;
    public bool Recheck=>measuring?Watching||Cooling:warmup.Recheck;
    public bool FastPoll {get;private set;}
    public bool Watching {get;private set;}
    public bool RiseCut {get;private set;}
    public bool PredictedHeat {get;private set;}
    public bool ClockDrop {get;private set;}
    public bool Holding {get;private set;}
    public bool Gap {get;private set;}
    public bool Ripple=>false;
    public bool Recovering=>!measuring&&warmup.Recovering;
    public bool SafetyCut {get;private set;}

    public void Observe(Sample s,GpuThermals limits,bool limited,bool driverLimited=false){
        if(!limits.ShortFlight||s.Phase is not ("gpuWarmup" or "render")||measuring&&s.Phase!="render")
            throw new InvalidOperationException("Invalid continuous GPU session");
        limits.Check(s);
        RenderControl.CheckSensors(mode,s);
        if(mode is not (2 or 3)||s.Mhz is not (>0 and <=30000)||!double.IsFinite(s.Sec))
            throw new Stop("Нет достоверных показаний частоты или времени GPU.",protection:true);
        var prior=last;
        last=s;
        Gap=prior!=null&&(s.Sec<=prior.Sec||s.Sec-prior.Sec>1.5);
        if(Gap)throw new Stop("Прерван контроль температуры GPU.",protection:true);
        if(!limits.Resting&&limits.CoreReadings is {Spread:>4})
            throw new Stop("Показания температуры GPU расходятся. Нагрузка снята.",protection:true);
        bool off=s.GpuCooling||limits.Resting;
        if(limits.FullQueueActive&&s.Phase=="render"){
            // Fixed demand. Entry requires a clean transition from warm-up.
            // Neither duty nor queue depth tracks a load or clock target.
            bool blockedStart=prior is {Phase:"gpuWarmup"}&&(prior.GpuCooling||Duty!=1||!Overlap||
                s.Sec<inhibitUntil||prior.Load>=90&&s.Load>=90&&s.Mhz<prior.Mhz*.8);
            if(off||limited||driverLimited||blockedStart)
                throw new Stop("Не удалось подтвердить безопасное состояние GPU при полной подаче. Нагрузка снята.",protection:true);
            measuring=true;
            Duty=1;
            Overlap=Extra=FastPoll=true;
            Holding=ClockDrop=Watching=RiseCut=PredictedHeat=SafetyCut=false;
            Reason="full";
            return;
        }
        // A hardware alert or an abrupt collapse under load remains a
        // veto across the warm-up boundary. Gradual clock changes are
        // recorded in Samples without comparing them to a boost peak.
        ClockDrop=prior is {Load:>=90,Mhz:>0}&&s.Load>=90&&s.Mhz<prior.Mhz*.8;
        if(driverLimited||ClockDrop||limited&&!off)inhibitUntil=s.Sec+4;
        Holding=s.Sec<inhibitUntil;
        temperatures.Measure(s);
        temperatures.Add(s);
        if(s.Phase=="gpuWarmup"){
            warmup.Observe(s,limits,limited,driverLimited);
            Duty=warmup.Duty;
            Overlap=warmup.Overlap;
            Extra=warmup.Extra;
            FastPoll=warmup.FastPoll;
            Watching=warmup.Watching;
            RiseCut=warmup.RiseCut;
            PredictedHeat=warmup.PredictedHeat;
            Reason=Duty==1?"full":warmup.Cooling?"guard":"ramp";
            return;
        }

        measuring=true;
        double previous=Duty;
        double margin=limits.Margin(s),toRest=limits.RestC!.Value-s.Temp!.Value;
        double rise=prior==null?0:s.Temp.Value-prior.Temp!.Value;
        double aux=temperatures.AuxiliaryRise;
        bool tracked=limits.Tracked&&limits.CoreReadings is {Channels:>=2,Spread:<=1};
        bool close=toRest<=3||margin<=13;
        bool atEdge=toRest<=2||margin<=12;
        bool rapid=rise>=3||aux>=3;
        PredictedHeat=temperatures.HasBaseline&&temperatures.RecentPeak-temperatures.PriorPeak>=4&&
            s.Temp>=temperatures.RecentPeak-1&&(toRest<10||margin<19||s.Temp>=temperatures.PriorPeak+8);
        RiseCut=rise>=8||aux>=5;
        Watching=rapid||close;
        // A real protective pause is followed by a short low-power probe,
        // never by immediate full work on the first cold reading. No ramp
        // is carried over from ordinary small temperature fluctuations.
        if(!off&&prior?.GpuCooling==true)probeUntil=s.Sec+.16;
        var ch=limits.CoreReadings;
        bool retry=s.CoreSources?.BeforeRetry!=null;
        bool unresolved=retry&&ch is not {ConfirmedReview:true} and not {ConfirmedBand:true}
            and not {ConfirmedEdgeFall:true} and not {ConfirmedCooling:true};
        // Every limit below is a ceiling, independent of the requested
        // throughput. In particular a .95 ceiling is not a GPU load reading.
        double cap=GpuThermals.DutyCeiling(margin,true);
        Reason=cap<1?"thermal":"full";
        void Limit(double max,string reason){
            if(cap<=max)return;
            cap=max;
            Reason=reason;
        }
        if(Holding)Limit(.25,ClockDrop?"clock":driverLimited?"driver":"hold");
        if(toRest<=1||margin<=10)Limit(.25,"reserve");
        if(atEdge&&(!tracked||unresolved||rise>2||aux>=2||
            s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16))
            Limit(.25,"reserve");
        if(RiseCut||PredictedHeat)Limit(.40,RiseCut?"rise":"forecast");
        if(rapid&&(close||!limits.Tracked||aux>=3||rise>=5))Limit(.65,"watch");
        if(retry&&close&&unresolved)Limit(.65,"watch");
        if(s.Sec<probeUntil)Limit(.22,"restart");
        if(off){cap=0;Reason="cooldown";}
        Duty=cap;
        SafetyCut=previous>=.85&&Duty<.85;
        Overlap=Duty==1;
        Extra=Overlap&&tracked&&!rapid&&!retry&&margin>=14&&toRest>=4;
        // Revoke near-limit permits if the monitor cannot refresh them.
        // Partial grants allow just one outstanding job, including a due
        // verification pair, so an extended limit cannot starve the verifier.
        FastPoll=!off&&(Watching||Duty<1||retry);
    }
}
