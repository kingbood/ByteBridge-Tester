namespace ByteBridge;

// Short DX11 / GL diagnostics only. A single time-based start followed
// by fixed demand. Telemetry can veto a grant, never tune its percentage.
internal sealed class FixedQueueDispatch(int mode):IRenderGovernor {
    public const double RampSeconds=3, MinWarmup=10, MaxWarmup=15;
    public const double ProbeSeconds=3, ProbeTimeout=6;
    Sample? last;
    double? glClockBeforeDip;
    double rampStart=double.NaN, inhibitUntil;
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
        if(!limits.ShortFlight||s.Phase is not ("gpuWarmup" or "render")||measuring&&s.Phase!="render")
            throw new InvalidOperationException("Invalid fixed GPU session");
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
        ClockDrop=!measuring&&prior is {Load:>=90,Mhz:>0}&&s.Load>=90&&s.Mhz<prior.Mhz*.8;
        // Only a warm GL transition can defer the clock-only veto. Compare
        // the next scheduled reading with the original, pre-dip clock, even
        // across the probe boundary. Never defer a sensor or driver alarm.
        if(limits.Continuing&&!off&&!limited&&!driverLimited){
            if(glClockBeforeDip is double baseline&&s.Load>=90&&s.Mhz<baseline*.8){
                Duty=0;
                Ready=false;
                throw new Stop($"Проверка стабильности OpenGL · два замера подряд показали падение частоты GPU более чем на 20% относительно {baseline:0} МГц. Нагрузка снята.",protection:true);
            }
            glClockBeforeDip=ClockDrop?prior!.Mhz:null;
        }
        if(s.Phase=="render"){
            limits.CheckFullQueue(s);
            if(driverLimited||limited||off)
                throw new Stop("Сработала защита GPU при полной подаче. Нагрузка снята.",protection:true);
            if(!measuring&&(!Ready||prior is not {Phase:"gpuWarmup"}||ClockDrop&&!limits.Continuing||s.Sec<inhibitUntil))
                throw new Stop("Не удалось подтвердить безопасный переход от прогрева к замеру GPU.",protection:true);
            measuring=true;
            Duty=1;
            return;
        }
        if(limits.Continuing){
            // A second duty ramp would repeatedly alternate idle and boost
            // on a warm mobile GPU. Use the measured pass's bounded queue.
            if(off||limited||driverLimited){
                Duty=0;
                Ready=false;
                if(driverLimited)throw new Stop("Проверка стабильности OpenGL · драйвер сообщил о перегреве или аппаратном ограничении. Нагрузка снята.",protection:true);
                throw new Stop("Проверка стабильности OpenGL · защита заблокировала подачу кадров.",protection:true);
            }
            if(double.IsNaN(rampStart))rampStart=s.Sec;
            Duty=1;
            Ready=s.Sec-rampStart>=ProbeSeconds;
            return;
        }
        // Keep the preflight veto across polls and the phase boundary.
        // After a protective hold, start from the first small grant again.
        if(driverLimited||ClockDrop||limited&&!off)inhibitUntil=s.Sec+4;
        Holding=s.Sec<inhibitUntil;
        if(s.Hotspot>=limits.Hotspot-GpuThermals.Reserve||s.MemoryC>=limits.Memory-GpuThermals.Reserve)
            throw new Stop("Достигнут температурный предел прогрева Hotspot или VRAM.",protection:true);
        if(off||Holding){
            Duty=0;
            Ready=false;
            rampStart=double.NaN;
            return;
        }
        if(double.IsNaN(rampStart))rampStart=s.Sec;
        double elapsed=s.Sec-rampStart;
        Duty=elapsed>=RampSeconds?1:.22+.78*elapsed/RampSeconds;
        // A low reading is a valid result. It cannot change the workload
        // or keep the monitor in warm-up indefinitely.
        Ready=elapsed>=RampSeconds+3;
    }
}
