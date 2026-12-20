namespace ByteBridge;

// Flight 1.0.8. The pump follows one of three commands: stop, guarded ramp,
// or continuous. Only measured telemetry can contribute to the load verdict.
// A previously observed cool trough is not a forecast of the next peak.
public sealed class SustainedGovernor(int mode):IRenderGovernor {
    readonly Queue<Sample> history=new();
    Sample? last;
    double inhibitUntil,fullSince=double.NaN;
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
        history.Enqueue(s);
        double cap=GpuThermals.DutyCeiling(margin,true);
        // Keep OEM and auxiliary limits independent from the multi-sample trend.
        Cooling=off||Holding||margin<=10||toPause<=2||PredictedHeat||RiseCut||Watching;
        if(off)Duty=0;
        else if(Holding||toPause<=2||margin<=10)Duty=.25;
        else if(RiseCut||PredictedHeat)Duty=.4;
        else if(Watching)Duty=.65;
        else if(s.Phase=="gpuWarmup"&&now<2)Duty=Math.Min(1,.22+now*.39);
        else if(!verified&&prior?.GpuCooling==true)Duty=.4;
        else Duty=1;
        Duty=Math.Min(cap,Duty);
        Overlap=Duty==1&&!Cooling;
        // Refill immediately after a verified recovery, but wait for one
        // new observation before growing the size of the batch.
        Extra=Overlap&&prior?.GpuCooling!=true&&verified&&margin>=14&&toPause>=4;
        Recovering=!off&&Duty<1&&!Cooling;
        if(!Overlap||s.Load<99)fullSince=double.NaN;
        else if(double.IsNaN(fullSince))fullSince=now;
        Ready=now-fullSince>=3;
    }
}
