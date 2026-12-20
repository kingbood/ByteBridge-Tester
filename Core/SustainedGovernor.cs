namespace ByteBridge;

// Flight 1.0.14. The pump follows one of three commands: stop, guarded ramp,
// or continuous. Only measured telemetry can contribute to the load verdict.
// A previously observed cool trough is not a forecast of the next peak.
public sealed class SustainedGovernor(int mode):IRenderGovernor {
    readonly Queue<Sample> history=new();
    Sample? last,penultimate;
    double lastReturn=double.NegativeInfinity;
    double inhibitUntil,fullSince=double.NaN;
    double taperStart;
    int taperPolls;
    Sample? edge;
    // The full-speed clock is for readiness. This separate reference is
    // earned by a verified plateau and survives our own 95/90/85% grants.
    Sample? plateau;
    double confirmedAt;
    public bool ThermalReturn {get;private set;}
    public bool ReviewedStep {get;private set;}
    public bool Rebound {get;private set;}
    public bool ContinuousReview {get;private set;}
    public bool GentleWatch {get;private set;}
    public bool Balanced {get;private set;}
    public bool SafetyCut {get;private set;}
    public bool FastPoll=>Tapering||ContinuousReview||GentleWatch||Balanced;
    public bool Tapering=>taperPolls>0||Rebound;
    public double TaperDeadline=>taperStart+.36;
    public double Duty {get;private set;}
    public bool Cooling {get;private set;}
    public bool Watching {get;private set;}
    public bool Overlap {get;private set;}
    public bool Extra {get;private set;}
    public bool Ready {get;private set;}
    public bool RiseCut {get;private set;}
    public bool Ripple {get;private set;}
    public bool Gap {get;private set;}
    public bool Recheck=>Watching||PredictedHeat||RiseCut||Recovering;
    public bool PredictedHeat {get;private set;}
    public bool ClockDrop {get;private set;}
    public bool Holding {get;private set;}
    public bool Recovering {get;private set;}

    // Retain a recent thermal reference only across a shallow dip with
    // uninterrupted, credible observations. Never bridge a pause, a clock
    // or driver veto, a sensor retry, weak load, or a hotter high-water mark.
    bool RetainPlateau(Sample s,Sample? prior,GpuThermals limits,bool blocked){
        if(plateau is not {} peak||prior==null||blocked||Duty<.85||
           s.Phase!="render"||s.Sec-confirmedAt>2.1||s.Sec-prior.Sec>.35||
           Tapering&&s.Sec>=Math.Min(prior.Sec+.20,TaperDeadline)||
           !limits.Tracked||limits.CoreReadings is not {Channels:>=2,Spread:<=3}||
           s.CoreSources is not {BeforeRetry:null}||s.Load is not (>=85 and <=100)||
           s.Temp>peak.Temp||s.Temp<peak.Temp-2||s.Mhz<peak.Mhz*.95||
           limits.RestC-peak.Temp!=2||limits.Margin(s)<12||
           s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16||
           s.Hotspot>peak.Hotspot||s.MemoryC>peak.MemoryC)return false;
        // A small channel lag is tolerable only on the falling side.
        return limits.CoreReadings.Spread<=1||s.Temp<prior.Temp;
    }

