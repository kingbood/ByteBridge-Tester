namespace ByteBridge;

// Local, in-process continuation only. Never copy a draw permit, a
// temperature or a timer into the new session as a fresh observation.
public sealed partial class GpuThermals {
    Sample? dxEnd,mostRecent;
    bool requireTracking,requireThrottle,transferred;
    int handoffMask;
    int handoffReads;
    internal bool Continuing=>dxEnd!=null;

    // This handoff is before the first DX draw. Keep the existing warm-up
    // and GL continuation independent of it. Never transfer draw permits.
    internal bool FromCompute {get;private set;}
    public void ContinueCompute(GpuThermals outer,Report cycle){
        if(!outer.MonitoredCycle||!DualEvidence.Eligible(cycle)||FromCompute||Continuing||fixedSession||
           fullQueueReport is not {GraphicsApi:"DirectX 11"} pass||pass.Samples.Count!=0||
           pass.UnitHash!=cycle.UnitHash||pass.Model!=cycle.Model||pass.Vendor!=cycle.Vendor||
           pass.Plan.Width!=cycle.Plan.Width||pass.Plan.SelectedMode!=cycle.Plan.SelectedMode||
           Platform!=outer.Platform||TrackedStopC>outer.Core||Hotspot>outer.Hotspot||Memory>outer.Memory||
           outer.CoreReadings is not {Channels:>0,Spread:<=4} live||CoreReadings==null||
           (cycle.GpuRestSamples?.LastOrDefault()??cycle.Samples.LastOrDefault()) is not {Phase:"stress" or "gpuRest",Temp:not null} last)
            throw new Stop("Не удалось подтвердить переход с OpenCL на DirectX 11.",protection:true);
        outer.Check(last);
        FromCompute=true;
        handoffMask=live.Mask;
        requireTracking=live.Consistent;
        if(requireTracking)CoreReadings.ContinueWindow(live);
        mostRecent=last;
    }

    public void CheckDirectXStart(Sample s){
        if(!FromCompute||FullQueueActive||Resting||fixedSession&&handoffReads<3)
            throw new Stop("Недостаточно свежих замеров перед DirectX 11.",protection:true);
        Check(s);
        if(s.Temp>=TransitionLimit||s.Hotspot>=Hotspot-Reserve||s.MemoryC>=Memory-Reserve)
            throw new Stop("Достигнут температурный предел перед DirectX 11. Нагрузка снята.",protection:true);
        RequireHandoffSensors(s,fullQueueReport!.Plan.SelectedMode);
        handoffReads++;
    }

    public int ContinueFrom(GpuThermals dx){
        var prior=dx.fullQueueReport;
        var next=fullQueueReport;
        if(prior==null||next==null||dx.transferred||Continuing||fixedSession||
           !dx.FullQueueActive||dx.Resting||dx.Reconciling||dx.VerifyingRise||
           !Engine.AllowOpenGl(prior)||prior.State!="diagnostic"||prior.Severity!="ok"||
           prior.Results.GetValueOrDefault("dxFinishedOnHold")!=0||
           !prior.Plan.FlowTenMinutes||!next.Plan.FlowTenMinutes||next.Plan.SingleApi!=null||
           prior.Plan.SelectedMode is not (2 or 3)||prior.Plan.Width!=next.Plan.Width||
           next.GraphicsApi!="OpenGL"||next.Samples.Count!=0||
           prior.Vendor!=next.Vendor||prior.Model!=next.Model||prior.UnitHash!=next.UnitHash||
           Platform!=dx.Platform||Core>dx.Core||TrackedStopC>dx.TrackedStopC||Hotspot>dx.Hotspot||Memory>dx.Memory||
           dx.CoreReadings is not {Channels:>0,Spread:<=4} live||CoreReadings==null||
           prior.Samples.LastOrDefault() is not {Phase:"render",Temp:not null,GpuCooling:false,CoreSources:not null} last)
            throw new Stop("Не удалось подтвердить переход с DirectX 11 на той же видеокарте.",protection:true);
        dx.CheckFullQueue(last);
        dx.transferred=true;
        dxEnd=mostRecent=last;
        handoffMask=live.Mask;
        requireTracking=dx.Tracked;
        requireThrottle=prior.Results.ContainsKey("throttleReads");
        if(requireTracking)CoreReadings.ContinueWindow(live);
        next.Results["handoffDxEndC"]=last.Temp.Value;
        next.Results["handoffWaitSec"]=0;
        next.Results["handoffGuardC"]=TransitionLimit;
        return prior.Plan.SelectedMode;
    }

