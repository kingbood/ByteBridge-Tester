namespace ByteBridge;

// Flight 1.0.11. The pump follows one of three commands: stop, guarded ramp,
// or continuous. Only measured telemetry can contribute to the load verdict.
// A previously observed cool trough is not a forecast of the next peak.
public sealed class SustainedGovernor(int mode):IRenderGovernor {
    readonly Queue<Sample> history=new();
    Sample? last;
    double inhibitUntil,fullSince=double.NaN;
    double taperStart;
    int taperPolls;
    Sample? edge;
    public bool Rebound {get;private set;}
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

    // A one-degree step at the edge of a steady plateau should not
    // cause a large cut followed by an immediate cold-start transient.
    // No interpolation, extension to hotter readings or relaxed sensor rules.
    bool StableEdge(Sample s,Sample? prior,GpuThermals limits){
        if(!limits.ShortFlight||!limits.Tracked||s.Phase!="render"||s.Load is not (>=99 and <=100)||
           prior is not {Phase:"render",Temp:not null,CoreSources:{BeforeRetry:null}}||
           s.CoreSources is not {BeforeRetry:null}||limits.CoreReadings is not {Channels:>=2,Spread:<=1}||
           limits.RestC-s.Temp!=2||limits.Margin(s)<12||s.Sec-prior.Sec>.35||
           s.Hotspot>=limits.Hotspot-16||s.MemoryC>=limits.Memory-16||
           s.Hotspot>prior.Hotspot||s.MemoryC>prior.MemoryC||s.Mhz<prior.Mhz*.95)return false;
        if(taperPolls>0)return taperPolls<3&&s.Sec<TaperDeadline&&s.Temp==prior.Temp;
        if(!(s.Sec-fullSince>=2)||Duty!=1||s.Temp-prior.Temp is <0 or >1)return false;
        int count=0,late=0;
        double previous=double.NaN;
        foreach(var p in history){
            if(s.Sec-p.Sec>2.1)continue;
            if(p.Phase!="render"||p.GpuCooling||p.Load is not (>=99 and <=100)||
               p.CoreSources is not {BeforeRetry:null}||p.Temp>s.Temp||p.Temp<s.Temp-3||
               s.Mhz<p.Mhz*.95)return false;
            // Allow one historical interval up to 1.5 nominal polls. Never relax freshness of the current pair.
            double gap=p.Sec-previous;
            if(gap>.375||gap>.35&&++late>1)return false;
            previous=p.Sec;
            count++;
        }
        return count>=7;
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
        bool taper=!off&&!limited&&!Holding&&!Watching&&!RiseCut&&!PredictedHeat&&aux<2&&
            StableEdge(s,prior,limits);
        // A brief drop after a verified plateau can look like new heat.
        // Permit ONE short, single-draw recheck below that peak. Any new
        // high, uncertain channel, longer gap or driver veto cancels it.
        bool clean=verified&&!off&&!limited&&!Holding&&!PredictedHeat&&aux<2&&
            s.CoreSources is {BeforeRetry:null}&&
            s.Phase=="render"&&s.Load>=80&&!(s.Hotspot>=limits.Hotspot-16);
        Rebound=false;
        if(taper){
            if(taperPolls==0){taperStart=now;edge=s;}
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
        history.Enqueue(s);
        // Warnings only tighten the ceiling. In particular "watch" must
        // never increase a small startup grant. A moderate, corroborated
        // step well below all limits should not trip the deep cut interlock.
        bool mild=verified&&limits.CoreReadings!.Spread<=2&&margin>=20&&toPause>=12&&
            rise is >=3 and <=4&&aux<2&&!PredictedHeat&&!RiseCut;
        double cap=GpuThermals.DutyCeiling(margin,true);
        // Preserve the manufacturer's ceiling at every step. A rising,
        // persistent or uncertain reading returns to the original hard cut.
        if(Rebound)cap=Math.Min(cap,.88);
        else if(Tapering)cap=Math.Min(cap,1.05-.10*taperPolls);
        else if(Holding||toPause<=2||margin<=10)cap=Math.Min(cap,.25);
        if(!Rebound){
            if(RiseCut||PredictedHeat)cap=Math.Min(cap,.4);
            if(Watching)cap=Math.Min(cap,mild?.92:.65);
        }
        Cooling=off||Holding||margin<=10||toPause<=2||PredictedHeat||RiseCut||Watching;
        // Apply limits immediately on the way down. On the way up use
        // consecutive observations, never wall time spent under an interlock.
        double previous=Duty;
        bool restart=prior==null||previous==0;
        double step=restart?0:Math.Min(.10,(now-prior!.Sec)*.45);
        double next=restart?.22:Cooling||rise>=8?previous:previous+step;
        // A persistent near-limit cap may allow a low duty, never an
        // instantaneous return to full after a cut or an idle interval.
        Duty=off?0:Math.Min(cap,next);
        Overlap=Duty==1&&!Cooling;
        Extra=Overlap&&previous==1&&verified&&margin>=14&&toPause>=4;
        Recovering=!off&&Duty<1&&!Cooling;
        if(!Overlap||s.Load<99)fullSince=double.NaN;
        else if(double.IsNaN(fullSince))fullSince=now;
        Ready=now-fullSince>=3;
    }
}
