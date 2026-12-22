namespace ByteBridge;

// All timestamps are monotonic seconds on the measurement clock. A poll
// starts aging before the driver call; its completion never renews its age.
// The renderer can drain submitted commands while waiting for fresh data.
public sealed class GpuSensorWindow {
    // A longer recovery window never extends the permission to submit GPU work.
    public const double MaxAge=.200,Timeout=2,PollPeriod=.070;
    public const string TimeoutMessage="Нет свежей температуры GPU за 2 с. Нагрузка снята.";
    double? lastFresh;
    double lastDecision;
    public double SubmitUntil {get;private set;}
    public double StopAt {get;private set;}
    public double WaitSeconds {get;private set;}
    public double RefreshAge {get;private set;}
    public bool Stale {get;private set;}

    public void Validate(double at,double now,double deadline){
        double previous=lastFresh??at;
        if(!double.IsFinite(at)||!double.IsFinite(now)||!double.IsFinite(deadline)||
           at<lastDecision||now<at||now>=previous+Timeout)
            throw new Stop(TimeoutMessage,protection:true);
        RefreshAge=now-previous;
        // Count only the uncovered part of the window, once, even if
        // several polls in a row return data older than the submission cap.
        WaitSeconds=Math.Max(0,Math.Min(now,deadline)-Math.Max(lastDecision,previous+MaxAge));
        lastDecision=now;
        Stale=now>=at+MaxAge;
        if(!Stale)lastFresh=at;
        else lastFresh??=at;
        SubmitUntil=Math.Min(deadline,lastFresh.Value+MaxAge);
        StopAt=Math.Min(deadline,lastFresh.Value+Timeout);
    }
}

// A missing response and a slow call share one budget. This runs only on
// the sensor thread (or between bounded units of OpenCL work), never in
// the graphics pump. Other channels cannot renew a lost thermal channel.
public sealed class GpuTemperatureWindow(Report report) {
    readonly System.Diagnostics.Stopwatch timer=System.Diagnostics.Stopwatch.StartNew();
    double? lastFresh;
    int mask;
    bool needHotspot,needMemory;
    // A previous work queue may have been idle for the whole 3D pass.
    // Reset its clock only. Keep all observed channels mandatory.
    public void BeginWindow()=>lastFresh=null;
    public Sample Read(GpuThermals limits,Func<Sample> poll,Func<bool> missing)=>
        Read(limits,poll,missing,()=>timer.Elapsed.TotalSeconds,Thread.Sleep);

    internal Sample Read(GpuThermals limits,Func<Sample> poll,Func<bool> missing,
                         Func<double> clock,Action<int> sleep){
        var start=clock();
        // Preflight and inventory can be separated by user/network waits
        // without any work pending. A new measurement needs its own window.
        var until=(lastFresh??start)+GpuSensorWindow.Timeout;
        bool retry=false;
        void Count(string key)=>report.Results[key]=report.Results.GetValueOrDefault(key)+1;
        void Expire(){
            Count("sensorLosses");
            throw new Stop(GpuSensorWindow.TimeoutMessage,protection:true);
        }
        static bool Valid(double? t)=>t is >=5 and <=145;
        static bool Optional(double? t)=>t==null||Valid(t);
        while(true){
            double at=clock();
            if(retry&&at>=until)Expire();
            var point=poll();
            double now=clock();
            var src=point.CoreSources;
            int present=src==null?0:GpuCoreReadings.SourceMask(src);
            int required=mask|limits.RequiredMask;
            bool complete=Valid(point.Temp)&&Optional(point.Hotspot)&&Optional(point.MemoryC)&&
                (!(needHotspot||limits.RequiredHotspot)||point.Hotspot.HasValue)&&
                (!(needMemory||limits.RequiredMemory)||point.MemoryC.HasValue)&&
                (present&required)==required&&
                (src==null||present!=0&&Optional(src.Lhm)&&Optional(src.Nvml)&&Optional(src.Wddm))&&!missing();
            if(complete){
                // Even a late hot reply is an alarm. Preserve ordinary
                // trip recording in Engine by returning the actual sample.
                if(retry&&now>=until&&limits.Standalone)Expire();
                if(retry&&now>=until&&point.Temp<limits.Core&&
                    !(point.Hotspot>=limits.Hotspot||point.MemoryC>=limits.Memory))Expire();
                mask|=present;
                needHotspot|=point.Hotspot.HasValue;
                needMemory|=point.MemoryC.HasValue;
                if(now-at<GpuSensorWindow.MaxAge)lastFresh=at;
                else lastFresh??=at;
                if(!retry)return point;
                Count("gpuTemperatureRecoveries");
                return point with{GpuTelemetryGap=true,GpuRetryOffset=at-start};
            }
            if(!retry){
                limits.CoreReadings?.SuspendSubmissions?.Invoke();
                Count("gpuTemperatureRetries");
                retry=true;
            }
            if(limits.Standalone){
                if(now>=until)Expire();
                sleep(Math.Clamp((int)Math.Ceiling((until-now)*1000),1,(int)(GpuSensorWindow.PollPeriod*1000)));
                continue;
            }
            // A good high value on a surviving source takes priority over
            // a missing reading on the same adapter, even during recovery.
            if(Valid(point.Temp)&&point.Temp>=limits.Core||
               Valid(point.Hotspot)&&point.Hotspot>=limits.Hotspot||
               Valid(point.MemoryC)&&point.MemoryC>=limits.Memory)
                limits.Check(point);
            if(Valid(point.Temp)&&point.Temp>=limits.RestC)
                throw new Stop($"Достигнут температурный предел GPU · {point.Temp:0.#} °C при пороге {limits.RestC} °C.",protection:true);
            if(limits.MonitoredCycle||limits.ShortFlight){
                if(Valid(point.Hotspot)&&point.Hotspot>=limits.Hotspot-GpuThermals.Reserve)
                    throw new Stop("Достигнут температурный предел полной подачи Hotspot.",protection:true);
                if(Valid(point.MemoryC)&&point.MemoryC>=limits.Memory-GpuThermals.Reserve)
                    throw new Stop("Достигнут температурный предел полной подачи VRAM.",protection:true);
            }
            if(now>=until)Expire();
            sleep(Math.Clamp((int)Math.Ceiling((until-now)*1000),1,(int)(GpuSensorWindow.PollPeriod*1000)));
        }
    }
}