    // Before allowing any GL draws, preserve the stricter bound of the
    // two passes. Only already verified, matching channels qualify.
    int TransitionLimit=>requireTracking?TrackedStopC:normalRest!.Value;
    public void CheckTransition(Sample s,int mode){
        if(!Continuing||FullQueueActive||Resting||mode is not (2 or 3))
            throw new Stop("Небезопасный переход к OpenGL. Нагрузка снята.",protection:true);
        var stats=fullQueueReport!.Results;
        if(s.Temp is double t&&double.IsFinite(t))stats["handoffLastC"]=t;
        Check(s);
        CheckGlTemperatures(s);
        CheckRise(dxEnd!,s);
        CheckRise(mostRecent!,s);
        RequireHandoffSensors(s,mode);
        stats["handoffChecks"]=++handoffReads;
    }

    void RequireHandoffSensors(Sample s,int mode){
        var stats=fullQueueReport!.Results;
        RenderControl.CheckSensors(mode,s);
        if(s.CoreSources is not {} channels||CoreReadings is not {Channels:>0} live||
           live.Mask!=handoffMask||GpuCoreReadings.SourceMask(channels)!=handoffMask)
            throw new Stop("При смене движка изменился набор датчиков температуры ядра GPU. Нагрузка снята.",protection:true);
        if(live.Spread>4)
            throw new Stop($"При смене движка показания температуры GPU расходятся на {live.Spread:0.#} °C. Нагрузка снята.",protection:true);
        if(mostRecent!.Hotspot!=null&&s.Hotspot==null)
            throw new Stop("При смене движка потерян датчик Hotspot. Нагрузка снята.",protection:true);
        if(mostRecent.MemoryC!=null&&s.MemoryC==null)
            throw new Stop("При смене движка потерян датчик видеопамяти. Нагрузка снята.",protection:true);
        if(s.Mhz is not (>0 and <=30000))
            throw new Stop("При смене движка нет достоверной частоты GPU. Нагрузка снята.",protection:true);
        if(requireThrottle&&!stats.ContainsKey("throttleReads"))
            throw new Stop("При смене движка пропали данные об ограничениях драйвера. Нагрузка снята.",protection:true);
        mostRecent=s;
        if(handoffReads>=2&&requireTracking&&!live.Consistent)
            throw new Stop("При смене движка показания ядра не согласованы. Нагрузка снята.",protection:true);
    }

    // Only the in-process continuation can reach this point. Keep the
    // stricter limit even if additional readings become available in GL.
    void CheckGlProbe(Sample s){
        var report=fullQueueReport!;
        var v=report.Results;
        v["glProbeLastSec"]=s.Sec;
        if(s.Temp is double t&&double.IsFinite(t))v["glProbeLastC"]=t;
        CheckGlTemperatures(s);
        RequireHandoffSensors(s,report.Plan.SelectedMode);
    }

    void CheckGlTemperatures(Sample s){
        void GuardChannel(string name,double? value,int limit){
            if(value>=limit)
                throw new Stop($"Проверка стабильности OpenGL · {name} {value:0.#} °C, предел {limit} °C. Нагрузка снята.",protection:true);
        }
        GuardChannel("GPU",s.Temp,TransitionLimit);
        GuardChannel("Hotspot",s.Hotspot,Hotspot-Reserve);
        GuardChannel("VRAM",s.MemoryC,Memory-Reserve);
    }

    internal void CheckMonitorStart(Sample s,int mode){
        CheckTransition(s,mode);
        if(!fixedSession||handoffReads<3)
            throw new Stop("Недостаточно свежих замеров при смене движка.",protection:true);
        fullQueueReport!.Results.TryAdd("handoffStartC",s.Temp!.Value);
    }
}
