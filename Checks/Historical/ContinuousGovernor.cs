namespace ByteBridge;

// Two independent limits: the load loop requests work and the thermal
// loop can veto it on every poll. Neither contributes to load evidence.
public sealed class ContinuousGovernor(int mode,bool saturation=false):IRenderGovernor {
    readonly int target=mode==3?90:70;
    readonly double ceiling=mode==3?1:.90;
    double holdUntil,request=.18,loadTrend;
    double nearSince=double.NaN,thermalCeiling=1;
    int stable,repeats;
    Sample? previous,beforePrevious,baseline,peak;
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
    public bool Recheck {get;private set;}
    public bool PredictedHeat {get;private set;}
    readonly Queue<Sample> trend=new();
    // Require a stable plateau before ending calibration. Respond to
    // observed heating while enough time remains to drain the GPU queue.
    // The forecast may only reduce demand, never override a hard limit.
    bool ObserveTrend(Sample s,GpuThermals limits,bool reset){
        if(reset)trend.Clear();
        trend.Enqueue(s);
        while(trend.Count>1&&(s.Sec-trend.Peek().Sec>8||trend.Count>64))trend.Dequeue();
        var first=trend.Peek();
        double period=s.Sec-first.Sec;
        double rise=Rise(s,first);
        PredictedHeat=period>=3&&rise>=3&&limits.Margin(s)-4*rise/period<=10;
        return period>=6&&Math.Abs(s.Temp!.Value-first.Temp!.Value)<=2&&rise<=2;
    }
    public bool ClockDrop {get;private set;}
    public bool Holding {get;private set;}
    double recoveryUntil,driverHold;
    Sample? transientBase;
    double confirmedSince=double.NaN;
    public bool Recovering {get;private set;}

    // A cooler hotspot must never hide a simultaneous rise on another sensor.
    static double Rise(Sample s,Sample prior)=>Math.Max(s.Temp!.Value-prior.Temp!.Value,
        Math.Max(s.Hotspot-prior.Hotspot??0,s.MemoryC-prior.MemoryC??0));

    bool TrackRise(Sample s,GpuThermals limits,double rise,bool reset) {
        double margin=limits.Margin(s),now=s.Sec;
        if(reset){
            recovered.Clear();
            baseline=peak=null;
        }
        while(recovered.TryPeek(out var old)&&now-old.Sec>60)recovered.Dequeue();

        // Learn a transient only after all sensors actually recover.
        if(baseline!=null&&Rise(s,baseline)<=1){
            if(limits.Margin(peak!)>=11)recovered.Enqueue(peak!);
            baseline=peak=null;
        }
        Ripple=false;
        // Catch a four-degree rise split across two packets as well.
        // Never bridge a sensor outage or a driver restriction.
        bool twoStep=!reset&&rise>0&&beforePrevious!=null&&now-beforePrevious.Sec<=2&&Rise(s,beforePrevious)>=4;
        if(!reset&&baseline==null&&(rise>=3||twoStep)){
            baseline=rise>=3?previous:beforePrevious;
            peak=s;
            repeats=0;
            foreach(var p in recovered){
                if(s.MemoryC.HasValue!=p.MemoryC.HasValue||s.Hotspot.HasValue!=p.Hotspot.HasValue)continue;
                if(Rise(s,p)<=0&&++repeats==2)break;
            }
        }
        if(baseline!=null){
            if(margin<11||Rise(s,peak!)>0||rise>=8)repeats=0;
            Ripple=repeats>0&&now-peak!.Sec<1.4;
            if(Ripple)repeats--;
        }
        // Every new spike cuts the current budget immediately. A severe
        // rise or heat which persists past two normal sensor intervals
        // also lowers the recovery envelope for subsequent polls.
        bool rapid=rise>=8||baseline!=null&&Rise(s,baseline)>=8;
        RiseCut=rapid||baseline!=null&&(margin<=8||now-peak!.Sec>=1.4);
        if(margin<=8||rapid)recovered.Clear();
        if(RiseCut){baseline=peak=null;Ripple=false;}
        Watching=baseline!=null&&!Ripple;
        return rapid;
    }

