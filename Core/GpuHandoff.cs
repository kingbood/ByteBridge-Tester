namespace ByteBridge;

// Local, in-process continuation only. Never copy a draw permit, a
// temperature or a timer into the new session as a fresh observation.
public sealed partial class GpuThermals {
    Sample? dxEnd,mostRecent;
    bool requireTracking,requireThrottle,transferred;
    int handoffMask;
    int handoffReads;
    internal bool Continuing=>dxEnd!=null;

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
           Platform!=dx.Platform||Core>dx.Core||Hotspot>dx.Hotspot||Memory>dx.Memory||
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
    int TransitionLimit=>requireTracking?Math.Min(Core-6,EmergencyC-10):normalRest!.Value;
    public void CheckTransition(Sample s,int mode){
        if(!Continuing||FullQueueActive||Resting||mode is not (2 or 3))
            throw new Stop("Небезопасный переход к OpenGL. Нагрузка снята.",protection:true);
        var stats=fullQueueReport!.Results;
        if(s.Temp is double t&&double.IsFinite(t))stats["handoffLastC"]=t;
        Check(s);
        if(s.Temp>=TransitionLimit||s.Hotspot>=Hotspot-Reserve||s.MemoryC>=Memory-Reserve)
            throw new Stop("Достигнут температурный предел при смене движка. Нагрузка снята.",protection:true);
        CheckRise(dxEnd!,s);
        CheckRise(mostRecent!,s);
        RenderControl.CheckSensors(mode,s);
        if(s.CoreSources is not {} channels||CoreReadings is not {Channels:>0,Spread:<=4} live||
           live.Mask!=handoffMask||GpuCoreReadings.SourceMask(channels)!=handoffMask||
           mostRecent!.Hotspot!=null&&s.Hotspot==null||mostRecent.MemoryC!=null&&s.MemoryC==null||
           s.Mhz is not (>0 and <=30000)||s.Load is not (>=0 and <=100)||
           requireThrottle&&!stats.ContainsKey("throttleReads"))
            throw new Stop("При смене движка не удалось подтвердить показания GPU. Нагрузка снята.",protection:true);
        mostRecent=s;
        stats["handoffChecks"]=++handoffReads;
        if(handoffReads>=3&&requireTracking&&!live.Consistent)
            throw new Stop("При смене движка показания ядра не согласованы. Нагрузка снята.",protection:true);
    }

    internal void CheckMonitorStart(Sample s,int mode){
        CheckTransition(s,mode);
        if(!fixedSession||handoffReads<3)
            throw new Stop("Недостаточно свежих замеров при смене движка.",protection:true);
        fullQueueReport!.Results.TryAdd("handoffStartC",s.Temp!.Value);
    }
}