    // A one-degree step at the edge of a steady plateau should not
    // cause a large cut followed by an immediate cold-start transient.
    // No interpolation, extension to hotter readings or relaxed sensor rules.
    bool StableEdge(Sample s,Sample? prior,GpuThermals limits){
        bool confirmed=taperPolls==1&&limits.CoreReadings?.ConfirmedEdgeFall==true&&
            s.CoreSources?.BeforeRetry!=null&&s.Sec-taperStart<=.20;
        bool reviewed=taperPolls==0&&limits.CoreReadings?.ConfirmedReview==true&&
            s.CoreSources?.BeforeRetry!=null&&s.Load>=99;
        // Only a successful first step may precede the next step. A second
        // retry must never extend the same short grant.
        bool follow=taperPolls==1&&edge==prior&&prior?.CoreSources?.BeforeRetry!=null&&
            s.CoreSources is {BeforeRetry:null}&&s.Sec-taperStart<.20;
        // The last reading may already reflect our own reduced grant.
        // Do not turn a measured 95% into a second, deeper cut.
        if(!limits.ShortFlight||!limits.Tracked||s.Phase!="render"||s.Load is not (>=85 and <=100)||
           prior is not {Phase:"render",Temp:not null,CoreSources:not null}||
           (!follow&&prior.CoreSources.BeforeRetry!=null)||
           (!confirmed&&!reviewed&&s.CoreSources is not {BeforeRetry:null})||limits.CoreReadings is not {Channels:>=2,Spread:<=1}||
           limits.RestC-s.Temp!=2||limits.Margin(s)<12||s.Sec-prior.Sec>.35||
           s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16||
           s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC||s.Mhz<prior.Mhz*.95)return false;
        if(taperPolls>0)return taperPolls<3&&s.Sec<TaperDeadline&&s.Temp==prior.Temp;
        // The meter may still show our previous 95% request. Do not
        // require another 1.25 s at 99% to step down again. A continuing
        // hot reading must still meet the original, bounded taper deadline.
        if(plateau!=null&&s.Temp==plateau.Temp&&s.Temp-prior.Temp is >0 and <=2){
            ThermalReturn=true;
            return true;
        }
        double steady=s.Sec-fullSince;
        if(!(steady>=1.25)||Duty!=1||s.Temp-prior.Temp is <0 or >1)return false;
        // A shorter plateau needs tighter agreement at *every* reading.
        // Never skip the most recent five polls after a cut or a retry.
        bool shortRun=steady<2;
        if(reviewed&&(!shortRun||s.Sec-prior.Sec>.30||s.Temp-prior.Temp!=1))return false;
        int count=0,late=0;
        double previous=double.NaN;
        foreach(var p in history){
            if(s.Sec-p.Sec>2.1)continue;
            if(shortRun&&p.Sec<fullSince)continue;
            if(p.Phase!="render"||p.GpuCooling||p.Load is not (>=99 and <=100)||
               p.CoreSources is not {BeforeRetry:null}||p.Temp>s.Temp||p.Temp<s.Temp-3||
               s.Mhz<p.Mhz*.95)return false;
            // Allow one historical interval up to 1.5 nominal polls. Never relax freshness of the current pair.
            double gap=p.Sec-previous;
            // Only the oldest historical reading can be corroborated
            // this way. Keep its absolute bounds and every following poll.
            if(shortRun&&!(reviewed&&count==0)&&(gap>.30||p.Temp<s.Temp-2||p.Temp-p.CoreSources.Lhm>1||
               p.Temp-p.CoreSources.Nvml>1||p.Temp-p.CoreSources.Wddm>1))return false;
            if(gap>.375||gap>.35&&++late>1)return false;
            previous=p.Sec;
            count++;
        }
        return reviewed?count==5:count>=(shortRun?5:7);
    }

    // A single short dip can exaggerate a gradual one-degree increase.
    // Require a level upper envelope on both paths before the low sample.
    bool GentleDrift(Sample s,Sample low,Sample peak,GpuThermals limits,double rise){
        if(rise!=3||s.Temp!=peak.Temp+1||limits.RestC-s.Temp<5||limits.Margin(s)<15||
           limits.CoreReadings!.Spread!=0||low.Temp-low.CoreSources!.Lhm>2||
           low.Temp-low.CoreSources.Nvml>2||low.Temp-low.CoreSources.Wddm>2)return false;
        int count=0;
        double previous=double.NaN;
        foreach(var p in history){
            if(p.Sec>peak.Sec||peak.Sec-p.Sec>.80)continue;
            if(p.Phase!="render"||p.GpuCooling||p.Load is not (>=99 and <=100)||
               p.Temp!=peak.Temp||p.Sec-previous>.35||s.Mhz<p.Mhz*.95||
               p.CoreSources is not {BeforeRetry:null} c||
               p.Temp-c.Lhm>1||p.Temp-c.Nvml>1||p.Temp-c.Wddm>1)return false;
            previous=p.Sec;
            count++;
        }
        return count>=3;
    }

