namespace ByteBridge;

// Full demand from the first warm-up submission. Safety checks can
// veto a grant but never tune its percentage.
internal sealed class FixedQueueDispatch(int mode,bool independent=true) {
    public const double RampSeconds=0, MinWarmup=10, MaxWarmup=15;
    public const double ProbeSeconds=3, ProbeTimeout=6;
    Sample? last;
    double rampStart=double.NaN;
    bool measuring;
    public string Reason=>Holding?"hold":Cooling?"cooldown":Overlap?"full":"ramp";
    public double Duty {get;private set;}
    public bool Overlap=>Duty==1;
    public bool Extra=>Overlap;
    public bool Ready {get;private set;}
    public bool Cooling=>Duty==0;
    public bool Recheck=>false;
    public bool Watching=>false;
    public bool RiseCut=>false;
    public bool PredictedHeat=>false;
    public bool ClockDrop {get;private set;}
    public bool Holding {get;private set;}
    public bool Gap {get;private set;}
    public bool Ripple=>false;
    public bool Recovering=>false;

    public void Observe(Sample s,GpuThermals limits,bool limited,bool driverLimited=false){
        if(!independent){
            limits.Check(s);
            Duty=1;
            Ready=true;
            Gap=s.GpuTelemetryGap||last!=null&&s.Sec-last.Sec>GpuSensorWindow.MaxAge;
            last=s;
            return;
        }
        if(!limits.ShortFlight||s.Phase is not ("gpuWarmup" or "render")||measuring&&s.Phase!="render")
            throw new InvalidOperationException("Invalid fixed GPU session");
        limits.Check(s);
        RenderControl.CheckSensors(mode,s);
        if(mode is not (2 or 3)||!double.IsFinite(s.Sec))
            throw new Stop("Невозможно определить режим или время проверки GPU.");
        var prior=last;
        last=s;
        if(prior!=null&&(s.Sec<prior.Sec||s.Sec-prior.Sec>=GpuSensorWindow.Timeout))
            throw new Stop(GpuSensorWindow.TimeoutMessage,protection:true);
        Gap=s.GpuTelemetryGap||prior!=null&&s.Sec-prior.Sec>GpuSensorWindow.MaxAge;
        // The driver's reasons and the measured clock are evidence. Neither
        // changes demand nor starts a second ramp. Temperature gates are
        // independent and are always evaluated first.
        ClockDrop=prior is {Load:>=90,Mhz:>0}&&s.Load>=90&&s.Mhz>0&&s.Mhz<prior.Mhz*.8;
        Holding=s.GpuCooling||limits.Resting;
        if(Holding)
            throw new Stop("Температурная защита GPU заблокировала подачу кадров.",protection:true);
        if(s.Phase=="render"){
            limits.CheckFullQueue(s);
            if(!measuring&&(!Ready||prior is not {Phase:"gpuWarmup"}))
                throw new Stop("Не удалось подтвердить безопасный переход от прогрева к замеру GPU.",protection:true);
            measuring=true;
            Duty=1;
            return;
        }
        if(s.Hotspot>=limits.Hotspot-GpuThermals.Reserve||s.MemoryC>=limits.Memory-GpuThermals.Reserve)
            throw new Stop("Достигнут температурный предел прогрева Hotspot или VRAM.",protection:true);
        if(limits.Continuing){
            if(double.IsNaN(rampStart))rampStart=s.Sec;
            Duty=1;
            Ready=s.Sec-rampStart>=ProbeSeconds;
            return;
        }
        if(double.IsNaN(rampStart))rampStart=s.Sec;
        double elapsed=s.Sec-rampStart;
        Duty=1;
        // A low reading is a valid result. It cannot change the workload
        // or keep the monitor in warm-up indefinitely.
        Ready=elapsed>=ProbeSeconds;
    }
}