    public void Observe(Sample s,GpuThermals limits,bool limited,bool driverLimited=false) {
        limits.Check(s);
        RenderControl.CheckSensors(mode,s);
        if(saturation){
            if(mode is not (2 or 3))throw new Stop("Неизвестный режим нагрузки GPU.");
            // A drop in a valid clock reading is diagnostic, not a limit.
            ClockDrop=previous is { Load:>=90 and <=100,Mhz:>0 and <=30000 } &&
                s.Load is >=90 and <=100 && s.Mhz is >0 and <=30000 && s.Mhz<previous.Mhz*.8;
        }
        double margin=limits.Margin(s),now=s.Sec,dt=now-(previous?.Sec??now);
        Gap=dt>1.5||dt<=0||!double.IsFinite(dt);
        // A confirmed cool-down has already been spent with zero submissions.
        // Do not start a fresh four-second driver hold on every off sample.
        // A real driver/clock veto or sensor gap always wins.
        if(Gap||driverLimited||limited&&!s.GpuCooling)driverHold=Math.Max(driverHold,now+(limited?4:1.5));
        if(saturation&&previous?.GpuCooling==true&&!s.GpuCooling&&limits.Tracked&&
           margin>=14&&!Gap&&!limited&&now>=driverHold&&Rise(s,previous)<=2){
            holdUntil=now;
            recoveryUntil=now+6;
        }
        // Do not carry pre-pause heat history into the first qualified ramp.
        // Raw limits, power flags and sensor freshness are still checked every poll.
        bool settled=!saturation||ObserveTrend(s,limits,Gap||limited);
        double step=Gap?0:Math.Min(1,dt);
        double rise=previous==null?0:Rise(s,previous);
        // The GT 720M trace oscillates by 8–11 C between dispatch and idle.
        // Compare a returning peak to the previous upper envelope, not the
        // intervening trough. No smoothing of hard limits or auxiliary heat.
        bool returningPeak=saturation&&limits.Tracked&&!limited&&!Gap&&!PredictedHeat&&
            margin>=14&&rise is >=3 and <12&&rise==s.Temp-previous!.Temp&&
            !(s.Hotspot>previous.Hotspot||s.MemoryC>previous.MemoryC)&&
            trend.Any(p=>now-p.Sec is >=1 and <=8 && p.Temp>=s.Temp);
        // Keep requesting work through a stable range. The last two
        // samples can straddle a trough even when the peak is unchanged.
        if(saturation&&limits.Tracked&&margin>=14&&!Gap&&!limited&&!PredictedHeat&&
           trend.Count>=6&&now-trend.Peek().Sec>=5){
            double priorPeak=trend.Where(p=>now-p.Sec>=3).Max(p=>p.Temp!.Value);
            double recentPeak=trend.Where(p=>now-p.Sec<3).Max(p=>p.Temp!.Value);
            if(recentPeak<=priorPeak+1&&!(s.Hotspot>previous!.Hotspot||s.MemoryC>previous.MemoryC))
                settled=true;
        }
        bool rapid=TrackRise(s,limits,returningPeak?0:rise,Gap||limited||returningPeak);
        // A new 8–11 °C jump still cuts demand on the very first reading.
        // If both channels subsequently return to baseline and stay there,
        // replace the remainder of the hold with a gradual ramp.
        bool trusted=saturation&&limits.Tracked&&!limited&&!Gap&&margin>=14&&
            !PredictedHeat&&now>=driverHold&&!s.GpuCooling;
        if(!trusted||rapid){
            confirmedSince=double.NaN;
            // Even a forecast-triggering jump can subsequently cool. Keep the
            // reference only. Releasing the hold still requires trusted polls.
            transientBase=saturation&&limits.Tracked&&!limited&&!Gap&&margin>=14&&
                now>=driverHold&&!s.GpuCooling&&rapid&&rise is >=8 and <12&&rise==s.Temp-previous!.Temp&&
                !(s.Hotspot>previous.Hotspot||s.MemoryC>previous.MemoryC)?previous:null;
        }else if(transientBase!=null){
            if(now-transientBase.Sec>4||RiseCut)transientBase=null;
            else if(Rise(s,transientBase)<=1&&!Watching){
                if(double.IsNaN(confirmedSince))confirmedSince=now;
                if(now-confirmedSince>=.75&&rise<=1){
                    holdUntil=now;
                    recoveryUntil=now+6;
                    transientBase=null;
                }
            }else confirmedSince=double.NaN;
        }
        // In the local diagnostic, recheck a single far-from-limit
        // change within 250 ms, without increasing the queue depth.
        // Confirmed heat, a large rise, a missed poll, or any device
        // limit preempts this on the very first reading.
        Recheck=saturation&&margin>=14&&Watching&&!limited&&!Gap&&!rapid&&
            !Holding&&baseline!=null&&now==peak!.Sec&&rise<8;
        // Near a stop threshold even a slow drift, without a sudden
        // rise, requires a controlled recovery. Never smooth the raw cap.
        if(margin>10||Gap)nearSince=double.NaN;
        if(margin<=10&&double.IsNaN(nearSince))nearSince=now;
        bool sustained=now-nearSince>=1.4;
        bool severe=margin<=8||rapid;
        double cap=GpuThermals.DutyCeiling(margin,true);
        if(saturation&&s.GpuCooling){
            request=thermalCeiling=.18;
            trend.Clear();
        }
        if(Gap||limited){
            request=Math.Min(request,Gap ? .18 : .35);
            holdUntil=Math.Max(holdUntil,now+(limited?4:1.5));
        }
        // Preserve the immediate cut on confirmation without feeding
        // repeated reductions back into the load request.
        double transientCap=Math.Max(.08,request*.55);
        if(RiseCut||severe||sustained){
            double bound=severe ? .30 : margin<=9 ? .385 : cap;
            if(RiseCut)bound=Math.Min(bound,transientCap);
            thermalCeiling=Math.Min(thermalCeiling,Math.Min(bound,cap));
            holdUntil=Math.Max(holdUntil,now+(severe?4:1.5));
        }
        Holding=now<holdUntil;
        Cooling=margin<=10||PredictedHeat||RiseCut||Watching||Holding||Gap||limited;
        // A missing meter reading cannot drive feedback or qualify a pass.
        double? load=s.Load is >=0 and <=100?s.Load:null;
        if(load is double measured)
            loadTrend=Gap||limited||previous?.Load is not (>=0 and <=100)?
                measured:loadTrend+(measured-loadTrend)*(1-Math.Exp(-dt/2));
        if(Gap||limited||margin<14||!limits.Tracked||PredictedHeat||RiseCut)
            recoveryUntil=0;
        Recovering=saturation&&now<recoveryUntil&&!Cooling&&!Ripple;
        if(!Cooling&&!Ripple){
            // After a verified cool-down, ramp until a plateau is seen
            // while all channels remain stable. Never accelerate on rising heat.
            bool clear=trusted&&!limits.Resting&&rise<=1&&
                (Recovering || (settled && trend.Count>=5 && now-trend.Peek().Sec>=3));
            bool plateau=clear&&trend.Count>=3&&now-trend.Peek().Sec>=1.5&&
                trend.Where(p=>now-p.Sec<=2).All(p=>Math.Abs(s.Temp!.Value-p.Temp!.Value)<=2&&
                    !(s.Hotspot>p.Hotspot||s.MemoryC>p.MemoryC));
            if(plateau&&request>=.5&&thermalCeiling>=.5){
                request=thermalCeiling=1;
            }else if(clear){
                double ramp=Math.Min(.24,.32*step);
                request=Math.Min(1,request+ramp);
                thermalCeiling=Math.Min(1,thermalCeiling+ramp);
            }else{
                thermalCeiling=Math.Min(1,thermalCeiling+(Recovering ? .18 : saturation&&limits.Tracked&&settled&&margin>=14 ? .14 : .065)*step);
                // A local saturation run can request the whole queue continuously,
                // including on older boards. Never infer utilization from duty.
                // Keep the raw sensor cap, delays on heat/driver flags and all
                // preflight checks independent from the occupancy controller.
                if(saturation)request=Math.Min(1,request+(Recovering ? .18 : limits.Tracked&&margin>=14&&settled ? .12 : .04)*step);
                else if(mode==2&&loadTrend>85&&load>85)
                    request=Math.Max(.08,request-step*Math.Clamp((loadTrend-84)*.003,.005,.035));
                else if(load<(mode==3?100:85)&&loadTrend<(mode==3?100:82))
                    request=Math.Min(ceiling,request+step*(loadTrend<target ? .04 : mode==3&&margin>=14 ? .02 : .012));
            }
        }
        Duty=Math.Min(Math.Min(request,thermalCeiling),cap);
        if(PredictedHeat)Duty=Math.Min(Duty,.55);
        if(Watching&&!Recheck)Duty=Math.Min(Duty,transientCap);
        // At 10°C reserve a stable, known temperature remains subject
        // to the raw cap and no overlap. New rises receive an additional
        // temporary cut. Never use a learned ripple below 11°C reserve.
        if(Cooling&&margin<=12&&(margin<=9||Watching||RiseCut||limited||Gap))Duty=Math.Min(Duty,Math.Clamp((margin-2)*.055,.08,.60));
        Overlap=!Cooling&&margin>=11;
        Extra=Overlap&&!Ripple&&margin>=14;
        // Readiness gates only calibration, never credit for measured load.
        var readyTarget=saturation?99:s.Phase=="gpuWarmup"?(mode==3?94:78):target;
        stable=settled&&!Cooling&&!Ripple&&load>=readyTarget&&(!saturation||Duty==1)?stable+1:0;
        beforePrevious=Gap||limited ? null : previous;
        previous=s;
    }
}