    // Genuine plateau, one lower reading, then a confirmed return. Confirm
    // both shoulders of the dip, even if the two reads at the bottom
    // were a few degrees apart. Never extend this to repeated cycles.
    bool SingleDip(Sample s,Sample? low,GpuThermals limits,double rise){
        if(!limits.ShortFlight||!Watching||RiseCut||rise is <3 or >6||Duty!=1||
           !(s.Sec-fullSince>=2)||s.Sec-lastReturn<3||limits.RestC-s.Temp<3||
           limits.Margin(s)<13||s.MemoryC>=limits.Memory-16||s.Load<99||
           limits.CoreReadings is not {Spread:<=1}||
           penultimate is not {Phase:"render",Temp:not null,Load:>=99,CoreSources:{BeforeRetry:null} high} peak||
           low is not {Phase:"render",Load:>=99,CoreSources:{BeforeRetry:null} trough}||
           s.Sec-low.Sec>.35||low.Sec-peak.Sec>.35||
           s.Temp!=peak.Temp&&!GentleDrift(s,low,peak,limits,rise)||
           s.Mhz<peak.Mhz*.95||s.Mhz<low.Mhz*.95||s.Hotspot>peak.Hotspot||s.MemoryC>peak.MemoryC)
            return false;
        return !(peak.Temp-high.Lhm>1||peak.Temp-high.Nvml>1||peak.Temp-high.Wddm>1||
                 s.Temp-trough.Lhm>=12||s.Temp-trough.Nvml>=12||s.Temp-trough.Wddm>=12);
    }

    public void Observe(Sample s,GpuThermals limits,bool limited,bool driverLimited=false){
        limits.Check(s);
        RenderControl.CheckSensors(mode,s);
        if(mode is not (2 or 3)||s.Mhz is not (>0 and <=30000)||!double.IsFinite(s.Sec))
            throw new Stop("Нет достоверных показаний частоты или времени GPU.",protection:true);
        double margin=limits.Margin(s),now=s.Sec;
        var prior=last;
        last=s;
        Gap=prior!=null&&(now<=prior.Sec||now-prior.Sec>1.5);
        if(Gap)throw new Stop("Прерван контроль температуры GPU.",protection:true);
        if(!limits.Resting&&limits.CoreReadings is {Channels:>=2,Spread:>4})
            throw new Stop("Показания температуры GPU расходятся. Нагрузка снята.",protection:true);
        bool off=s.GpuCooling||limits.Resting;
        ClockDrop=prior is {Load:>=90,Mhz:>0}&&s.Load>=90&&s.Mhz<prior.Mhz*.8;
        if(driverLimited||ClockDrop||limited&&!off)inhibitUntil=now+4;
        Holding=now<inhibitUntil;
        while(history.Count>0&&now-history.Peek().Sec>3)history.Dequeue();
        // Compare high-water marks from non-overlapping windows. An isolated
        // valley caused by a gap between commands cannot move the baseline.
        double recent=s.Temp!.Value,older=0,aux=0;
        int n=0;
        foreach(var p in history){
            if(now-p.Sec<.7)recent=Math.Max(recent,p.Temp!.Value);
            else{older=Math.Max(older,p.Temp!.Value);n++;}
            aux=Math.Max(aux,Math.Max(s.Hotspot-p.Hotspot??0,s.MemoryC-p.MemoryC??0));
        }
        double rise=prior==null?0:s.Temp.Value-prior.Temp!.Value;
        double toPause=limits.RestC!.Value-s.Temp.Value;
        bool verified=limits.Tracked&&limits.CoreReadings is {Channels:>=2,Spread:<=4};
        bool room=margin>=16&&toPause>=6;
        PredictedHeat=n>=2&&recent-older>=4&&s.Temp>=recent-1&&
            (toPause<10||margin<19||s.Temp>=older+8);
        RiseCut=aux>=5||rise>=8&&(!room||!verified||n<2||s.Temp>older+2);
        Watching=aux>=3||rise>=3&&(!verified||!room||s.Temp>older+2&&n>=2);
        Ripple=!Watching&&!RiseCut&&rise>=3&&!off;
        ThermalReturn=false;
        bool blocked=off||limited||Holding||Watching||RiseCut||PredictedHeat||aux>=2;
        if(!RetainPlateau(s,prior,limits,blocked))plateau=null;
        // A stepped descent may span several shallow dips. Once at the
        // floor, only a fresh balance grant can keep it there. Never restart
        // single-draw tapering while balancing or after its freshness veto.
        bool atFloor=Duty==.85&&taperPolls>0&&(taperPolls==3||plateau!=null);
        bool taper=!blocked&&!Balanced&&!atFloor&&StableEdge(s,prior,limits);
        // A brief drop after a verified plateau can look like new heat.
        // Permit ONE short, single-draw recheck below that peak. Any new
        // high, uncertain channel, longer gap or driver veto cancels it.
        bool reliable=verified&&!off&&!limited&&!Holding&&!PredictedHeat&&aux<2&&
            s.CoreSources is {BeforeRetry:null}&&s.Phase=="render"&&
            !(s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16);
        bool clean=reliable&&s.Load>=80;
        // After the complete 95/90/85 descent, renew an 85% grant
        // one fresh measurement at a time. Never enter late. A one-degree
        // band prevents hunting on integer sensors. At 2 degrees cooler
        // resume the normal ramp. Any veto preempts the floor.
        bool wasBalanced=Balanced;
        Balanced=(wasBalanced||atFloor&&now<TaperDeadline)&&Duty==.85&&clean&&
            prior is {Phase:"render",CoreSources:{BeforeRetry:null}}&&now-prior.Sec<=.16&&
            limits.CoreReadings!.Spread<=1&&margin>=12&&toPause is >=2 and <=3&&
            // The measured load may briefly trail our 85% command.
            // Keep the clean-sample floor, not a second cutoff at 85.
            s.Mhz>=prior.Mhz*.95&&rise is >=-1 and <=1&&
            !(s.MemoryC>=limits.Memory-16||s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC);
        if(Balanced||wasBalanced)plateau=null;
        bool balanceVeto=wasBalanced&&!Balanced&&toPause<=3;
        Rebound=false;
        if(taper){
            if(taperPolls==0){
                taperStart=now;
                edge=s;
                // Only a freshly corroborated return after cooling can
                // renew the window. Keep the original clock/auxiliary
                // bounds, so gradual drift cannot accumulate unchecked.
                if(!ThermalReturn)plateau=s;
                confirmedAt=now;
            }
            else edge=null;
            taperPolls++;
        }else{
            taperPolls=0;
            if(edge is {} peak){
                if(!clean||now-peak.Sec>.60||prior==null||now-prior.Sec>.35||
                   s.Mhz<peak.Mhz*.95||s.Temp>=peak.Temp||margin<13||toPause<3||
                   s.MemoryC>=limits.Memory-16||s.Hotspot>peak.Hotspot||s.MemoryC>peak.MemoryC)
                    edge=null;
                else if(rise>=3){
                    Rebound=rise<10&&s.Temp>=peak.Temp-2&&s.Temp<=older+1&&n>=2&&
                        limits.CoreReadings!.Spread<=1&&Duty==1&&
                        prior.CoreSources is {BeforeRetry:null} low&&
                        !(s.Temp-low.Lhm>=12||s.Temp-low.Nvml>=12||s.Temp-low.Wddm>=12);
                    if(Rebound)taperStart=now;
                    edge=null;
                }
            }
        }
        // Below the thermal band a corroborated, unchanged peak is not
        // new heating. Keep the queue running, forbid batch growth and
        // require the next temperature promptly. All hard vetoes run first.
        ContinuousReview=!Rebound&&!taper&&clean&&SingleDip(s,prior,limits,rise);
        if(ContinuousReview){Watching=false;Ripple=true;}
        if(Rebound||ContinuousReview)lastReturn=now;
        // Repeated small returns below a recent high should step down,
        // never acquire a second continuous exception. A genuine new peak,
        // a hot auxiliary sensor or a predicted rise still wins immediately.
        // Utilization can lag a previous reduction by several samples.
        // On a confirmed return, a low load alone must not compound that
        // reduction. Never raise a grant during a rising reading.
        bool ordinary=reliable&&Watching&&!Rebound&&!RiseCut&&rise is >=3 and <=6&&
            prior is {Phase:"render",GpuCooling:false,Load:>0,CoreSources:{BeforeRetry:null}}&&
            now-prior.Sec<=.35&&s.Load>0&&Duty>=.85&&toPause>=3&&margin>=13&&
            limits.CoreReadings!.Spread<=1&&s.Mhz>=prior.Mhz*.95&&
            n>=2&&s.Temp<=older;
        penultimate=prior;
        history.Enqueue(s);
        // Warnings only tighten the ceiling. In particular "watch" must
        // never increase a small startup grant. A moderate, corroborated
        // step well below all limits should not trip the deep cut interlock.
        bool mild=verified&&limits.CoreReadings!.Spread<=2&&margin>=20&&toPause>=12&&
            rise is >=3 and <=4&&aux<2&&!PredictedHeat&&!RiseCut;
        // A 3-degree return just one degree above the recent plateau
        // still reduces duty. Keep the 90 ms follow-up and disable overlap.
        bool reviewedRise=limits.CoreReadings?.ConfirmedReview==true&&s.CoreSources?.BeforeRetry!=null&&
            verified&&!off&&!limited&&!Holding&&!PredictedHeat&&!RiseCut&&Watching&&aux<2&&
            s.Phase=="render"&&s.Load>=99&&Duty==1&&now-fullSince>=2&&rise==3&&
            prior!=null&&now-prior.Sec<=.30&&s.Mhz>=prior.Mhz*.95&&
            toPause==4&&margin>=14&&s.Temp<=older+1&&
            !(s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16);
        GentleWatch=!balanceVeto&&(reviewedRise||ordinary||mild&&Watching&&Duty>=.85&&!Holding&&!limited&&!off);
        ReviewedStep=reviewedRise||taper&&limits.CoreReadings?.ConfirmedReview==true;
        double cap=GpuThermals.DutyCeiling(margin,true);
        // Preserve the manufacturer's ceiling at every step. A rising,
        // persistent or uncertain reading returns to the original hard cut.
        // Only normal adjustments use the 85% floor. Never raise a
        // smaller hardware limit or smooth over an interlock. These
        // fractions control scheduling, not measured GPU utilization.
        if(Tapering||GentleWatch||Balanced)
            cap=Math.Min(cap,Math.Max(.85,Math.Round(Duty-.05,6)));
        else if(balanceVeto||Holding||toPause<=2||margin<=10)cap=Math.Min(cap,.25);
        if(!Rebound){
            if(RiseCut||PredictedHeat)cap=Math.Min(cap,.4);
            if(Watching&&!GentleWatch)cap=Math.Min(cap,mild?.92:.65);
        }
        Cooling=off||Holding||Balanced||balanceVeto||margin<=10||toPause<=2||PredictedHeat||RiseCut||Watching;
        // Apply limits immediately on the way down. On the way up use
        // consecutive observations, never wall time spent under an interlock.
        double previous=Duty;
        bool restart=prior==null||previous==0;
        double step=restart?0:Math.Min(.10,(now-prior!.Sec)*.45);
        // A rapid recheck must not accelerate the recovery. Wait for a
        // regular interval instead of issuing a fractional step.
        if(previous>=.85)step=step>=.05?.05:0;
        double next=restart?.22:Cooling||rise>=8?previous:Math.Min(1,Math.Round(previous+step,6));
        // A persistent near-limit cap may allow a low duty, never an
        // instantaneous return to full after a cut or an idle interval.
        Duty=off?0:Math.Min(cap,next);
        SafetyCut=previous>=.85&&Duty<.85;
        if(Duty<.85)plateau=null;
        Overlap=Duty==1&&!Cooling;
        Extra=Overlap&&!ContinuousReview&&previous==1&&verified&&margin>=14&&toPause>=4;
        Recovering=!off&&Duty<1&&!Cooling;
        if(!Overlap||s.Load<99)fullSince=double.NaN;
        else if(double.IsNaN(fullSince))fullSince=now;
        Ready=now-fullSince>=3;
    }
}
